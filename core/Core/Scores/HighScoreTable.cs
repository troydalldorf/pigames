using System.Text.Json;

namespace Core.Scores;

public record HighScoreEntry(string Initials, int Score, DateTime When);

/// <summary>
/// A game's top scores, saved as JSON so they survive restarts and rebuilds. Tables live in
/// <c>$PIGAMES_DATA/highscores</c> if that's set, otherwise <c>~/.local/share/pigames/highscores</c>
/// (outside the build folders, so a clean build or re-clone doesn't wipe them).
/// </summary>
public class HighScoreTable
{
    public const int MaxEntries = 10;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly List<HighScoreEntry> entries;

    private HighScoreTable(string key, string filePath, List<HighScoreEntry> entries)
    {
        Key = key;
        FilePath = filePath;
        this.entries = entries;
    }

    /// <summary>The table's name, which is also its file name: "breakout-1p", say.</summary>
    public string Key { get; }

    public string FilePath { get; }

    public IReadOnlyList<HighScoreEntry> Entries => entries;

    public static string Directory
    {
        get
        {
            var root = Environment.GetEnvironmentVariable("PIGAMES_DATA");
            if (string.IsNullOrWhiteSpace(root))
                root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "pigames");
            return Path.Combine(root, "highscores");
        }
    }

    /// <summary>Loads a table, or starts an empty one if it doesn't exist or can't be read.</summary>
    public static HighScoreTable Load(string key)
    {
        var path = Path.Combine(Directory, SafeFileName(key) + ".json");
        var loaded = new List<HighScoreEntry>();
        try
        {
            if (File.Exists(path))
                loaded = JsonSerializer.Deserialize<List<HighScoreEntry>>(File.ReadAllText(path), JsonOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.WriteLine($"High scores '{key}' unreadable, starting fresh: {ex.Message}");
        }
        loaded = loaded
            .Where(e => e is { Initials: not null })
            .OrderByDescending(e => e.Score)
            .ThenBy(e => e.When)
            .Take(MaxEntries)
            .ToList();
        return new HighScoreTable(key, path, loaded);
    }

    /// <summary>True if <paramref name="score"/> would make the table.</summary>
    public bool Qualifies(int score) =>
        score > 0 && (entries.Count < MaxEntries || score > entries[^1].Score);

    /// <summary>Adds a score, saves the table, and returns its 0-based rank (or -1 if it didn't make it).</summary>
    public int Add(string initials, int score, DateTime? when = null)
    {
        if (!Qualifies(score)) return -1;
        var entry = new HighScoreEntry(initials, score, when ?? DateTime.Now);
        // Ties go below existing scores: first to reach a score keeps the higher place.
        var rank = entries.FindIndex(e => e.Score < score);
        if (rank < 0) rank = entries.Count;
        entries.Insert(rank, entry);
        if (entries.Count > MaxEntries) entries.RemoveAt(entries.Count - 1);
        Save();
        return rank;
    }

    private void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Write to a temporary file and move it into place, so a power cut mid-write
            // can't leave a half-written table.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entries, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Couldn't save high scores '{Key}': {ex.Message}");
        }
    }

    private static string SafeFileName(string key) =>
        new(key.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-').ToArray());
}
