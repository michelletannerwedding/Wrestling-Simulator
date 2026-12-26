using WrestlingSim.Data;
using WrestlingSim.Engine;
using WrestlingSim.Shows;

namespace WrestlingSim.App;

/// <summary>The engine, the starting world and its shows, or the reason they could not be loaded.</summary>
public sealed record GameData(MatchEngine? Engine, World? World, string? Problem)
{
    public ShowConfig? ShowRules { get; init; }
    public ShowCatalog? Catalog { get; init; }
    /// <summary>The starting database. Every new game begins as a copy of it.</summary>
    public string Scenario { get; init; } = "";
    public string Saves { get; init; } = SaveGame.DefaultFolder;

    public ShowNight Night(SaveGame game) => new(World!, Engine!, ShowRules!, game.Show, game.Seed);

    public static GameData TryLoad(string? folder = null)
    {
        folder ??= Path.Combine(AppContext.BaseDirectory, "data");
        string settings = Path.Combine(folder, "engine_config.json"), shows = Path.Combine(folder, "show_config.json"), scenario = Path.Combine(folder, "wrestling_sim_scenario_1997.sqlite");
        try
        {
            if (!File.Exists(settings) || !File.Exists(shows) || !File.Exists(scenario))
                return new(null, null, "The data folder is missing. Extract the whole zip and keep the data folder next to WrestlingSim.exe.");
            var rules = ShowConfig.Load(shows);
            return new(new MatchEngine(EngineConfig.Load(settings)), World.Load(scenario), null) { ShowRules = rules, Catalog = ShowCatalog.Load(scenario, rules), Scenario = scenario };
        }
        catch (Exception e)
        {
            return new(null, null, $"The game data could not be read. Extract the zip again to replace it. ({e.Message})");
        }
    }
}
