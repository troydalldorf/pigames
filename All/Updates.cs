using System.Diagnostics;
using System.Text.Json;

namespace All;

/// <summary>A build waiting to be installed, compared with the games the arcade has now.</summary>
public sealed record PendingUpdate(string Id, string Commit, int Changes, IReadOnlyList<string> NewGames, IReadOnlyList<string> GoneGames);

/// <summary>Where the menu learns of a waiting update and asks for it to be installed.</summary>
public interface IUpdateSource
{
    /// <summary>The update waiting now, or null. Cheap enough to call every frame.</summary>
    PendingUpdate? Pending(double now);

    /// <summary>
    /// Installs the update and restarts the arcade. On the cabinet it doesn't return when it works;
    /// it returns false (after logging why) if the update couldn't be installed.
    /// </summary>
    bool Install(PendingUpdate update);
}

/// <summary>
/// Updates staged by deploy-to-pi.sh: the new build's program files in ~/arcade-update/files and a
/// manifest.json beside them, written last, naming the commit and every game in the new catalog.
/// Installing backs up the running dlls to ~/arcade-backup, renames each new file over the old
/// one (the running program keeps the files it has open), copies the manifest in as
/// arcade-build.json so the same build is never offered twice, and asks systemd to restart the
/// arcade.
/// </summary>
public sealed class StagedUpdates : IUpdateSource
{
    public const string ManifestName = "manifest.json", LiveManifestName = "arcade-build.json";
    private const double PollEvery = 2;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly string stageDir, installDir, backupDir;
    private readonly IReadOnlyCollection<string> currentGames;
    private readonly Action restart;
    private double nextPoll = double.MinValue;
    private DateTime seenWrite;
    private PendingUpdate? pending;

    public StagedUpdates(IReadOnlyCollection<string> currentGames, string? stageDir = null, string? installDir = null,
        string? backupDir = null, Action? restart = null)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        this.currentGames = currentGames;
        this.stageDir = stageDir ?? Environment.GetEnvironmentVariable("ARCADE_UPDATE_DIR") ?? Path.Combine(home, "arcade-update");
        this.installDir = installDir ?? AppContext.BaseDirectory;
        this.backupDir = backupDir ?? Path.Combine(home, "arcade-backup");
        this.restart = restart ?? RestartService;
    }

    public PendingUpdate? Pending(double now)
    {
        if (now < nextPoll) return pending;
        nextPoll = now + PollEvery;
        try
        {
            var manifest = Path.Combine(stageDir, ManifestName);
            if (!File.Exists(manifest)) return pending = null;
            var written = File.GetLastWriteTimeUtc(manifest);
            if (written == seenWrite) return pending;
            seenWrite = written;
            pending = Read(manifest);
            if (pending != null && pending.Id == LiveId()) pending = null; // Already installed.
            if (pending != null) Console.WriteLine($"Update {pending.Id} waiting: {pending.NewGames.Count} new games, {pending.Changes} changes");
        }
        catch (Exception e)
        {
            Console.WriteLine($"Update check failed: {e.Message}");
            pending = null;
        }
        return pending;
    }

    private PendingUpdate? Read(string path)
    {
        var m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), Json);
        if (m?.Id == null || m.Games == null) return null;
        var now = currentGames.ToHashSet();
        var next = m.Games.ToHashSet();
        return new PendingUpdate(m.Id, m.Commit ?? "?", m.Changes ?? -1,
            m.Games.Where(g => !now.Contains(g)).Distinct().ToList(),
            currentGames.Where(g => !next.Contains(g)).ToList());
    }

    private string? LiveId()
    {
        var live = Path.Combine(installDir, LiveManifestName);
        if (!File.Exists(live)) return null;
        try { return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(live), Json)?.Id; }
        catch { return null; }
    }

    public bool Install(PendingUpdate update)
    {
        try
        {
            var files = Path.Combine(stageDir, "files");
            var staged = Directory.GetFiles(files);
            if (!staged.Any(f => Path.GetFileName(f) == "All.dll")) throw new InvalidOperationException("the staged build has no All.dll");

            Directory.CreateDirectory(backupDir);
            foreach (var dll in Directory.GetFiles(installDir, "*.dll"))
                File.Copy(dll, Path.Combine(backupDir, Path.GetFileName(dll)), overwrite: true);

            // Copy beside, then rename over: rewriting a dll in place could corrupt the one this
            // program has mapped, while a rename leaves it the old file until it exits.
            foreach (var src in staged)
            {
                var dst = Path.Combine(installDir, Path.GetFileName(src));
                File.Copy(src, dst + ".new", overwrite: true);
                File.Move(dst + ".new", dst, overwrite: true);
            }
            File.Copy(Path.Combine(stageDir, ManifestName), Path.Combine(installDir, LiveManifestName), overwrite: true);
            Console.WriteLine($"Installed update {update.Id} ({staged.Length} files); restarting");
            try { Directory.Delete(stageDir, recursive: true); }
            catch (Exception e) { Console.WriteLine($"Staged update not removed: {e.Message}"); }
        }
        catch (Exception e)
        {
            Console.WriteLine($"Update {update.Id} not installed: {e.Message}");
            return false;
        }
        restart();
        return true;
    }

    /// <summary>
    /// Asks systemd to restart the arcade (without waiting, since this process is what stops),
    /// then exits. Run by hand rather than as the service, the exit is the end of it.
    /// </summary>
    private static void RestartService()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("systemctl", "--user --no-block restart arcade") { UseShellExecute = false });
            p?.WaitForExit(5000);
            if (p?.ExitCode == 0) Environment.Exit(0);
        }
        catch (Exception e)
        {
            Console.WriteLine($"systemctl restart failed: {e.Message}");
        }
        Environment.Exit(75); // Non-zero, so Restart=on-failure brings the arcade back.
    }

    private sealed class Manifest
    {
        public string? Id { get; set; }
        public string? Commit { get; set; }
        public int? Changes { get; set; }
        public List<string>? Games { get; set; }
    }
}
