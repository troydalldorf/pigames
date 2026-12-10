namespace Kartwheel.Bits;

/// <summary>
/// Time-trial ghosts, one file per track under ~/.arcade/kartwheel (or $KARTWHEEL_HOME, for the sim).
/// A ghost is the best lap sampled every tick, so its length is the lap time in ticks.
/// Anything that goes wrong reading or writing is ignored: a missing ghost just means no ghost.
/// </summary>
public static class Records
{
    private static string Folder => Environment.GetEnvironmentVariable("KARTWHEEL_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".arcade", "kartwheel");

    private static string File(string key) => Path.Combine(Folder, key + ".ghost");

    public static List<int>? LoadGhost(string key)
    {
        try
        {
            var path = File(key);
            if (!System.IO.File.Exists(path)) return null;
            var bytes = System.IO.File.ReadAllBytes(path);
            var list = new List<int>(bytes.Length / 4);
            for (var i = 0; i + 3 < bytes.Length; i += 4) list.Add(BitConverter.ToInt32(bytes, i));
            return list.Count > 0 ? list : null;
        }
        catch
        {
            return null;
        }
    }

    public static void SaveGhost(string key, List<int> ghost)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var bytes = new byte[ghost.Count * 4];
            for (var i = 0; i < ghost.Count; i++) BitConverter.GetBytes(ghost[i]).CopyTo(bytes, i * 4);
            var tmp = File(key) + ".tmp";
            System.IO.File.WriteAllBytes(tmp, bytes);
            System.IO.File.Move(tmp, File(key), true);
        }
        catch
        {
            // A ghost not saved is not worth stopping the game for.
        }
    }

    /// <summary>The best lap on a track in ticks, or 0.</summary>
    public static int BestLap(string key) => LoadGhost(key)?.Count ?? 0;

    public static string Time(int ticks)
    {
        if (ticks <= 0) return "-:--.-";
        var tenths = (int)MathF.Round(ticks / 6f);
        return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
    }
}
