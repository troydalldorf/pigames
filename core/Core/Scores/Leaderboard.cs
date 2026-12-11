using Core.Sounds;
using System.Diagnostics;
using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Core.Scores;

/// <summary>
/// The high-score screen the runner shows after a game whose score makes its table. The player
/// enters three initials (stick up/down changes the letter, left/right or Green moves on, Red goes
/// back), then sees the table with their entry flashing. Green, or ten seconds, continues.
/// Fireworks go up behind it all: a volley on arrival, a rocket now and then, and a bigger volley
/// when the initials are saved.
/// </summary>
public class Leaderboard : IPlayableGameElement
{
    private const int RepeatDelayMs = 300;
    private const int RepeatIntervalMs = 110;
    private const int TableTimeoutMs = 10_000;
    private const int RowsShown = 8;

    private static string lastInitials = "AAA";

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Fireworks fireworks = new(64, 64);
    private readonly Random random = new();
    private HighScoreTable? table;
    private string title = "";
    private int score;
    private char[] initials = lastInitials.ToCharArray();
    private int cursor;
    private int newRank = -1;
    private bool entering;
    private long tableShownAt;
    private bool greenArmed;
    private bool redArmed;
    private JoystickDirection heldDirection;
    private long nextRepeatAt;
    private int frame;

    /// <summary>True once the player has finished with the table.</summary>
    public bool Done { get; private set; }

    public GameOverState State => GameOverState.None;

    /// <summary>True if this game's final score would make its table.</summary>
    public static bool Qualifies(IHighScoreGame game) =>
        HighScoreTable.Load(game.HighScoreKey).Qualifies(game.FinalScore);

    /// <summary>Starts the screen for a finished game.</summary>
    public void Begin(IHighScoreGame game)
    {
        table = HighScoreTable.Load(game.HighScoreKey);
        title = game.HighScoreTitle.ToUpperInvariant();
        score = game.FinalScore;
        initials = lastInitials.ToCharArray();
        cursor = 0;
        newRank = -1;
        entering = table.Qualifies(score);
        Done = false;
        greenArmed = redArmed = false; // Ignore buttons still held from the game.
        heldDirection = JoystickDirection.None;
        tableShownAt = clock.ElapsedMilliseconds;
        frame = 0;
        fireworks.Reset();
        // Made the table: the sky goes up while the initials go in.
        if (entering)
        {
            fireworks.Celebrate(6, overTicks: 80, size: 0.7f);
            Sfx.Play(Sfx.Arcade.HighScore);
        }
    }

    /// <summary>The fireworks behind the screen, for tests.</summary>
    public Fireworks Fireworks => fireworks;

    public void HandleInput(IPlayerConsole console)
    {
        var buttons = console.ReadButtons();
        var green = buttons.IsGreenPushed();
        var red = buttons.IsRedPushed();
        var greenPressed = green && greenArmed;
        var redPressed = red && redArmed;
        greenArmed = !green;
        redArmed = !red;

        if (!entering)
        {
            if (greenPressed || clock.ElapsedMilliseconds - tableShownAt > TableTimeoutMs) Done = true;
            console.LightButtons(false, frame / 8 % 2 == 0, false, false);
            return;
        }

        var move = StickPress(console.ReadJoystick());
        if (move.IsUp()) initials[cursor] = Step(initials[cursor], 1);
        if (move.IsDown()) initials[cursor] = Step(initials[cursor], -1);
        if (move.IsLeft() && cursor > 0) cursor--;
        if (move.IsRight() && cursor < 2) cursor++;
        if (move != JoystickDirection.None) Sfx.Play(Sfx.Arcade.Letter, pitch: move.IsUp() || move.IsRight() ? 1.1f : 0.9f);
        if (redPressed && cursor > 0)
        {
            cursor--;
            Sfx.Play(Sfx.Back);
        }
        if (greenPressed)
        {
            if (cursor < 2)
            {
                cursor++;
                Sfx.Play(Sfx.Select);
            }
            else Save();
        }
        console.LightButtons(cursor > 0, frame / 8 % 2 == 0, false, false);
    }

    public void Update()
    {
        frame++;
        // A rocket now and then while the initials go in, and for a while over the table.
        var showing = entering || clock.ElapsedMilliseconds - tableShownAt < 6000;
        if (showing && frame % 40 == 20) fireworks.Launch(8 + random.Next(48), 6 + random.Next(22), 0.6f);
        fireworks.Advance(clock.Elapsed.TotalMilliseconds);
    }

    public void Draw(IDisplay display)
    {
        if (table == null) return;
        // Behind the text, and dimmer over the table so the rows stay readable.
        fireworks.Brightness = entering ? 0.8f : 0.5f;
        fireworks.Draw(display);
        if (entering) DrawEntry(display);
        else DrawTable(display);
    }

    private void Save()
    {
        lastInitials = new string(initials);
        newRank = table!.Add(lastInitials, score);
        Sfx.Play(Sfx.Arcade.Saved);
        entering = false;
        // Saved: a bigger volley, and a gold flash for a new top score.
        fireworks.Celebrate(newRank == 0 ? 10 : 5, overTicks: 70, size: newRank == 0 ? 0.85f : 0.7f);
        if (newRank == 0) fireworks.Flash(Fireworks.Gold, 0.25f);
        tableShownAt = clock.ElapsedMilliseconds;
    }

    private void DrawEntry(IDisplay display)
    {
        TinyFont.DrawCentered(display, 32, 1, Color.Gold, "NEW HIGH");
        TinyFont.DrawCentered(display, 32, 7, Color.Gold, "SCORE");
        TinyFont.DrawCentered(display, 32, 15, Color.White, score.ToString());

        // Three big letters, the current one flashing, with an underline under it.
        const int scale = 2;
        var left = 32 - TinyFont.Width("AAA", scale) / 2;
        for (var i = 0; i < 3; i++)
        {
            var x = left + i * TinyFont.Advance * scale;
            var isCurrent = i == cursor;
            var color = isCurrent && frame / 6 % 3 == 0 ? Color.Gray : isCurrent ? Color.Cyan : Color.White;
            TinyFont.Draw(display, x, 27, color, initials[i].ToString(), scale);
            if (isCurrent) display.DrawRectangle(x, 39, 6, 1, Color.Cyan, Color.Cyan);
        }

        TinyFont.DrawCentered(display, 32, 46, Color.DimGray, "STICK: LETTER");
        TinyFont.DrawCentered(display, 32, 53, Color.Green, "GREEN: NEXT");
    }

    private void DrawTable(IDisplay display)
    {
        TinyFont.DrawCentered(display, 32, 1, Color.Gold, title.Length > 15 ? title[..15] : title);
        display.DrawRectangle(0, 7, 64, 1, Color.FromArgb(40, 40, 50), Color.FromArgb(40, 40, 50));
        var entries = table!.Entries;
        if (entries.Count == 0) TinyFont.DrawCentered(display, 32, 28, Color.DimGray, "NO SCORES YET");
        for (var i = 0; i < Math.Min(RowsShown, entries.Count); i++)
        {
            var y = 10 + i * 6;
            var e = entries[i];
            var isNew = i == newRank;
            var color = isNew ? (frame / 5 % 2 == 0 ? Color.Yellow : Color.Orange) : i == 0 ? Color.White : Color.LightSkyBlue;
            TinyFont.Draw(display, 1, y, color, (i + 1).ToString());
            TinyFont.Draw(display, 10, y, color, e.Initials);
            var s = e.Score.ToString();
            TinyFont.Draw(display, 63 - TinyFont.Width(s), y, color, s);
        }
        if (newRank >= RowsShown)
        {
            var s = $"{newRank + 1} {new string(initials)} {score}";
            TinyFont.DrawCentered(display, 32, 58, Color.Yellow, s);
        }
    }

    /// <summary>Turns the stick into presses: once on push, then repeating after a short hold.</summary>
    private JoystickDirection StickPress(JoystickDirection stick)
    {
        var now = clock.ElapsedMilliseconds;
        if (stick == JoystickDirection.None)
        {
            heldDirection = JoystickDirection.None;
            return JoystickDirection.None;
        }
        if (stick != heldDirection)
        {
            heldDirection = stick;
            nextRepeatAt = now + RepeatDelayMs;
            return stick;
        }
        if (now < nextRepeatAt) return JoystickDirection.None;
        nextRepeatAt = now + RepeatIntervalMs;
        return stick;
    }

    private static char Step(char c, int by)
    {
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 ";
        var i = letters.IndexOf(c);
        if (i < 0) i = 0;
        return letters[(i + by + letters.Length) % letters.Length];
    }
}
