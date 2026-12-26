using Microsoft.Data.Sqlite;
using WrestlingSim.Engine;

namespace WrestlingSim.Data;

/// <summary>Writes finished matches, and everything that explains them, into a save game.</summary>
public sealed class ResultStore : IDisposable
{
    readonly SqliteConnection _db;

    public ResultStore(string savePath)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = savePath, Mode = SqliteOpenMode.ReadWrite, ForeignKeys = true, Pooling = false }.ToString());
        _db.Open();
    }

    public void Dispose() => _db.Dispose();

    SqliteTransaction? _together;

    /// <summary>Do several saves as one step: either all of them are written or none of them.</summary>
    public void Together(Action work)
    {
        using var tx = _db.BeginTransaction();
        _together = tx;
        try { work(); tx.Commit(); }
        finally { _together = null; }
    }

    /// <summary>Run a step of its own, or as part of a bigger one.</summary>
    T Step<T>(Func<SqliteTransaction, T> work)
    {
        if (_together != null) return work(_together);
        using var tx = _db.BeginTransaction();
        var result = work(tx);
        tx.Commit();
        return result;
    }

    public int Run(string sql, params object?[] values)
    {
        using var c = _db.CreateCommand();
        (c.Transaction, c.CommandText) = (_together, sql);
        for (int i = 0; i < values.Length; i++) c.Parameters.AddWithValue($"${i + 1}", values[i] ?? DBNull.Value);
        return c.ExecuteNonQuery();
    }

    public List<object?[]> Read(string sql, params object?[] values)
    {
        using var c = _db.CreateCommand();
        (c.Transaction, c.CommandText) = (_together, sql);
        for (int i = 0; i < values.Length; i++) c.Parameters.AddWithValue($"${i + 1}", values[i] ?? DBNull.Value);
        using var r = c.ExecuteReader();
        var rows = new List<object?[]>();
        while (r.Read()) rows.Add(Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? null : r.GetValue(i)).ToArray());
        return rows;
    }

    long Insert(SqliteTransaction? tx, string sql, params object?[] values)
    {
        using var c = _db.CreateCommand();
        c.Transaction = tx;
        c.CommandText = sql + "; SELECT last_insert_rowid();";
        for (int i = 0; i < values.Length; i++) c.Parameters.AddWithValue($"${i + 1}", values[i] ?? DBNull.Value);
        return (long)c.ExecuteScalar()!;
    }

    public long AddShow(int promotionId, bool payPerView, DateOnly date) =>
        Insert(null, "INSERT INTO state_show(promotion_id,kind,show_date) VALUES($1,$2,$3)", promotionId, payPerView ? "PPV" : "TV", date.ToString("yyyy-MM-dd"));

    /// <summary>Saves the match in one step: either all of it is written or none of it.</summary>
    public long SaveMatch(long showId, int order, Booking bk, MatchResult res, Crowd before, string rulesVersion, string seedText, int? titleId = null, int? feudId = null, IReadOnlyDictionary<int, AfterMatch>? after = null) => Step(tx =>
    {
        var a = res.Actual;
        string crowd = a.Cr >= 85 ? "Electric" : a.Cr >= 70 ? "Hot" : a.Cr >= 55 ? "Good" : a.Cr >= 40 ? "Mild" : "Dead";
        string finish = bk.Finish switch { Finish.Draw => "Time-limit draw", Finish.NoContest => "No contest", Finish.Backfire => "Interference backfired", var f => f.ToString() };
        long id = Insert(tx, "INSERT INTO state_segment(show_id,order_no,kind,title_id,feud_id,finish_type,duration_minutes,star_rating,crowd_reaction,match_type,match_style) VALUES($1,$2,'Match',$3,$4,$5,$6,$7,$8,$9,$10)",
            showId, order, titleId, feudId, finish, (int)Math.Round(bk.Minutes), Math.Round(a.Final / 5) / 4, crowd, bk.MatchType, string.Join(" vs ", bk.Sides.Select(s => s.Count)));
        for (int s = 0; s < bk.Sides.Count; s++)
            foreach (var w in bk.Sides[s])
                Insert(tx, "INSERT INTO state_segment_participant(segment_id,person_id,side,is_winner,role) VALUES($1,$2,$3,$4,'Wrestler')", id, w.Id, s + 1, bk.HasWinner && s == 0 ? 1 : 0);
        foreach (var w in bk.Interferers)
            Insert(tx, "INSERT INTO state_segment_participant(segment_id,person_id,side,is_winner,role) VALUES($1,$2,0,0,'Interference')", id, w.Id);
        var e = res.Expected;
        Insert(tx, "INSERT INTO engine_result VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14)", id, rulesVersion, seedText,
            a.Wq, a.Cr, a.Be, a.Final, e.Wq, e.Cr, e.Be, e.Final, res.PerformanceLuck, res.MoodLuck, string.Join(",", res.Events));
        for (int i = 0; i < res.Factors.Count; i++)
        {
            var f = res.Factors[i];
            Insert(tx, "INSERT INTO engine_factor VALUES($1,$2,$3,$4,$5,$6,$7)", id, i, f.Score.ToString(), f.Key, f.Value, f.Effect, f.Tag);
        }
        foreach (var r in bk.Work)
        {
            var cost = after?.GetValueOrDefault(r.Worker.Id);
            Insert(tx, "INSERT INTO engine_effort VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)", id, r.Worker.Id, bk.Requested == EffortLevel.Light ? $"Light: {bk.Light}" : bk.Requested.ToString(), r.Actual, r.Outcome.ToString(), r.Willingness,
                r.MoraleChange, r.ResentmentChange, r.Conflict ? 1 : 0, cost?.FatigueGained, cost?.ConditionLost);
        }
        Insert(tx, "INSERT INTO engine_crowd_log VALUES($1,$2,$3,$4,$5)", id, before.Heat, before.Fatigue, res.CrowdAfter.Heat, res.CrowdAfter.Fatigue);
        return id;
    });

    /// <summary>Saves what happened before the bell as its own segment.</summary>
    public long SavePreMatch(long showId, int order, Booking bk, PreMatch pm, PreResult res, string story) => Step(tx =>
    {
        long id = Insert(tx, "INSERT INTO state_segment(show_id,order_no,kind,duration_minutes,star_rating) VALUES($1,$2,$3,$4,$5)",
            showId, order, pm.Scene switch { PreScene.Interview => "Interview", PreScene.Promo or PreScene.WarOfWords => "Promo", _ => "Angle" }, (int)Math.Round(pm.Minutes) + res.MinutesOver, Math.Round(res.Rating / 5) / 4);
        var (lead, other) = MatchEngine.Cast(bk, pm);
        foreach (var (w, role) in lead.Select(w => (w, "Lead")).Concat(other.Select(w => (w, "Target"))).DistinctBy(x => x.w.Id))
            Insert(tx, "INSERT INTO state_segment_participant(segment_id,person_id,side,is_winner,role) VALUES($1,$2,0,0,$3)", id, w.Id, role);
        Insert(tx, "INSERT INTO state_match_event(segment_id,seq,event_type,actor_person_id,target_person_id,detail) VALUES($1,1,$2,$3,$4,$5)", id, $"Before{pm.Scene}", res.FeudA?.Id, res.FeudB?.Id, story);
        return id;
    });

    /// <summary>Saves what happened after the bell as its own segment, so the recap can tell the story.</summary>
    public long SavePostMatch(long showId, int order, Booking bk, PostMatch pm, PostResult res, string story) => Step(tx =>
    {
        long id = Insert(tx, "INSERT INTO state_segment(show_id,order_no,kind,duration_minutes,star_rating) VALUES($1,$2,'Angle',$3,$4)", showId, order, (int)Math.Round(pm.Minutes), Math.Round(res.Rating / 5) / 4);
        var (lead, other) = MatchEngine.Cast(bk, pm);
        var roles = lead.Select(w => (w, "Lead")).Concat(other.Select(w => (w, "Target"))).Concat(pm.Savers.Select(w => (w, "Save"))).DistinctBy(x => x.w.Id);
        foreach (var (w, role) in roles) Insert(tx, "INSERT INTO state_segment_participant(segment_id,person_id,side,is_winner,role) VALUES($1,$2,0,0,$3)", id, w.Id, role);
        Insert(tx, "INSERT INTO state_match_event(segment_id,seq,event_type,actor_person_id,target_person_id,detail) VALUES($1,1,$2,$3,$4,$5)", id, pm.Scene.ToString(), res.FeudA?.Id, res.FeudB?.Id, story);
        return id;
    });

    /// <summary>Saves an interview or angle that stood on its own on the card.</summary>
    public long SaveSegment(long showId, int order, Segment s, SegmentResult res, Crowd before, string story) => Step(tx =>
    {
        long id = Insert(tx, "INSERT INTO state_segment(show_id,order_no,kind,duration_minutes,star_rating) VALUES($1,$2,$3,$4,$5)", showId, order,
            s.Type switch { SegmentType.Interview => "Interview", SegmentType.Promo or SegmentType.Confrontation or SegmentType.Challenge or SegmentType.ContractSigning => "Promo", _ => "Angle" }, (int)Math.Round(s.Minutes) + res.MinutesOver, Math.Round(res.Rating / 5) / 4);
        // Someone who was only talked about or challenged is noted as the subject, because they may not have been there.
        var roles = s.Lead.Select(w => (w, Side: 1, Role: "Lead")).Concat(s.Other.Select(w => (w, 2, MatchEngine.OtherIsThere(s.Type) ? "Target" : "Subject"))).Concat(s.Savers.Select(w => (w, 0, "Save"))).DistinctBy(x => x.w.Id);
        foreach (var (w, side, role) in roles) Insert(tx, "INSERT INTO state_segment_participant(segment_id,person_id,side,is_winner,role) VALUES($1,$2,$3,0,$4)", id, w.Id, side, role);
        Insert(tx, "INSERT INTO state_match_event(segment_id,seq,event_type,actor_person_id,target_person_id,detail) VALUES($1,1,$2,$3,$4,$5)", id, $"{(s.Backstage ? "Backstage" : "Ring")}: {s.Type}", s.Lead[0].Id, s.Other.FirstOrDefault()?.Id, story);
        Insert(tx, "INSERT INTO engine_crowd_log VALUES($1,$2,$3,$4,$5)", id, before.Heat, before.Fatigue, res.CrowdAfter.Heat, res.CrowdAfter.Fatigue);
        return id;
    });

    public void SaveBelief(int a, int b, double truth, double mean, double sd) =>
        Insert(null, """
            INSERT INTO pair_chemistry VALUES($1,$2,$3,$4,$5,1) ON CONFLICT(person_low_id,person_high_id)
            DO UPDATE SET belief_mean=excluded.belief_mean, belief_sd=excluded.belief_sd, matches_seen=matches_seen+1
            """, Math.Min(a, b), Math.Max(a, b), truth, mean, sd);
}
