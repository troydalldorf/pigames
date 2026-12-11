using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using All.Shelves;
using Core;
using Core.Fonts;
using Core.Scores;
using Core.Settings;
using Core.Sounds;

namespace All;

/// <summary>
/// The cabinet's settings, opened from the SYSTEM shelf. Up and down pick a row, left and right
/// change it (each change saves at once). Two rows act instead: holding Green for two seconds
/// clears the high scores (they're moved aside, not deleted) or powers the Pi off cleanly, which
/// is kinder to the SD card than pulling the plug. Red goes back to the shelves.
/// </summary>
public sealed class SettingsScreen
{
    public const double HoldToAct = 2.0;
    private const double MessageTime = 3;

    public enum Row { Volume, Brightness, Dim, Chip, SoundTest, Scores, PowerOff }
    private static readonly Row[] Rows = Enum.GetValues<Row>();
    private static readonly Color Grey = Color.FromArgb(150, 146, 170), Dark = Color.FromArgb(40, 38, 52), Danger = Color.FromArgb(235, 80, 80);

    private readonly ArcadeSettings settings;
    private readonly Action<string> run;
    private readonly string build;
    private readonly int plays;
    private int row;
    private double holdStart = -1;
    private bool acted;
    private string? message;
    private double messageUntil;
    private int soundTest;

    /// <param name="run">Runs a shell command (powering off); the sim passes one that only records it.</param>
    /// <param name="plays">Games played on this cabinet, shown at the bottom.</param>
    public SettingsScreen(ArcadeSettings settings, Action<string>? run = null, int plays = 0)
    {
        this.settings = settings;
        this.run = run ?? RunShell;
        this.plays = plays;
        build = ReadBuild();
    }

    public Row Selected => Rows[row];
    public string? Message => message;
    public bool PoweringOff { get; private set; }
    private double poweringSince;
    /// <summary>Still running this long after asking to power off means it didn't work.</summary>
    public const double PowerOffTimeout = 20;

    /// <summary>True while Green is being held on a row that acts on a hold.</summary>
    public double HoldProgress(double now) => holdStart < 0 ? 0 : Math.Min(1, (now - holdStart) / HoldToAct);

    public void Move(JoystickDirection d, double now)
    {
        if (PoweringOff) return;
        if (d == JoystickDirection.Up || d == JoystickDirection.Down)
        {
            row = (row + (d == JoystickDirection.Up ? Rows.Length - 1 : 1)) % Rows.Length;
            holdStart = -1;
            Sfx.Play(Sfx.Arcade.MenuMove);
            return;
        }
        var step = d == JoystickDirection.Right ? 1 : -1;
        switch (Selected)
        {
            case Row.Volume:
                settings.Volume = Math.Clamp(settings.Volume + step, 0, ArcadeSettings.MaxVolume);
                settings.Save();
                Sfx.Play(Sfx.Coin); // So you hear the new level.
                break;
            case Row.Brightness:
                settings.Brightness = Math.Clamp(settings.Brightness + step * ArcadeSettings.BrightnessStep,
                    ArcadeSettings.MinBrightness, ArcadeSettings.MaxBrightness);
                settings.Save();
                Sfx.Play(Sfx.Arcade.ModeChange);
                break;
            case Row.Dim:
                var choices = ArcadeSettings.DimChoices;
                var i = Array.IndexOf(choices, settings.DimAfterMinutes);
                settings.DimAfterMinutes = choices[Math.Clamp(i + step, 0, choices.Length - 1)];
                settings.Save();
                Sfx.Play(Sfx.Arcade.ModeChange);
                break;
            case Row.Chip:
                settings.ChipSound = !settings.ChipSound;
                settings.Save();
                Sfx.Play(Sfx.Coin); // So you hear the difference.
                break;
            case Row.SoundTest:
                var all = Sfx.All();
                soundTest = ((soundTest + step) % all.Count + all.Count) % all.Count;
                Sfx.Play(all[soundTest]);
                break;
        }
    }

    /// <summary>Green went down this frame.</summary>
    public void GreenPressed(double now)
    {
        if (PoweringOff) return;
        acted = false;
        if (Selected is Row.Scores or Row.PowerOff) holdStart = now;
        else if (Selected == Row.SoundTest) Sfx.Play(Sfx.All()[soundTest]);
        else Move(JoystickDirection.Right, now);
    }

    /// <summary>Called each frame with whether Green is held.</summary>
    public void Hold(bool green, double now)
    {
        if (PoweringOff)
        {
            if (now - poweringSince < PowerOffTimeout) return;
            PoweringOff = false;
            Say("POWER FAILED", now);
            Sfx.Play(Sfx.Error);
        }
        if (!green || holdStart < 0)
        {
            holdStart = -1;
            return;
        }
        if (acted || now - holdStart < HoldToAct) return;
        acted = true;
        holdStart = -1;
        if (Selected == Row.Scores) ClearScores(now);
        else PowerOff(now);
    }

    private void ClearScores(double now)
    {
        var dir = HighScoreTable.Directory;
        try
        {
            if (Directory.Exists(dir))
            {
                // Moved aside, not deleted, so a mistake can be undone by hand.
                var aside = dir + "-cleared-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                Directory.Move(dir, aside);
                Console.WriteLine($"Settings: high scores moved to {aside}");
            }
            Say("SCORES CLEARED", now);
            Sfx.Play(Sfx.Break);
        }
        catch (Exception e)
        {
            Console.WriteLine($"Settings: couldn't clear the high scores: {e.Message}");
            Say("CLEAR FAILED", now);
            Sfx.Play(Sfx.Error);
        }
    }

    private void PowerOff(double now)
    {
        PoweringOff = true;
        poweringSince = now;
        Sfx.Play(Sfx.Arcade.Quit);
        Console.WriteLine("Settings: powering off");
        run(PowerOffCommand);
    }

    public const string PowerOffCommand = "sudo -n systemctl poweroff || systemctl poweroff";

    private void Say(string text, double now)
    {
        message = text;
        messageUntil = now + MessageTime;
    }

    private static void RunShell(string command)
    {
        try
        {
            var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(command);
            Process.Start(start);
        }
        catch (Exception e)
        {
            Console.WriteLine($"Settings: '{command}' failed: {e.Message}");
        }
    }

    /// <summary>The live build's commit, from the arcade-build.json the deploy writes beside the program.</summary>
    private static string ReadBuild()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, StagedUpdates.LiveManifestName);
            if (!File.Exists(path)) return "DEV";
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            foreach (var key in new[] { "Commit", "commit" })
                if (root.TryGetProperty(key, out var c) && c.GetString() is { Length: > 0 } s)
                    return s.Length > 7 ? s[..7] : s;
        }
        catch
        {
            // Unreadable: just don't show it.
        }
        return "?";
    }

    // ---- Draw

    public void Draw(PixelCanvas frame, double t, Color col)
    {
        frame.R(0, 0, 64, 7, PixelCanvas.Scale(col, 0.18f));
        TinyFont.Draw(frame, 2, 1, col, "SETTINGS");
        TinyFont.Draw(frame, 63 - TinyFont.Width("<RED"), 1, PixelCanvas.Scale(Danger, 0.7f), "<RED");

        if (PoweringOff)
        {
            BigFont.Draw(frame, (64 - BigFont.Width("BYE")) / 2, 18, Color.White, "BYE");
            Centre(frame, 32, col, "POWERING OFF");
            Centre(frame, 42, Grey, "WAIT 30 SECS");
            Centre(frame, 49, Grey, "THEN UNPLUG");
            return;
        }

        for (var i = 0; i < Rows.Length; i++)
        {
            var y = 10 + i * 7;
            var on = i == row;
            var r = Rows[i];
            if (on) frame.R(0, y - 1, 64, 7, PixelCanvas.Scale(col, 0.22f));
            var label = r switch
            {
                Row.Volume => "VOL",
                Row.Brightness => "LIGHT",
                Row.Dim => "DIM",
                Row.Chip => "CHIP",
                Row.SoundTest => "SOUND",
                Row.Scores => "SCORES",
                _ => "POWER",
            };
            TinyFont.Draw(frame, 2, y, on ? Color.White : Grey, label);
            DrawValue(frame, r, y, on, t, col);
        }

        // The bottom line: a message, how to use the selected row, or the build.
        var hint = message != null && t < messageUntil ? message
            : Selected is Row.Scores or Row.PowerOff ? "HOLD GREEN"
            : Selected == Row.SoundTest ? "GREEN PLAYS"
            : $"B {build}  {plays} PLAYS";
        Centre(frame, 58, message != null && t < messageUntil ? Color.White : PixelCanvas.Scale(col, 0.7f), hint);
    }

    private void DrawValue(PixelCanvas frame, Row r, int y, bool on, double t, Color col)
    {
        const int x = 27;
        var c = on ? col : Grey;
        switch (r)
        {
            case Row.Volume:
                for (var i = 0; i < ArcadeSettings.MaxVolume; i++)
                    frame.R(x + i * 3, y + 4 - i * 4 / ArcadeSettings.MaxVolume, 2, 1 + i * 4 / ArcadeSettings.MaxVolume,
                        i < settings.Volume ? c : Dark);
                if (settings.Volume == 0) TinyFont.Draw(frame, x + 31, y, Danger, "X");
                break;
            case Row.Brightness:
                TinyFont.Draw(frame, x, y, c, $"{settings.Brightness}%");
                break;
            case Row.Dim:
                TinyFont.Draw(frame, x, y, c, settings.DimAfterMinutes == 0 ? "NEVER" : $"{settings.DimAfterMinutes} MIN");
                break;
            case Row.Chip:
                TinyFont.Draw(frame, x, y, c, settings.ChipSound ? "AY 1982" : "CLEAN");
                break;
            case Row.SoundTest:
                var name = Sfx.All()[soundTest].Name.ToUpperInvariant();
                frame.Clip = new Rectangle(x, y, 64 - x, 6);
                var w = TinyFont.Width(name);
                var o = on && w > 36 ? (int)(t * 12 % (w + 12)) : 0;
                TinyFont.Draw(frame, x - o, y, c, name);
                if (o > 0) TinyFont.Draw(frame, x - o + w + 12, y, c, name);
                frame.ResetState();
                break;
            case Row.Scores:
            case Row.PowerOff:
                var p = on ? HoldProgress(t) : 0;
                var label = r == Row.Scores ? "CLEAR" : "OFF";
                frame.B(x, y - 1, 35, 7, on ? Danger : Dark);
                if (p > 0) frame.R(x + 1, y, (int)(33 * p), 5, PixelCanvas.Scale(Danger, 0.6f));
                TinyFont.Draw(frame, x + (35 - TinyFont.Width(label)) / 2, y, on ? Color.White : Grey, label);
                break;
        }
    }

    private static void Centre(PixelCanvas frame, int y, Color c, string text) =>
        TinyFont.Draw(frame, (64 - TinyFont.Width(text)) / 2, y, c, text);
}
