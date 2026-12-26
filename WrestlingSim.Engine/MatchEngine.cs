namespace WrestlingSim.Engine;

/// <summary>
/// The match engine from the approved design. Pure calculation: the same booking, crowd and luck always give the same result.
/// </summary>
public sealed partial class MatchEngine(EngineConfig cfg)
{
    public EngineConfig Config => cfg;

    // ----- Wrestling quality -----
    double Execution(Worker w, string type)
    {
        var t = cfg.MatchTypes[type];
        return Calc.Clamp(t.Brawling * w.Brawling + t.Technical * w.Technical + t.Speed * w.Speed + t.Stiffness * w.Stiffness
                          + (w.Traits.Contains(t.Trait) ? cfg.TraitBonus : 0) + t.Offset);
    }

    /// <summary>How well a wrestler's ratings suit a special match, -1 to 1. Always 0 for the basic styles.</summary>
    public double Specialty(Worker w, string type) =>
        cfg.MatchTypes[type].Core ? 0 : Calc.Clamp((Execution(w, type) - cfg.Specialty.Centre) / cfg.Specialty.Width, -1, 1);

    public Suitability Suits(Worker w, string type)
    {
        var (s, x) = (cfg.Specialty, Specialty(w, type));
        return x >= s.Great ? Suitability.Great : x >= s.Good ? Suitability.Good : x > s.Poor ? Suitability.Fair : x > s.Bad ? Suitability.Poor : Suitability.Bad;
    }

    public double Contribution(Worker w, string type)
    {
        var c = cfg.Contribution;
        return c.Execution * Execution(w, type) + c.Selling * w.Selling + c.Psychology * w.Hidden.Psychology + c.Experience * w.Hidden.Experience;
    }

    double Sustainable(Worker w, string type)
    {
        var g = cfg.Length;
        return (g.Base + g.Stamina * w.Hidden.Stamina * (0.5 + 0.5 * Physical(w) / 100))
             * (g.AbilityFloor + g.Psychology * w.Hidden.Psychology / 100 + g.Quality * Contribution(w, type) / 100);
    }

    double LengthFactor(double minutes, double min, double max, double psychology, double pair)
    {
        var g = cfg.Length;
        double depth = g.Depth * Math.Max(0, (pair - 50) / 50);
        if (minutes < min) return 1 - g.ShortPenalty * Math.Pow((min - minutes) / min, g.ShortPower);
        if (minutes <= max) return 1 + depth * (minutes - min) / (max - min);
        double x = (minutes - max) / max;
        return (1 + depth) * (1 - g.LongPenalty * (1 - Math.Exp(-g.LongRate * x)) * (1 - g.LongPsychology * psychology / 100));
    }

    /// <summary>A side is mostly as good as its better workers, because partners can cover for a weak one.</summary>
    double SideValue(IEnumerable<double> values, double fade)
    {
        double sum = 0, weights = 0, w = 1;
        foreach (double v in values.OrderDescending()) { sum += w * v; weights += w; w *= fade; }
        return sum / weights;
    }

    static double LowerHalf(IReadOnlyCollection<double> v) => v.Order().Take((v.Count + 1) / 2).Average();

    double SideSustainable(IReadOnlyList<Worker> side, Booking bk)
    {
        var t = cfg.Teams;
        var (type, sides) = (bk.MatchType, bk.Sides.Count);
        return side.Average(w => Sustainable(w, type) * Strain(bk, w)) * Math.Min(t.TagRestCap, 1 + t.TagRest * (side.Count - 1)) * (1 + t.MultiRest * (sides - 2)) * cfg.MatchTypes[type].Sustain;
    }

    (double Wq, MatchDetail Detail) WrestlingQuality(Booking bk, double topOver, List<Factor> log)
    {
        var all = bk.Everyone.ToList();
        int extra = all.Count - 2;
        void Add(string key, double effect, double value, string tag) => log.Add(new(Score.WQ, key, effect, value, tag));

        var skill = bk.Sides.Select(side => SideValue(side.Select(w => Contribution(w, bk.MatchType)), cfg.Teams.HideWeak)).ToList();
        double hi = skill.Max();
        int top = skill.IndexOf(hi);
        double lo = skill.Where((_, i) => i != top).Average();
        Worker best = bk.Sides[top].MaxBy(w => Contribution(w, bk.MatchType))!;
        double plain = cfg.Pair.Low * lo + cfg.Pair.High * hi;
        double carry = Math.Min(cfg.Pair.CarryCap, cfg.Pair.CarryRate * (hi - lo) * best.Hidden.Psychology / 100 * best.Selling / 100);
        double pair = cfg.Pair.Low * Math.Min(hi, lo + carry) + cfg.Pair.High * hi;

        // Fit compares against the five basic styles, so adding a special match never changes an ordinary one.
        double Fit(Worker w)
        {
            double most = cfg.MatchTypes.Where(t => t.Value.Core).Max(t => Execution(w, t.Key));
            return most > 0 ? Math.Min(1, Execution(w, bk.MatchType) / most) : 1;
        }
        var fits = all.Select(Fit).ToList();
        // Nearly everyone is a little better at one style than at all-round wrestling, so a small gap is normal and costs nothing.
        double style = cfg.Suitability.Floor + cfg.Suitability.Span * Math.Min(1, 0.5 * LowerHalf(fits) + 0.5 * fits.Average() + cfg.Suitability.Tolerance);
        double chemistry = 1 + cfg.Chemistry.Effect * bk.Chemistry;

        var g = cfg.Length;
        var stamina = bk.Sides.Select(side => SideSustainable(side, bk)).ToList();
        double max = g.MinWeight * stamina.Min() + (1 - g.MinWeight) * stamina.Max();
        double psychology = all.Average(w => w.Hidden.Psychology);
        double min = Math.Min(g.MaxShareOfSustain * max, cfg.MatchTypes[bk.MatchType].BaseMinutes * (g.StoryBase - g.StoryPsychology * psychology / 100)
                              * (1 + (bk.TitleMatch ? g.Title : 0)) * (1 + (bk.MainEvent ? g.Main : 0)) * (1 + cfg.Teams.ExtraMinutes * extra)
                              * (Squash(bk, topOver) is { Effect: > 0 } ? cfg.Effort.SquashLength : 1));
        double length = LengthFactor(bk.Minutes, min, max, psychology, pair);

        double Body(Worker w) => cfg.Condition.Floor + cfg.Condition.Span * Physical(w) / 100 + cfg.Condition.Morale * (w.Morale - 50);
        double body = all.Average(Body);

        Add("ability", plain - 50, plain, plain >= 60 ? "skilled pairing" : plain < 45 ? "limited pairing" : "solid pairing");
        Add("carry", pair - plain, carry, $"{best.Name} carried the match");
        double run = pair;
        void Multiply(string key, double by, string tag) { Add(key, run * (by - 1), by, tag); run *= by; }
        if (cfg.MatchTypes[bk.MatchType].Core) Multiply("style", style, "they are not all-round wrestlers");
        else
        {
            // Every wrestler moves a special match up or down on their own, so each gets their own line in the reasons.
            double before = run;
            foreach (var w in all)
            {
                double x = Specialty(w, bk.MatchType), effect = before * cfg.Specialty.Effect * x / all.Count;
                Add("specialty", effect, x, x > 0 ? $"{w.Name} suits this match" : $"wrong match for {w.Name}");
                run += effect;
            }
        }
        if (cfg.Ewr.StyleMatch != 0)
        {
            double match = StyleMatch(bk);
            Multiply("style_match", 1 + cfg.Ewr.StyleMatch * match, match > 0 ? "their styles matched" : "their styles clashed");
        }
        Multiply("chemistry", chemistry, chemistry > 1 ? "they clicked" : "they did not click");
        if (bk.Sides.Any(x => x.Count > 1))
        {
            Multiply("teamwork", 1 + cfg.Teams.Teamwork * bk.Teamwork, bk.Teamwork > 0 ? "worked like a real team" : cfg.Partners != null && bk.Familiar > 0 ? "partners were still new together" : "partners were strangers");
            if (cfg.Partners is { } partners) Multiply("partner_chemistry", 1 + partners.Chemistry * partners.Within(bk.Teamwork, bk.PartnerChemistry, cfg.Teams.Teamwork), bk.PartnerChemistry > 0 ? "partners clicked" : "partners did not click");
        }
        Multiply("length", length, bk.Minutes > max ? "went too long" : bk.Minutes < min ? "too short to tell a story" : "used the time well");
        Multiply("condition", body, cfg.Fitness.Split && all.Average(w => w.Fatigue) < 20 ? "not in peak condition" : "tired bodies");
        if (cfg.Ewr.Morale != 0) { double mood = cfg.Ewr.Morale * (all.Average(w => w.Morale) - 50); Multiply("morale", 1 + mood, mood > 0 ? "happy to be there" : "unhappy and sloppy"); }
        if (extra > 0) Multiply("crowding", 1 - cfg.Teams.Crowding * extra * (1 - psychology / 100), "a lot of bodies to keep track of");
        foreach (var e in bk.Effort) { Add(e.Key, e.Points, e.Points, e.Tag); run += e.Points; }
        double wq = Calc.Clamp(run), cap = cfg.Specialty.SoftCap;
        // Special matches ease off near the top, so a perfect 100 stays out of easy reach.
        if (!cfg.MatchTypes[bk.MatchType].Core && run > cap) wq = cap + (100 - cap) * (1 - Math.Exp(-(run - cap) / (100 - cap)));
        if (wq != run) Add("limit", wq - run, run, "score limit");
        return (wq, new(carry, best.Id, min, max, 0));
    }

    /// <summary>How alike opponents work, 1 for the same style down to -1 for a clash. Compares the balance of brawling, technical and speed, not how good they are.</summary>
    public double StyleMatch(Booking bk)
    {
        static double[] Balance(Worker w) { double sum = w.Brawling + w.Technical + w.Speed; return sum > 0 ? [w.Brawling / sum, w.Technical / sum, w.Speed / sum] : [1 / 3.0, 1 / 3.0, 1 / 3.0]; }
        double One(Worker a, Worker b) => Calc.Clamp(1 - Balance(a).Zip(Balance(b), (x, y) => Math.Abs(x - y)).Sum() / 2 / cfg.Ewr.StyleEven, -1, 1);
        return bk.Sides.SelectMany((s, i) => bk.Sides.Skip(i + 1).SelectMany(o => s.SelectMany(a => o.Select(b => One(a, b))))).Average();
    }

    // ----- Crowd reaction -----
    public static double Popularity(Worker w, double topOver) => topOver > 0 ? Math.Min(100, 100 * w.Over / topOver) : 0;

    double Draw(Worker w, double topOver)
    {
        var d = cfg.Draw;
        return Calc.Clamp(d.Popularity * Popularity(w.StablePull == 0 ? w : w with { Over = Calc.Clamp(w.Over + w.StablePull) }, topOver) + d.Charisma * w.Charisma + d.Momentum * (50 + 50 * w.Momentum)
                          + (w.Traits.Contains("Superstar Look") ? d.SuperstarLook : 0) + (w.Traits.Contains("Fonz Factor") ? cfg.Ewr.FonzFactor : 0));
    }

    /// <summary>Tweeners act as heels unless told otherwise. A side that mixes heroes and villains comes out as "Tweener".</summary>
    string SideDisposition(IReadOnlyList<Worker> side)
    {
        string Role(Worker w) => w.Disposition == "Tweener" && cfg.Ewr.TweenersActAsHeels ? "Heel" : w.Disposition;
        return side.Count > 0 && side.All(w => Role(w) == Role(side[0])) ? Role(side[0]) : "Tweener";
    }

    (double Value, string Tag) Alignment(Booking bk)
    {
        var d = bk.Sides.Select(SideDisposition).ToHashSet();
        // Two sides need a clear hero and villain. With more sides, one of each is enough.
        if (d.Contains("Tweener") && !(bk.Sides.Count > 2 && d.Contains("Heel") && d.Contains("Face"))) return (cfg.Alignment.Tweener, "unclear who to cheer");
        if (d.Count > 1) return (cfg.Alignment.HeelFace, "clear hero and villain");
        return d.Contains("Face") ? (cfg.Alignment.FaceFace, bk.Sides.Count == 2 && bk.Winners.Count == 1 && bk.Sides[1].Count == 1 ? "two fan favourites" : "all fan favourites") : (cfg.Alignment.HeelHeel, "nobody to cheer for");
    }

    (double Cr, double Interest) CrowdReaction(Booking bk, Crowd crowd, double wq, double finish, List<Factor> log)
    {
        void Add(string key, double effect, double value, string tag) => log.Add(new(Score.CR, key, effect, value, tag));
        var audience = cfg.Audience(crowd.Audience);
        var (i, c, smart) = (cfg.Interest, cfg.Crowd, audience.Smartness);

        var draws = bk.Sides.Select(side => side.Select(w => Draw(w, crowd.TopOver)).OrderDescending().ToList()).ToList();
        // The star leads, but unknown partners water a team's appeal down.
        var appeal = draws.Select(d => SideValue(d, cfg.Teams.DrawFade)).ToList();
        double star = appeal.Max();
        int lead = appeal.IndexOf(star);
        double pull = cfg.Draw.High * star + cfg.Draw.Low * appeal.Where((_, n) => n != lead).Average();
        double more = Math.Min(cfg.Teams.ExtraStarCap, draws.SelectMany(d => d.Skip(1)).Concat(draws.Where((_, n) => n != lead).Select(d => d[0]).OrderDescending().Skip(1))
                                                        .Sum(v => cfg.Teams.ExtraStar * Math.Max(0, v - cfg.Teams.ExtraStarFrom)));
        double spectacle = cfg.MatchTypes[bk.MatchType].Spectacle + bk.StyleSpectacle;
        var (align, alignTag) = Alignment(bk);
        double taste = audience.Tastes.GetValueOrDefault(bk.MatchType, 1.0), basis = i.DrawScale * pull;
        double feud = Math.Min(100, bk.FeudHeat * bk.FeudTrend);
        int repeats = bk.MatchType == "Standard" ? 0 : Math.Min(bk.SameTypeTonight, i.TypeRepeatMax);

        double raw = 50;
        void Step(string key, double effect, double value, string tag) { raw += effect; Add(key, (1 - smart) * effect, value, tag); }
        Step("star_power", basis + i.Base - 50, pull, pull >= 65 ? "big names" : pull < 50 ? "crowd did not know them" : "modest names");
        Step("alignment", basis * (align - 1), align, alignTag);
        Step("taste", basis * align * (taste - 1), taste, taste > 1 ? "this crowd's kind of match" : "not this crowd's style");
        Step("feud", i.Feud * feud, feud, feud >= 50 ? "hot feud" : "feud gave it meaning");
        if (more > 0) Step("more_stars", more, more, "plenty of names in one match");
        if (bk.Interferers.Count > 0)
        {
            var n = cfg.Interference;
            var stars = bk.Interferers.Select(w => (w.Name, Draw: Draw(w, crowd.TopOver))).OrderByDescending(x => x.Draw).ToList();
            double points = Calc.Clamp((stars[0].Draw - n.DrawFrom) * n.DrawRate * (1 + n.Second * (stars.Count - 1)), n.DrawMin, n.DrawMax);
            Step("run_in", points, stars[0].Draw, points > 0 ? $"big reaction for {stars[0].Name}" : $"few people knew {stars[0].Name}");
        }
        if (spectacle != 0) Step("spectacle", spectacle, spectacle, spectacle > 0 ? "special kind of match" : "uneven sides");
        Step("rematch", i.Rematch * Math.Min(bk.Rematches, i.RematchMax), bk.Rematches, "seen this match too often");
        Step("type_repeat", i.TypeRepeat * repeats, repeats, "same style of match again tonight");
        double before = raw, interest = Calc.Clamp(raw);
        Step("interest_limit", interest - before, before, "interest limit");

        Add("match_quality", smart * (wq - 50), wq, wq >= 50 ? "crowd respected the work" : "crowd saw through the work");
        double stimulus = (1 - smart) * interest + smart * wq;
        // A really hot crowd is an opportunity, not a gift. The match has to be good to make the most of the last part.
        double heat = crowd.Heat <= c.HotFrom ? crowd.Heat : c.HotFrom + (crowd.Heat - c.HotFrom) * Calc.Clamp((wq - c.HotPoor) / (c.HotGreat - c.HotPoor), 0, 1);
        double wind = SecondWind(interest), energy = heat * (1 - c.FatigueDrag * Weariness(crowd.Fatigue) * (1 - wind)), gate = c.GateBase + energy / 100;
        if (cfg.Pacing == null) Add("energy", stimulus * (gate - 1), energy, gate > 1 ? "the crowd was already excited" : crowd.Fatigue > 30 ? "the crowd was tired by then" : "the crowd was quiet going in");
        else
        {
            // Excitement and tiredness are told apart, because a tired crowd can still be an excited one.
            double fresh = c.GateBase + heat / 100;
            Add("energy", stimulus * (fresh - 1), heat, fresh > 1 ? "the crowd was already excited" : "the crowd was quiet going in");
            Add("tired", stimulus * (gate - fresh), crowd.Fatigue, crowd.Fatigue > 30 && wind >= 0.3 ? "a tired crowd, eased by a match this big" : "the crowd was tired by then");
        }
        double gap = 100 * bk.Slot - interest, position = gap > 0 ? -c.SlotShort * gap : -c.SlotOver * gap;
        Add("position", position, bk.Slot, gap > 20 ? (cfg.Spot != null && 100 * bk.Slot - (basis + i.Base) <= 20 ? "not enough interest for this slot" : "slot too big for the names") : gap > 0 ? "a little short of what the slot needs" : "bigger than its slot");
        double follow = -c.Follow * Math.Max(0, crowd.Previous - stimulus - c.FollowMargin);
        Add("follow", follow, crowd.Previous, "hard act to follow");
        double pop = c.FinishPop * (finish - c.FinishNeutral);
        Add("finish_pop", pop, finish, pop > 0 ? "satisfying ending" : "ending deflated the crowd");

        double fake = -cfg.Ewr.LooksFakeRate * bk.Everyone.Average(w => Math.Max(0, cfg.Ewr.LooksFakeFrom - w.Stiffness));
        if (fake != 0) Add("looks_fake", fake, cfg.Ewr.LooksFakeFrom, "punches looked fake");

        double light = 0;
        foreach (var f in LightCrowd(bk)) { log.Add(f); light += f.Effect; }

        double x = stimulus * gate + position + follow + pop + fake + light;
        double soft = x > c.SoftCap ? c.SoftCap + (100 - c.SoftCap) * (1 - Math.Exp(-(x - c.SoftCap) / (100 - c.SoftCap))) : x;
        double cr = Calc.Clamp(soft);
        Add("limit", cr - x, x, "score limit");
        // Taken off last. A hot crowd is near the top of the scale, and would otherwise hardly notice that nobody won.
        if (NoWinnerLetdown(bk) is { Points: < 0 } down)
        {
            double was = cr;
            cr = Calc.Clamp(cr + down.Points);
            Add("no_winner", cr - was, bk.ShowImportance, down.Tag);
        }
        foreach (var (key, points, value, tag) in SeenBefore(bk, taste))
        {
            double was = cr;
            cr = Calc.Clamp(cr + points);
            Add(key, cr - was, value, tag);
        }
        return (cr, interest);
    }

    /// <summary>
    /// How much of the crowd's tiredness an eagerly awaited match pushes aside, 0 to 1. Interest already holds the names, the feud and the title. Here it only makes a penalty smaller and never adds points, so nothing is counted twice.
    /// </summary>
    public double SecondWind(double interest) => cfg.Pacing is not { } p ? 0 : p.Wind * Calc.Clamp((interest - p.WindFrom) / (p.WindFull - p.WindFrom), 0, 1);

    /// <summary>How much tiredness shows, 0 to 1. Halfway is halfway; below that a crowd hides it well, above it they fade quickly.</summary>
    double Weariness(double fatigue) => cfg.Pacing is { } p ? 0.5 * Math.Pow(fatigue / 50, p.Curve) : fatigue / 100;

    /// <summary>How hard a match works the crowd, 0 to 1.</summary>
    public double Intensity(Booking bk, double cr)
    {
        var p = cfg.Pacing!;
        double x = p.Base + p.Pace * (bk.Everyone.Average(w => Actual(bk, w)) - 2) + p.Long * (bk.Minutes - p.LongFrom) / 10 + p.React * (cr - p.ReactFrom) / 100 + p.Toll * (cfg.MatchTypes[bk.MatchType].Toll - 1);
        if (bk.Requested == EffortLevel.Light && bk.Light == LightKind.Comedy) x -= p.Comedy;
        return Calc.Clamp(x, 0, 1);
    }

    /// <summary>What a stretch of the show does to the crowd's energy. Intense segments tire them, calm ones let them breathe, and a bigger event gives them more to start with.</summary>
    public Crowd Tire(Crowd crowd, double intensity, double minutes)
    {
        var p = cfg.Pacing!;
        double fresh = cfg.CrowdUpdate.StartFatigue, over = intensity - p.Calm;
        double change = over > 0 ? p.Tire * over * minutes * (1 - p.Endurance * Calc.Clamp((crowd.Importance - p.EnduranceFrom) / (1 - p.EnduranceFrom), 0, 1)) * Math.Max(0, 1 - crowd.Fatigue / p.Full)
            : p.Rest * over / p.Calm * minutes * Math.Max(0, crowd.Fatigue - fresh) / p.RestSpan;
        // Rest can bring a crowd back to how it arrived, never fresher than that.
        return crowd with { Fatigue = Calc.Clamp(over > 0 ? crowd.Fatigue + change : Math.Max(Math.Min(fresh, crowd.Fatigue), crowd.Fatigue + change)) };
    }

    double SceneIntensity(string scene) => cfg.Pacing!.Scenes[scene];

    Crowd CrowdAfterMatch(Booking bk, Crowd crowd, double cr, double interest)
    {
        if (cfg.Pacing == null) return NextCrowd(crowd, cr, bk.Minutes);
        var next = NextCrowd(crowd with { Fatigue = crowd.Fatigue * (1 - SecondWind(interest)) }, cr, bk.Minutes);
        // A few quiet minutes between big matches don't undo the excitement of the night.
        double moved = Math.Min(1, bk.Minutes / cfg.Pacing.FollowMinutes);
        return next with { Heat = crowd.Heat + moved * (next.Heat - crowd.Heat), Fatigue = Tire(crowd, Intensity(bk, cr), bk.Minutes).Fatigue };
    }

    public Crowd NextCrowd(Crowd crowd, double cr, double minutes)
    {
        var u = cfg.CrowdUpdate;
        double up = cr - crowd.Heat;
        return crowd with
        {
            Heat = Calc.Clamp(crowd.Heat + u.HeatFollow * up * (up > 0 ? 1 - u.FatigueSlows * crowd.Fatigue / 100 : 1) + u.HeatDrift * (u.HeatHome - crowd.Heat)),
            Fatigue = Calc.Clamp(crowd.Fatigue + u.FatigueRate * minutes * (u.FatigueBase + u.FatigueCr * cr / 100)),
            Previous = cr
        };
    }

    public Crowd QuietSegment(Crowd crowd, double minutes)
    {
        var u = cfg.CrowdUpdate;
        return crowd with
        {
            Heat = Calc.Clamp(crowd.Heat + u.QuietDrift * (u.HeatHome - crowd.Heat) - u.QuietLoss),
            Fatigue = Calc.Clamp(crowd.Fatigue - u.QuietRest * minutes)
        };
    }

    /// <summary>The crowd before anything has happened. A bigger show starts hotter.</summary>
    public Crowd OpeningCrowd(double topOver, string audience, double importance = 0.3, Luck? luck = null)
    {
        var u = cfg.CrowdUpdate;
        double heat = u.StartHeat;
        if (u.StartHeats?.Where(r => importance >= r.From - 1e-9).MaxBy(r => r.From) is { } size)
            heat = Calc.Clamp(size.Usual + (luck == null ? 0 : u.StartSwing * luck.Normal("start_heat", 2, true)), size.Low, size.High);
        return new(heat, u.StartFatigue, 0, topOver, audience) { Importance = importance };
    }

    // ----- Booking execution -----
    FinishRules Rules(Finish f) => cfg.Finishes[f switch
    {
        Finish.Clean => "clean", Finish.Cheating => "cheating", Finish.Interference => "interference",
        Finish.Draw => "draw", Finish.Disqualification => "dq", Finish.Backfire => "backfire", _ => "no_contest"
    }];

    public double FinishScore(Booking bk)
    {
        var (f, adj) = (Rules(bk.Finish), cfg.FinishAdjust);
        double x = f.Base + bk.FeudStage switch { FeudStage.Build => f.Build, FeudStage.Blowoff => f.Blowoff, _ => f.None };
        bool judged = bk.Finish == Finish.NoContest && cfg.NoContest != null;
        if (judged) x = NoContestScore(bk, cfg.NoContest!);
        var types = bk.Winners.SelectMany(w => w.FinisherTypes).ToList();
        if (bk.Finish is Finish.Clean or Finish.Cheating or Finish.Interference or Finish.Backfire && bk.UsesSignatureFinisher && types.Count > 0)
        {
            x += adj.Signature;
            var fit = cfg.MatchTypes[bk.MatchType].Finishers;
            if (bk.Winners.Count == 1 ? fit.Contains(types[Math.Min(bk.FinisherSlot, types.Count - 1)]) : types.Any(fit.Contains)) x += adj.TypeFit;
        }
        if (bk.Finish is Finish.Clean or Finish.Cheating or Finish.Interference or Finish.Backfire) x += bk.TeamFinish;
        // A submission match needs someone on the winning side who can actually make people tap out.
        if (bk.Finish is Finish.Clean or Finish.Cheating or Finish.Interference or Finish.Backfire && cfg.MatchTypes[bk.MatchType].NeedsFinisher is { } need && !types.Contains(need)) x += cfg.Teams.MissingFinisher;
        if (bk.Finish != Finish.Clean) x += adj.Repeat * bk.SameFinishTonight + (bk.TitleMatch ? adj.TitleUnclean : 0);
        if (bk.Interferers.Count > 0)
            x += cfg.Interference.Logic * bk.InterferenceLogic + (bk.Finish switch { Finish.Disqualification => cfg.Interference.DqReason, Finish.NoContest => cfg.Interference.NoContestReason, _ => 0 });
        return Calc.Clamp(judged ? Math.Min(x, cfg.NoContest!.Best) : x);
    }

    /// <summary>The feud was meant to be settled in this match.</summary>
    static bool EndsFeud(Booking bk) => bk.FeudStage == FeudStage.Blowoff || bk.Purpose == Purpose.EndFeud;

    /// <summary>How much a match without a winner does for the story, 0 to 1. The booker's plan counts, and so do the heat of the feud and a fight that goes on after the bell.</summary>
    public double StorySense(Booking bk) => cfg.NoContest is not { } n || EndsFeud(bk) ? 0
        : Calc.Clamp((bk.FeudStage == FeudStage.Build || bk.Purpose == Purpose.BuildFeud ? n.Building : 0) + n.Heat * Math.Min(1, bk.FeudHeat / n.FullHeat) + (bk.FightsOn ? n.FightsOn : 0), 0, 1);

    static NoContestEvent EventSize(NoContestRules n, double importance)
    {
        var e = n.Events;
        if (importance <= e[0].Importance) return e[0];
        for (int i = 1; i < e.Length; i++)
        {
            if (importance > e[i].Importance) continue;
            double x = (importance - e[i - 1].Importance) / (e[i].Importance - e[i - 1].Importance);
            return new(importance, e[i - 1].Finish + x * (e[i].Finish - e[i - 1].Finish), e[i - 1].Crowd + x * (e[i].Crowd - e[i - 1].Crowd));
        }
        return e[^1];
    }

    double NoContestScore(Booking bk, NoContestRules n) => (EndsFeud(bk) ? n.FeudEnding : n.Pointless + (n.Purposeful - n.Pointless) * StorySense(bk)) + EventSize(n, bk.ShowImportance).Finish + n.Repeated[Math.Min(bk.RecentNoWinner, n.Repeated.Length - 1)];

    /// <summary>What the crowd takes off for going home without a winner, and why.</summary>
    (double Points, string Tag) NoWinnerLetdown(Booking bk)
    {
        if (cfg.NoContest is not { } n || bk.Finish != Finish.NoContest) return (0, "");
        double size = EventSize(n, bk.ShowImportance).Crowd * (1 - n.StoryEases * StorySense(bk)), again = n.RepeatedCrowd[Math.Min(bk.RecentNoWinner, n.RepeatedCrowd.Length - 1)], end = EndsFeud(bk) ? n.FeudEndingCrowd : 0;
        return (size + again + end, end < 0 ? "the feud never got its ending" : again < size ? "another match without a winner" : "the crowd wanted a winner at a show this big");
    }

    /// <summary>What the crowd takes off because it has seen this tonight already: the same opponents, the same people, or one special match too many.</summary>
    IEnumerable<(string Key, double Points, double Value, string Tag)> SeenBefore(Booking bk, double taste)
    {
        if (cfg.Tonight is not { } t) yield break;
        double met = Math.Min(bk.MetTonight, t.SameMatch.Length - 1);
        int i = Math.Min((int)met, t.SameMatch.Length - 2);
        double again = t.SameMatch[i] + (t.SameMatch[i + 1] - t.SameMatch[i]) * (met - i);
        if (again < 0) yield return ("same_match", again, bk.MetTonight, "they already fought tonight");
        // People who meet the same opponents again were in the ring before too. That is one complaint, not two.
        double tired = Math.Max(t.WrestledMax, t.Wrestled * Math.Max(0, bk.WrestledTonight - bk.MetTonight));
        if (tired < 0) yield return ("wrestled", tired, bk.WrestledTonight, "seen wrestling earlier tonight");
        int over = cfg.MatchTypes[bk.MatchType].Core ? 0 : bk.SpecialsTonight - t.SpecialFree;
        if (over > 0) yield return ("specials", Math.Max(t.SpecialMax, t.Special * over) * (taste > 1 ? t.SpecialLoved : 1), bk.SpecialsTonight, "too many special matches tonight");
    }

    /// <summary>What seeing it all before will cost the final rating of this match, for a warning ahead of time.</summary>
    public double SeenBeforeCost(Booking bk, string audience, string key) => -cfg.Weights.Cr * SeenBefore(bk, cfg.Audience(audience).Tastes.GetValueOrDefault(bk.MatchType, 1.0)).Where(x => x.Key == key).Sum(x => x.Points);

    /// <summary>A match that is too small for its place on the card, and why.</summary>
    /// <param name="Cost">Final rating points lost to it.</param>
    /// <param name="Names">The names are the problem. If not, something else holds the match back, and Why says what.</param>
    /// <param name="Weak">The side that is short of names, or nobody when it is all of them.</param>
    public sealed record SpotProblem(double Cost, bool Names, IReadOnlyList<Worker> Weak, string Why);

    /// <summary>Null when the match fits its place, or loses too little to mention.</summary>
    public SpotProblem? TooSmall(Booking bk, Crowd crowd)
    {
        if (cfg.Spot is not { } s) return null;
        var log = Run(bk, crowd).Factors.Where(f => f.Score == Score.CR).ToList();
        double Rating(double points) => -points * cfg.Weights.Cr;
        double cost = Rating(log.First(f => f.Key == "position").Effect);
        if (cost < s.Cost) return null;
        // What the names alone would bring, before heroes and villains, the feud and the rest are counted.
        double names = cfg.Interest.DrawScale * log.First(f => f.Key == "star_power").Value + cfg.Interest.Base;
        if (Rating(-cfg.Crowd.SlotShort * (100 * bk.Slot - names)) < s.Cost)
            return new(cost, false, [], log.Where(f => f.Effect < 0 && f.Key is "alignment" or "taste" or "run_in" or "spectacle" or "rematch" or "type_repeat").MinBy(f => f.Effect)?.Tag ?? "not much to care about");
        var appeal = bk.Sides.Select(x => SideValue(x.Select(w => Draw(w, crowd.TopOver)), cfg.Teams.DrawFade)).ToList();
        var weak = bk.Sides.Where((_, i) => appeal[i] < appeal.Max() - s.WeakSide).ToList();
        return new(cost, true, weak.Count == 1 ? weak[0] : [], "");
    }

    double Strength(Worker w, double topOver) => cfg.Result.Popularity * Popularity(w, topOver) + cfg.Result.Momentum * (50 + 50 * w.Momentum);

    /// <summary>A side is as strong as its best member, plus some help from each partner.</summary>
    double SideStrength(IReadOnlyList<Worker> side, double topOver)
    {
        var v = side.Select(w => Strength(w, topOver)).OrderDescending().ToList();
        return v[0] + cfg.Teams.Backup * v.Skip(1).Sum();
    }

    double Upset(Booking bk, double topOver) => bk.Sides.Skip(1).Average(s => SideStrength(s, topOver)) - SideStrength(bk.Winners, topOver);

    /// <summary>Endings that make sense: nobody can be disqualified when there are no rules, or when three or more sides are in the ring.</summary>
    public bool Allows(string matchType, int sides, Finish finish) => finish != Finish.Disqualification || !(cfg.MatchTypes[matchType].NoDq || sides > 2);

    /// <summary>How well these wrestlers can deliver the instruction, -20 to +20.</summary>
    public double InstructionFit(Booking bk, double topOver)
    {
        var all = bk.Everyone.ToList();
        double gap = -Upset(bk, topOver);
        var skill = bk.Sides.Select(side => SideValue(side.Select(w => Contribution(w, bk.MatchType)), cfg.Teams.HideWeak)).ToList();
        double x = bk.Instruction switch
        {
            Instruction.BackAndForth => 20 - 1.2 * (skill.Max() - skill.Min()),
            Instruction.DominantWin => (gap - 10) / 1.5,
            Instruction.UnderdogComeback => -gap / 1.5 - (SideDisposition(bk.Winners) == "Heel" ? 10 : 0),
            Instruction.TechnicalShowcase => 0.8 * (LowerHalf(all.Select(w => w.Technical).ToList()) - 55) + (bk.MatchType == "Technical" ? 5 : 0),
            Instruction.WildBrawl => 0.8 * (LowerHalf(all.Select(w => w.Brawling).ToList()) - 55) + (bk.MatchType == "Brawl" ? 5 : 0),
            Instruction.HighFlyingShowcase => 0.8 * (LowerHalf(all.Select(w => w.Speed).ToList()) - 55) + (bk.MatchType == "High-Flying" ? 5 : 0),
            Instruction.ProtectLoser => 0.5 * (bk.Sides.Skip(1).Average(s => SideStrength(s, topOver)) - 60) + (bk.Finish != Finish.Clean ? 5 : -10),
            _ => 0
        };
        return Calc.Clamp(x, -cfg.Story.FitLimit, cfg.Story.FitLimit);
    }

    double BookingExecution(Booking bk, Crowd crowd, double wq, double cr, Crowd after, double finish, List<Factor> log)
    {
        var (r, st, sl, w) = (cfg.Result, cfg.Story, cfg.Storyline, cfg.BookingWeights);
        double story = Calc.Clamp(st.Base + st.Psychology * bk.Everyone.Average(x => x.Hidden.Psychology) + InstructionFit(bk, crowd.TopOver));
        bool Hurt(Worker x) => bk.BeatenDown.Any(y => y.Id == x.Id);
        double upset = Upset(bk, crowd.TopOver), result = r.Base;
        if (bk.HasWinner)
        {
            double excuse = Math.Min(r.ExcuseCap, Rules(bk.Finish).Excuse + (bk.Purpose == Purpose.Elevate ? r.ElevateExcuse : 0) + (bk.Sides.Count > 2 ? cfg.Teams.MultiExcuse : 0) + (bk.Sides.Skip(1).Any(s => s.Any(Hurt)) ? cfg.PreMatch.Excuse : 0));
            result = Calc.Clamp(r.Base - r.UpsetRate * Math.Max(0, upset - r.FreeUpset) * (1 - excuse) - r.MismatchRate * Math.Max(0, -upset - r.MismatchFree));
        }
        double storyline = bk.FeudStage == FeudStage.None ? sl.NoFeud : Calc.Clamp(sl.Base + sl.Advance * bk.Advance + sl.Rematch * Math.Min(bk.Rematches, sl.RematchMax));
        bool clean = bk.Finish == Finish.Clean;
        double achieved = bk.Purpose switch
        {
            Purpose.Elevate => upset / 30 * (clean ? 1 : 0.5),
            Purpose.BuildFeud => (cr - 50) / 25,
            Purpose.EndFeud => (cr - 60) / 25 - (clean ? 0 : 0.5),
            Purpose.Showcase => (wq - 60) / 20,
            Purpose.WarmUp => (after.Heat - crowd.Heat) / 10,
            Purpose.CoolDown => (8 - (after.Fatigue - crowd.Fatigue)) / 5,
            _ => 0
        };
        double purpose = 50 + 50 * Calc.Clamp(achieved, -1, 1), total = 0;
        void Part(string key, double weight, double v, string good, string bad) { total += weight * v; log.Add(new(Score.BE, key, weight * (v - 50), v, v >= 50 ? good : bad)); }
        Part("finish", w.Finish, finish, "the finish fit the moment", "wrong finish for the moment");
        Part("story", w.Story, story, "the story suited them", "the story did not suit them");
        Part("result", w.Result, result, "the result made sense", "the result was hard to believe");
        Part("storyline", w.Storyline, storyline, "the story moved on", "the story stalled");
        Part("purpose", w.Purpose, purpose, "the match did its job", "the match missed its goal");
        if (Squash(bk, crowd.TopOver) is { } squash)
        {
            double change = Calc.Clamp(total + squash.Effect) - total;
            log.Add(squash with { Effect = change }); total += change;
        }
        if (bk.HasWinner && bk.Winners.Any(Hurt) && SideDisposition(bk.Winners) == "Face")
        {
            double more = Math.Min(cfg.PreMatch.Comeback, 100 - total);
            log.Add(new(Score.BE, "comeback", more, more, "won after being attacked")); total += more;
        }
        if (bk.OffScript)
        {
            double lost = Math.Max(cfg.Backstage.OffScriptBooking, -total);
            log.Add(new(Score.BE, "off_script", lost, lost, "the plan fell apart")); total += lost;
        }
        return total;
    }

    // ----- The whole match -----
    sealed record Pass(Scores Scores, List<Factor> Factors, Crowd After, MatchDetail Detail);

    Pass Run(Booking bk, Crowd crowd, double wqAdd = 0, double crAdd = 0, IEnumerable<Factor>? wqExtra = null, IEnumerable<Factor>? crExtra = null)
    {
        var log = new List<Factor>(32);
        double finish = FinishScore(bk);
        var (w0, detail) = WrestlingQuality(bk, crowd.TopOver, log);
        double wq = Calc.Clamp(w0 + wqAdd);
        if (wqExtra != null) log.AddRange(wqExtra);
        if (Math.Abs(wq - w0 - wqAdd) > 1e-9) log.Add(new(Score.WQ, "luck_limit", wq - w0 - wqAdd, wq, "score limit"));
        var (c0, interest) = CrowdReaction(bk, crowd, wq, finish, log);
        double cr = Calc.Clamp(c0 + crAdd);
        if (crExtra != null) log.AddRange(crExtra);
        if (Math.Abs(cr - c0 - crAdd) > 1e-9) log.Add(new(Score.CR, "luck_limit", cr - c0 - crAdd, cr, "score limit"));
        var after = CrowdAfterMatch(bk, crowd, cr, interest);
        double be = BookingExecution(bk, crowd, wq, cr, after, finish, log);
        double final = Calc.Clamp(cfg.Weights.Wq * wq + cfg.Weights.Cr * cr + cfg.Weights.Be * be - cfg.Disaster.Rate * Math.Max(0, cfg.Disaster.Threshold - be));
        return new(new(wq, cr, be, final), log, after, detail with { Interest = interest });
    }

    double PerformanceSd(Worker w) => cfg.Luck.Performance * (cfg.Luck.ConsistencyBase - cfg.Luck.ConsistencyEffect * w.Hidden.Consistency / 100);

    double BotchChance(Booking bk)
    {
        var v = cfg.Events;
        double p = (v.BotchBase + v.BotchConsistency * (1 - bk.Everyone.Min(w => w.Hidden.Consistency) / 100)
                 + (bk.Instruction is Instruction.HighFlyingShowcase or Instruction.WildBrawl ? v.BotchRisk : 0) + cfg.MatchTypes[bk.MatchType].BotchRisk)
                 * (1 + cfg.Teams.ExtraBotch * (bk.Everyone.Count() - 2) * (1 - (cfg.Partners?.Steady ?? 0) * bk.Familiar));
        return (bk.MatchType == "Standard" ? p * v.BotchStandardFactor : p) * bk.BotchFactor
             * (1 + cfg.Ewr.MoraleBotch * Math.Max(0, 50 - bk.Everyone.Min(w => w.Morale)) / 50)
             // Pushing hard and working tired both lead to mistakes.
             * (1 + cfg.Effort.Botch * bk.Everyone.Average(w => Math.Max(0, Actual(bk, w) - 2))) * (1 + cfg.Effort.TiredBotch * bk.Everyone.Average(w => cfg.Fitness.FatigueWeight * w.Fatigue) / 50);
    }

    void Check(Booking bk)
    {
        if (bk.Sides.Count < 2 || bk.Sides.Any(s => s.Count == 0)) throw new ArgumentException("A match needs at least two sides with someone on each.");
        if (bk.Everyone.Concat(bk.Interferers).Select(w => w.Id).Distinct().Count() != bk.Everyone.Count() + bk.Interferers.Count) throw new ArgumentException("The same wrestler is in the match twice.");
        if (!cfg.MatchTypes.ContainsKey(bk.MatchType)) throw new ArgumentException($"There is no match type called {bk.MatchType}.");
    }

    /// <summary>Several workers' good and bad nights partly cancel out, but not so much that big matches lose all luck.</summary>
    double Performance(Booking bk, Luck luck)
    {
        var all = bk.Everyone.ToList();
        double sum = 0;
        for (int i = 0; i < all.Count; i++) sum += PerformanceSd(all[i]) * luck.Normal($"perf{i + 1}", cfg.Luck.DrawLimit);
        return sum / all.Count * Math.Sqrt(all.Count / 2.0);
    }

    /// <summary>Run one match. Leave luck out to get the expected scores only.</summary>
    public MatchResult Evaluate(Booking bk, Crowd crowd, Luck? luck = null)
    {
        Check(bk);
        var expected = Run(bk, crowd);
        if (luck == null)
            return new(expected.Scores, expected.Scores, 0, 0, 0, [], expected.Factors, expected.After, expected.Detail, new Dictionary<int, int>());

        var (k, v) = (cfg.Luck, cfg.Events);
        double performance = Performance(bk, luck);
        double mood = k.ShowMood * luck.Normal("mood", k.DrawLimit, true) + k.SegmentMood * luck.Normal("segmood", k.DrawLimit);
        // Ordinary luck may never move the final rating by more than the limit.
        double scale = 1;
        for (int n = 0; n < 6; n++)
        {
            double move = Run(bk, crowd, performance * scale, mood * scale).Scores.Final - expected.Scores.Final;
            if (Math.Abs(move) <= k.FinalLimit + 1e-9) break;
            scale *= k.FinalLimit / Math.Abs(move);
        }
        performance *= scale; mood *= scale;

        List<Factor> wx = [new(Score.WQ, "performance", performance, performance, performance > 0 ? "a good night" : "an off night")];
        List<Factor> cx = [new(Score.CR, "mood", mood, mood, mood > 0 ? "an easy crowd to please" : "a hard crowd to please")];
        List<string> events = [];
        if (luck.Uniform("botch") < BotchChance(bk))
        {
            double e = -(v.BotchMin + (v.BotchMax - v.BotchMin) * luck.Uniform("botch_size"));
            wx.Add(new(Score.WQ, "botch", e, e, "a visible botch")); events.Add("botch");
        }
        if (luck.Uniform("magic") < v.Magic)
        {
            double e = v.MagicMin + (v.MagicMax - v.MagicMin) * luck.Uniform("magic_size");
            wx.Add(new(Score.WQ, "magic", e, e, "one of those magic nights"));
            cx.Add(new(Score.CR, "magic", e, e, "one of those magic nights")); events.Add("magic");
        }
        var weeks = new Dictionary<int, int>();
        string? hurt = null;
        int n1 = 0;
        foreach (var side in bk.Sides)
        foreach (var w in side)
        {
            int n = ++n1;
            double stiff = bk.Sides.Where(s => s != side).SelectMany(s => s).Average(o => o.Stiffness);
            double p = (v.InjuryBase + v.InjuryStiffness * stiff / 100 + v.InjuryCondition * (1 - Physical(w) / 100)
                        + cfg.Ewr.TooStiffInjury * Math.Max(0, stiff - cfg.Ewr.TooStiffFrom) / (100 - cfg.Ewr.TooStiffFrom)) * cfg.MatchTypes[bk.MatchType].InjuryFactor
                        * (w.Traits.Contains("High Spots") ? 1 + cfg.Ewr.HighSpotsInjury : 1) * EffortInjury(bk, w);
            if (luck.Uniform($"injury{n}") >= p / 2) continue;
            hurt ??= w.Name;
            weeks[w.Id] = InjuryWeeks(w, luck.Uniform($"weeks{n}"));
        }
        if (hurt != null) { wx.Add(new(Score.WQ, "injury", -v.InjuryWq, weeks.Count, $"{hurt} was hurt")); events.Add("injury"); }

        var actual = Run(bk, crowd, wx.Sum(f => f.Effect), cx.Sum(f => f.Effect), wx, cx);
        double ordinary = Run(bk, crowd, performance, mood).Scores.Final - expected.Scores.Final;
        return new(actual.Scores, expected.Scores, performance, mood, ordinary, events, actual.Factors, actual.After, actual.Detail, weeks);
    }

    /// <summary>Most injuries are short. Older wrestlers take longer to come back.</summary>
    int InjuryWeeks(Worker w, double roll) =>
        (int)Math.Round((cfg.Events.InjuryWeeksMin + (cfg.Events.InjuryWeeksMax - cfg.Events.InjuryWeeksMin) * Math.Pow(roll, 2)) * (1 + cfg.Ewr.AgeRecovery * Math.Max(0, w.Age - cfg.Ewr.AgeFrom)));

    public const string SmallNames = "the names may be small for this spot", WeakFinish = "the finish may not go down well";

    /// <summary>What the booker may see before the show. Uses their belief, never the true chemistry.</summary>
    public Preview Preview(Booking bk, Crowd crowd, double belief, double beliefSd)
    {
        var r = Run(bk with { Chemistry = Calc.Clamp(belief, -1, 1) }, crowd);
        double reach = cfg.Weights.Wq + cfg.Weights.Cr * cfg.Audience(crowd.Audience).Smartness;
        int count = bk.Everyone.Count();
        double performance = Math.Sqrt(bk.Everyone.Sum(w => Math.Pow(PerformanceSd(w), 2))) / count * Math.Sqrt(count / 2.0);
        double mood = Math.Sqrt(Math.Pow(cfg.Luck.ShowMood, 2) + Math.Pow(cfg.Luck.SegmentMood, 2));
        double sd = Math.Sqrt(Math.Pow(reach * performance, 2) + Math.Pow(cfg.Weights.Cr * mood, 2) + Math.Pow(reach * r.Scores.Wq * cfg.Chemistry.Effect * beliefSd, 2));
        List<string> warnings = [];
        if (crowd.Fatigue > 30) warnings.Add("the crowd may be tired by this point");
        if (bk.Minutes > r.Detail.SustainableMinutes) warnings.Add("this may be longer than they can sustain");
        if (bk.Minutes < r.Detail.MinimumMinutes) warnings.Add("this may be too short to tell the story");
        if (cfg.Spot != null ? TooSmall(bk, crowd) is { Names: true } : r.Detail.Interest < 100 * bk.Slot - 20) warnings.Add(SmallNames);
        if (FinishScore(bk) < 50) warnings.Add(WeakFinish);
        return new(r.Scores.Final, Calc.Clamp(r.Scores.Final - 2 * sd), Calc.Clamp(r.Scores.Final + 2 * sd), warnings);
    }

    // ----- After the match -----
    public IReadOnlyDictionary<int, AfterMatch> After(Booking bk, MatchResult res, Crowd crowd)
    {
        var (g, t) = (cfg.After, cfg.Teams);
        var changes = new Dictionary<int, AfterMatch>();
        for (int s = 0; s < bk.Sides.Count; s++)
        {
            var side = bk.Sides[s];
            var rivals = (s == 0 ? bk.Sides.Skip(1) : bk.Sides.Take(1)).SelectMany(x => x).ToList();
            // A loss counts for less when several sides lost, because most of them were never beaten themselves.
            double won = !bk.HasWinner ? 0 : s == 0 ? 1 : -1.0 / (bk.Sides.Count - 1);
            // Partners share the work, and extra sides give everyone time to breathe.
            double share = (t.WorkFloor + (1 - t.WorkFloor) / side.Count) * Math.Max(0.5, 1 - t.MultiWork * (bk.Sides.Count - 2));
            double stiff = bk.Sides.Where(x => x != side).SelectMany(x => x).Average(o => o.Stiffness);
            foreach (var w in side)
            {
                double cost = share * bk.Minutes * (g.CostBase + g.CostStiffness * stiff / 100) * (g.CostCeiling - g.CostStamina * w.Hidden.Stamina / 100)
                            + (res.Detail.CarrierId == w.Id ? g.CostCarry * res.Detail.Carry : 0);
                double pop = Popularity(w, crowd.TopOver), opp = rivals.Max(r => Popularity(r, crowd.TopOver));
                double usual = g.UsualBase + g.UsualPopularity * pop;    // the reaction someone this popular normally gets
                double momentum = Calc.Clamp(g.MomentumKeep * w.Momentum + g.MomentumResult * won + g.MomentumCr * (res.Actual.Cr - usual), -1, 1);
                double over = g.OverRate * (res.Actual.Cr - usual) + g.OverResult * won;
                if (won > 0 && opp > pop + 5) over += g.OverGiant;
                if (won < 0 && opp < pop - 5) over += g.OverGiantLoss * won;
                if (over > 0 && w.Traits.Contains("Superstar Look")) over *= 1 + cfg.Ewr.SuperstarOver;
                over = Calc.Clamp(over, -g.OverLimit, g.OverLimit);
                double morale = MoraleChange(bk, res, w, won, pop, opp);
                var f = cfg.Fitness;
                if (!f.Split) { changes[w.Id] = new(cost, momentum, over, 0, morale); continue; }
                // A match mostly costs fatigue. A little of it becomes lasting wear, more when someone was tired already.
                double effort = cost * EffortCost(bk, w), tired = effort * cfg.MatchTypes[bk.MatchType].Toll, wear = effort * f.Wear * (1 + w.Fatigue / f.WearTired) + (res.InjuryWeeks.TryGetValue(w.Id, out int weeks) ? f.InjuryWear + f.InjuryWeek * weeks : 0);
                changes[w.Id] = new(wear, momentum, over, tired, morale);
            }
        }
        return changes;
    }

    /// <summary>
    /// How someone feels afterwards. A great match lifts everyone, win or lose. Losing cleanly to a smaller name stings, more with a poor attitude, and so does being ordered to lose or getting hurt.
    /// </summary>
    double MoraleChange(Booking bk, MatchResult res, Worker w, double won, double pop, double opp)
    {
        double asked = bk.Work.FirstOrDefault(r => r.Worker.Id == w.Id)?.MoraleChange ?? 0;
        if (cfg.After.Morale is not { } m) return asked;
        double x = asked + Calc.Clamp((res.Actual.Final - m.QualityFrom) * m.Quality, m.QualityMin, m.QualityMax) + (won > 0 ? m.Win : 0);
        if (won < 0 && bk.Finish == Finish.Clean && !bk.OffScript) x -= Math.Min(m.CleanLossMax, m.CleanLoss * Math.Max(0, pop - opp - m.CleanLossGap)) * (1.5 - w.Attitude / 100) * -won;
        var job = bk.Effort.Where(e => e.Key == "job" && e.Worker.Id == w.Id).ToList();
        if (job.Count > 0) x -= bk.OffScript && won > 0 ? 0 : job.Any(e => e.Tag.Contains("forced")) ? m.Forced : m.Unhappy;
        if (res.InjuryWeeks.ContainsKey(w.Id)) x -= m.Hurt;
        return Calc.Clamp(x, -m.Limit, m.Limit);
    }

    /// <summary>Crowd expectation for a card of any size, read off the eight-match pattern.</summary>
    public double SlotExpectation(int position, int count)
    {
        var s = cfg.Slots;
        if (count <= 1) return s[^1];
        double x = (double)position / (count - 1) * (s.Length - 1);
        int i = Math.Min((int)x, s.Length - 2);
        return s[i] + (s[i + 1] - s[i]) * (x - i);
    }

    public double ShowRating(IReadOnlyList<(double Final, double Slot)> matches)
    {
        if (matches.Count == 1) return matches[0].Final;
        var under = matches.Take(matches.Count - 1).ToList();
        double m = cfg.ShowRating.MainEvent;
        return m * matches[^1].Final + (1 - m) * under.Sum(x => x.Final * x.Slot) / under.Sum(x => x.Slot);
    }
}
