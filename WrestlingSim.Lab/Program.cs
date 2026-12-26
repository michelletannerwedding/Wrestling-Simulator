using System.Diagnostics;
using WrestlingSim.Data;
using WrestlingSim.Engine;
using WrestlingSim.Lab;

try
{
    string data = Path.Combine(AppContext.BaseDirectory, "data");
    foreach (var f in new[] { "engine_config.json", "wrestling_sim_scenario_1997.sqlite" })
        if (!File.Exists(Path.Combine(data, f))) throw new FileNotFoundException($"Can't find data\\{f}. Extract the whole zip and keep the data folder next to MatchLab.");
    var engine = new MatchEngine(EngineConfig.Load(Path.Combine(data, "engine_config.json")));
    var world = World.Load(Path.Combine(data, "wrestling_sim_scenario_1997.sqlite"));
    return new LabApp(engine, world).Start(args);
}
catch (Exception e)
{
    Console.Error.WriteLine($"\nSomething went wrong: {e.Message}");
    if (args.Length == 0 && !Console.IsInputRedirected) { Console.WriteLine("Press Enter to close."); Console.ReadLine(); }
    return 1;
}

sealed class LabApp(MatchEngine engine, World world)
{
    static readonly string[] Promotions = ["WWF", "WCW", "ECW"];
    readonly StandInBooker _booker = new(world, engine);

    public int Start(string[] a)
    {
        if (a.Length == 0) { Menu(); return 0; }
        switch (a[0].ToLowerInvariant())
        {
            case "card" when a.Length >= 2: Card(a[1], a.Length > 2 && int.TryParse(a[2], out var n) ? n : 1); return 0;
            case "match" when a.Length >= 3:
                Match(One(a[1]), One(a[2]), a.Length > 3 ? a[3] : "Standard", a.Length > 4 && double.TryParse(a[4], out var m) ? m : 12, Finish.Clean, false); return 0;
            case "check": return Check() ? 0 : 1;
            default: Console.WriteLine("MatchLab card WWF 7\nMatchLab match \"Bret Hart\" \"Shawn Michaels\" Technical 20\nMatchLab check\nRun it with nothing after the name for the menu."); return 2;
        }
    }

    Worker One(string name) => world.Find(name).FirstOrDefault() ?? throw new ArgumentException($"No wrestler matches \"{name}\".");

    void Menu()
    {
        Console.WriteLine($"MATCH LAB   engine rules {engine.Config.RulesVersion}, {world.Workers.Count} wrestlers loaded");
        while (true)
        {
            int c = Pick("\nWhat would you like to do?", ["Run a sample card", "Book a match", "Look up a wrestler", "Run a quick balance check", "Quit"]);
            if (c is < 0 or 4) return;
            if (c == 0)
            {
                int p = Pick("Which promotion?", Promotions);
                if (p < 0) return;
                Card(Promotions[p], (int)Number("Card number (any number gives a different card)", 1, 1, 999999));
            }
            else if (c == 1)
            {
                if (AskWorker("Winner") is not { } w) continue;
                if (AskWorker("Loser") is not { } l) continue;
                if (w.Id == l.Id) { Console.WriteLine("Pick two different wrestlers."); continue; }
                var types = engine.Config.MatchTypes.Keys.ToArray();
                int t = Pick("Match type?", types), f = Pick("Finish?", ["Clean", "Cheating", "Interference", "Time-limit draw", "Disqualification", "No contest"]);
                if (t < 0 || f < 0) return;
                double min = Number("Minutes", 12, 1, 60);
                Match(w, l, types[t], min, (Finish)f, Pick("Main event?", ["No", "Yes"]) == 1);
            }
            else if (c == 2) { if (AskWorker("Name") is { } w) Show(w); }
            else Check();
        }
    }

    static string? Read(string prompt) { Console.Write(prompt + ": "); return Console.ReadLine(); }

    static int Pick(string title, string[] options)
    {
        Console.WriteLine(title);
        for (int i = 0; i < options.Length; i++) Console.WriteLine($"  {i + 1}. {options[i]}");
        while (Read("Number") is { } s)
        {
            if (int.TryParse(s, out var n) && n >= 1 && n <= options.Length) return n - 1;
            Console.WriteLine($"Type a number from 1 to {options.Length}.");
        }
        return -1;
    }

    static double Number(string prompt, double normal, double lo, double hi)
    {
        while (Read($"{prompt} [{normal}]") is { } s)
        {
            if (s.Trim() == "") return normal;
            if (double.TryParse(s, out var n) && n >= lo && n <= hi) return n;
            Console.WriteLine($"Type a number from {lo} to {hi}.");
        }
        return normal;
    }

    Worker? AskWorker(string label)
    {
        while (Read($"{label} (part of the name is enough, blank to cancel)") is { } s && s.Trim() != "")
        {
            var found = world.Find(s);
            if (found.Count == 0) { Console.WriteLine("Nobody matches that name."); continue; }
            if (found.Count == 1) { Console.WriteLine($"  {found[0].Name}"); return found[0]; }
            var some = found.Take(9).ToList();
            int i = Pick("Which one?", some.Select(w => $"{w.Name} ({world.HomeOf(w) ?? "free agent"})").ToArray());
            return i < 0 ? null : some[i];
        }
        return null;
    }

    void Show(Worker w)
    {
        Console.WriteLine($"\n{w.Name}, {w.Age}, {w.WeightClass}, {w.Disposition}, {world.HomeOf(w) ?? "free agent"}");
        Console.WriteLine($"  Over {w.Over}  Charisma {w.Charisma}  Brawling {w.Brawling}  Technical {w.Technical}  Speed {w.Speed}  Stiffness {w.Stiffness}  Selling {w.Selling}");
        Console.WriteLine($"  Psychology {w.Hidden.Psychology:F0}  Stamina {w.Hidden.Stamina:F0}  Experience {w.Hidden.Experience:F0}  Consistency {w.Hidden.Consistency:F0}");
        Console.WriteLine($"  Traits: {(w.Traits.Count > 0 ? string.Join(", ", w.Traits) : "none")}");
    }

    void Print(Booking bk, MatchResult r)
    {
        var s = r.Actual;
        string finish = bk.Finish switch { Finish.Clean => "clean finish", Finish.NoContest => "no contest", Finish.Draw => "time-limit draw", var f => f.ToString().ToLowerInvariant() };
        Console.WriteLine($"\n{bk.Sides[0][0].Name} vs {bk.Sides[1][0].Name}  ({bk.MatchType}, {bk.Minutes:F0} min, {finish}{(bk.TitleMatch ? ", title match" : "")})");
        Console.WriteLine($"  FINAL {s.Final:F0}   Wrestling {s.Wq:F0}   Crowd {s.Cr:F0}   Booking {s.Be:F0}{(r.Events.Count > 0 ? $"   [{string.Join(", ", r.Events)}]" : "")}");
        var (good, bad) = r.Reasons();
        Console.WriteLine("  Helped: " + (good.Count > 0 ? string.Join("; ", good.Select(f => $"{f.Tag} (+{f.Effect:F0})")) : "nothing stood out"));
        Console.WriteLine("  Hurt:   " + (bad.Count > 0 ? string.Join("; ", bad.Select(f => $"{f.Tag} ({f.Effect:F0})")) : "nothing serious"));
    }

    void Card(string promotion, int number)
    {
        promotion = promotion.ToUpperInvariant();
        if (!Promotions.Contains(promotion)) throw new ArgumentException("Choose WWF, WCW or ECW.");
        var done = _booker.Run(promotion, _booker.Card(promotion, new Random(number)), $"lab{number}", "sample");
        Console.WriteLine($"\n===== {promotion} card {number} =====");
        foreach (var (b, r) in done) Print(b, r);
        Console.WriteLine($"\nSHOW RATING {engine.ShowRating(done.Select(x => (x.Result.Actual.Final, x.Booking.Slot)).ToList()):F0}");
    }

    void Match(Worker w, Worker l, string type, double minutes, Finish finish, bool main)
    {
        string t = engine.Config.MatchTypes.Keys.FirstOrDefault(k => k.Equals(type, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"Match types are {string.Join(", ", engine.Config.MatchTypes.Keys)}.");
        string home = world.HomeOf(w) ?? world.HomeOf(l) ?? "WWF";
        var bk = new Booking { Sides = [[w], [l]], MatchType = t, Minutes = minutes, Finish = finish, MainEvent = main, Slot = main ? 1 : 0.6, Chemistry = world.TrueChemistry(w, l, engine.Config, "lab") };
        var crowd = engine.OpeningCrowd(world.TopOver[home], home);
        var p = engine.Preview(bk, crowd, 0, engine.Config.Chemistry.HiddenSd);
        Console.WriteLine($"\nIn front of a {home} crowd. Forecast: {p.Low:F0} to {p.High:F0}.{(p.Warnings.Count > 0 ? " Warning: " + string.Join("; ", p.Warnings) + "." : "")}");
        Print(bk, engine.Evaluate(bk, crowd, new Luck("lab", "single", "1", engine.Config.RulesVersion)));
    }

    bool Check()
    {
        var clock = Stopwatch.StartNew();
        var all = new List<MatchResult>();
        for (int s = 0; s < 900; s++)
            foreach (var p in Promotions) all.AddRange(_booker.Run(p, _booker.Card(p, new Random(s * 3 + p.Length + p[1])), $"check{s % 40}", $"{p}{s}").Select(x => x.Result));
        var final = all.Select(r => r.Actual.Final).Order().ToList();
        double At(double q) => final[(int)(final.Count * q)];
        var great = all.Where(r => r.Actual.Wq >= 70).ToList(); var plain = all.Where(r => r.Actual.Wq <= 55).ToList();
        double flop = 100.0 * great.Count(r => r.Actual.Cr < 50) / great.Count, soar = 100.0 * plain.Count(r => r.Actual.Cr >= 70) / plain.Count, over = 100.0 * final.Count(f => f > 90) / final.Count;
        double luck = all.Max(r => Math.Abs(r.OrdinaryLuckMove));
        double gap = all.Max(r => new[] { (Score.WQ, r.Actual.Wq), (Score.CR, r.Actual.Cr), (Score.BE, r.Actual.Be) }.Max(x => Math.Abs(50 + r.Factors.Where(f => f.Score == x.Item1).Sum(f => f.Effect) - x.Item2)));
        bool ok = true;
        void Line(string name, bool pass, string detail) { ok &= pass; Console.WriteLine($"  {(pass ? "PASS" : "FAIL")}  {name}: {detail}"); }
        Console.WriteLine($"\n{all.Count:N0} matches in {clock.Elapsed.TotalSeconds:F1} seconds");
        Line("Middle rating is 55 to 65", At(.5) is >= 55 and <= 65, $"{At(.5):F0} (one in ten above {At(.9):F0})");
        Line("Fewer than 1 in 100 rate over 90", over < 1, $"{over:F2}%");
        Line("3% to 10% of great matches flop", flop is >= 3 and <= 10, $"{flop:F1}%");
        Line("5% to 15% of average matches soar", soar is >= 5 and <= 15, $"{soar:F1}%");
        Line("Luck never moves a rating more than 5", luck <= 5.001, $"largest {luck:F1}");
        Line("Reasons add up to the score", gap < .5, $"largest gap {gap:E1}");
        return ok;
    }
}
