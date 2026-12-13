using Core.Scores;

namespace Breakout.Bits;

/// <summary>
/// The furthest world reached, per mode, so the world picker can offer it. Kept beside the high
/// scores in <c>breakout-worlds/&lt;key&gt;.txt</c>; a missing or unreadable file means World 1 only.
/// </summary>
public static class WorldStore
{
    private static string PathFor(string key) =>
        Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "breakout-worlds", key + ".txt");

    public static int Load(string key)
    {
        try
        {
            var path = PathFor(key);
            return File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out var w) ? Math.Clamp(w, 0, 3) : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static void Save(string key, int world)
    {
        try
        {
            var path = PathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, world.ToString());
        }
        catch
        {
            // Not being able to save only means the picker offers less next time.
        }
    }
}
