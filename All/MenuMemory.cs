using System.Text.Json;

namespace All;

/// <summary>
/// What the menu remembers between boots: the last eight games played (newest first) and the
/// mode last picked for each game. Kept in a small JSON file; a missing or broken file just
/// means starting fresh, and a failed save is logged and ignored.
/// </summary>
public sealed class MenuMemory
{
    public const int RecentCount = 8;
    private readonly string? path;

    public List<string> Recent { get; private set; } = new();
    public Dictionary<string, int> Modes { get; private set; } = new();
    /// <summary>How many times each game has been started, for the Top Plays shelf.</summary>
    public Dictionary<string, int> Plays { get; private set; } = new();
    /// <summary>Seconds spent in each game.</summary>
    public Dictionary<string, double> Seconds { get; private set; } = new();

    /// <summary>The most-played games, most first: started at least twice, up to <see cref="RecentCount"/>.</summary>
    public IEnumerable<string> MostPlayed =>
        Plays.Where(p => p.Value >= 2).OrderByDescending(p => p.Value)
            .ThenByDescending(p => Seconds.GetValueOrDefault(p.Key)).Take(RecentCount).Select(p => p.Key);

    /// <param name="path">The file, or null to remember nothing past this run.</param>
    public MenuMemory(string? path)
    {
        this.path = path;
        if (path == null || !File.Exists(path)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path));
            if (saved?.Recent != null) Recent = saved.Recent.Take(RecentCount).ToList();
            if (saved?.Modes != null) Modes = saved.Modes;
            if (saved?.Plays != null) Plays = saved.Plays;
            if (saved?.Seconds != null) Seconds = saved.Seconds;
        }
        catch (Exception e)
        {
            Console.WriteLine($"Menu memory unreadable, starting fresh: {e.Message}");
        }
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".arcade", "menu.json");

    public int ModeFor(string game, int modeCount) =>
        Modes.TryGetValue(game, out var i) && i >= 0 && i < modeCount ? i : 0;

    public void Played(string game, int mode)
    {
        Recent.Remove(game);
        Recent.Insert(0, game);
        if (Recent.Count > RecentCount) Recent.RemoveRange(RecentCount, Recent.Count - RecentCount);
        Modes[game] = mode;
        Plays[game] = Plays.GetValueOrDefault(game) + 1;
        Save();
    }

    /// <summary>Adds the time a game was played for, once it's over.</summary>
    public void PlayedFor(string game, double seconds)
    {
        Seconds[game] = Math.Round(Seconds.GetValueOrDefault(game) + Math.Max(0, seconds));
        Save();
    }

    public void PickedMode(string game, int mode) => Modes[game] = mode;

    private void Save()
    {
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new Saved { Recent = Recent, Modes = Modes, Plays = Plays, Seconds = Seconds }));
        }
        catch (Exception e)
        {
            Console.WriteLine($"Menu memory not saved: {e.Message}");
        }
    }

    private sealed class Saved
    {
        public List<string>? Recent { get; set; }
        public Dictionary<string, int>? Modes { get; set; }
        public Dictionary<string, int>? Plays { get; set; }
        public Dictionary<string, double>? Seconds { get; set; }
    }
}
