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
        Save();
    }

    public void PickedMode(string game, int mode) => Modes[game] = mode;

    private void Save()
    {
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new Saved { Recent = Recent, Modes = Modes }));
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
    }
}
