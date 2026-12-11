using System.Text.Json;
using Core.Sounds;

namespace Core.Settings;

/// <summary>
/// The cabinet's own settings, changed on the menu's settings screen and kept in
/// ~/.arcade/settings.json (or $PIGAMES_SETTINGS). A missing or broken file means the defaults.
/// </summary>
public sealed class ArcadeSettings
{
    public const int MaxVolume = 10;
    /// <summary>
    /// Brightness tops out at 70%: brighter frames pull enough current to brown out the Pi on its
    /// shared 5 V supply (see LedDisplay.MaxBrightnessPercent).
    /// </summary>
    public const int MinBrightness = 30, MaxBrightness = 70, BrightnessStep = 10;
    public static readonly int[] DimChoices = { 0, 2, 5, 10, 20 };
    /// <summary>The panel's brightness while dimmed for idleness, in percent.</summary>
    public const int DimmedBrightness = 15;

    private static ArcadeSettings? current;

    /// <summary>Volume, 0 (off) to <see cref="MaxVolume"/>.</summary>
    public int Volume { get; set; } = 7;

    /// <summary>Sounds through the model of the 1982 GI AY-3-8910 sound chip (the default) instead of the clean synth.</summary>
    public bool ChipSound { get; set; } = true;

    /// <summary>Panel brightness in percent, <see cref="MinBrightness"/> to <see cref="MaxBrightness"/>.</summary>
    public int Brightness { get; set; } = MaxBrightness;

    /// <summary>Minutes of nobody touching the menu before the panel dims; 0 never dims.</summary>
    public int DimAfterMinutes { get; set; } = 5;

    /// <summary>The settings in use, loaded on first use.</summary>
    public static ArcadeSettings Current => current ??= Load(DefaultPath);

    /// <summary>Replaces the settings in use (for tests, or after a reset).</summary>
    public static void Use(ArcadeSettings settings)
    {
        current = settings;
        settings.Apply();
    }

    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("PIGAMES_SETTINGS") is { Length: > 0 } p
            ? p
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".arcade", "settings.json");

    /// <summary>Where these settings save to, or null to keep them only for this run.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? FilePath { get; private set; }

    public static ArcadeSettings Load(string? path)
    {
        var settings = new ArcadeSettings();
        if (path != null && File.Exists(path))
        {
            try
            {
                settings = JsonSerializer.Deserialize<ArcadeSettings>(File.ReadAllText(path)) ?? new ArcadeSettings();
            }
            catch (Exception e)
            {
                Console.WriteLine($"Settings unreadable, using defaults: {e.Message}");
            }
        }
        settings.FilePath = path;
        settings.Clamp();
        settings.Apply();
        return settings;
    }

    /// <summary>Applies what can take effect at once (volume, sound style); the menu applies brightness to the panel.</summary>
    public void Apply()
    {
        Audio.Volume = VolumeLevel(Volume);
        Sound.Style = ChipSound ? SoundStyle.Chip : SoundStyle.Clean;
    }

    /// <summary>The mixer's level for a volume step: a curve, so the low steps are usefully quiet.</summary>
    public static float VolumeLevel(int step) => step <= 0 ? 0 : (float)Math.Pow(step / (double)MaxVolume, 1.6);

    public void Save()
    {
        Clamp();
        Apply();
        if (FilePath == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Console.WriteLine($"Settings not saved: {e.Message}");
        }
    }

    private void Clamp()
    {
        Volume = Math.Clamp(Volume, 0, MaxVolume);
        Brightness = Math.Clamp(Brightness / BrightnessStep * BrightnessStep, MinBrightness, MaxBrightness);
        if (!DimChoices.Contains(DimAfterMinutes)) DimAfterMinutes = 5;
    }
}
