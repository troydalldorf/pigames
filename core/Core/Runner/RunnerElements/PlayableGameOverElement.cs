using Core.Sounds;
using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;

namespace Core.Runner.RunnerElements;

/// <summary>
/// The screen after a game. The game's last frame stays frozen and dimmed behind a big headline that
/// drops in and says what the ending means for who was playing (see <see cref="GameResult"/>):
/// real fireworks (<see cref="Effects.Fireworks"/>) and crowns for a win or a new best, red embers for a loss, a quiet glint for a game that's just over.
/// A solo or co-op score counts up with the best score under it. Then two choices slide up, coloured
/// like the buttons: Green plays again, Red goes back to the menu. Either player can choose.
/// </summary>
public class PlayableGameOverElement : IDuoPlayableGameElement, IOwnButtonLights
{
    private const int Scale = 3;            // Headline letters are 9×15 pixels.
    private const int FadeFrames = 12;      // The frozen game fades down over this many frames.
    private const int FirstLanding = 14;    // The first headline line lands on this frame...
    private const int SecondLanding = 19;   // ...and the second on this one.
    private const int DropFrames = 8;
    private const int CaptionFrame = 26;
    private const int CountFrames = 30;     // A score counts up over this many frames.
    private const int ArmFrame = 32;        // About a second in: the choices are up and buttons count.
    private const int ChoiceY = 55;
    private const int ChooseFrames = 6;     // A chosen chip flashes this long before the screen goes.

    private static readonly Color Gold = Color.FromArgb(255, 196, 40);
    private static readonly Color P1 = Color.FromArgb(63, 169, 255);
    private static readonly Color P2 = Color.FromArgb(255, 77, 125);
    private static readonly Color Mint = Color.FromArgb(34, 211, 166);
    private static readonly Color AgainGreen = Color.FromArgb(40, 210, 80);
    private static readonly Color MenuRed = Color.FromArgb(235, 45, 45);

    private static readonly string[] Crown =
    {
        "1001001",
        "1101011",
        "1111111",
        "1111111",
    };

    private readonly Particles particles = new(gravity: 0.05f, maxParticles: 260);
    private readonly Fireworks fireworks = new(64, 64);
    private readonly Func<double> clockMs;
    private readonly ScreenShake shake = new();
    private readonly Random random = new();
    private readonly bool[] released = new bool[3];
    private readonly (bool, bool, bool, bool)?[] lit = new (bool, bool, bool, bool)?[3];
    private MaskDisplay? mask;

    private IPlayableGameElement? finished;
    private bool backgroundFailed;
    private GameResult result = GameResult.For(GameOverState.EndOfGame, PlayStyle.Solo);
    private PlayStyle play;
    private string title = "";
    private int? score;
    private int best;
    private bool newBest;
    private int frame;
    private GameOverAction chosen;
    private int chosenFrames;

    // The font factory isn't needed any more: everything here is drawn with TinyFont so it can shake.
    /// <param name="clockMs">The time in milliseconds, which paces the fireworks; a stopwatch if not given.</param>
    public PlayableGameOverElement(IFontFactory? fontFactory = null, Func<double>? clockMs = null)
    {
        if (clockMs == null)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
    }

    /// <summary>The fireworks behind the result, for tests.</summary>
    public Fireworks Fireworks => fireworks;

    public GameOverAction GameOverAction { get; private set; }

    public GameResult Result => result;

    public GameOverState State => GameOverAction == GameOverAction.None ? GameOverState.None : GameOverState.EndOfGame;

    /// <summary>The old entry point: a result with no game behind it, read as a solo game.</summary>
    public void Apply(GameOverState state) => Begin(null, state, PlayStyle.Solo, null);

    /// <summary>
    /// Starts the screen for <paramref name="game"/>, which ended in <paramref name="state"/> while
    /// played as <paramref name="playStyle"/>. The game is drawn (dimmed) behind the result, so don't
    /// dispose of it until the screen is done.
    /// </summary>
    public void Begin(IPlayableGameElement? game, GameOverState state, PlayStyle playStyle, string? gameTitle)
    {
        finished = game;
        backgroundFailed = false;
        play = playStyle;
        result = GameResult.For(state, playStyle);
        title = (gameTitle ?? "").ToUpperInvariant();
        if (TinyFont.Width(title) > 64) title = title[..16];
        frame = 0;
        GameOverAction = GameOverAction.None;
        chosen = GameOverAction.None;
        chosenFrames = 0;
        Array.Clear(released);
        Array.Clear(lit);
        particles.Clear();
        fireworks.Reset();
        shake.Stop();
        ReadScore(game);
        Sfx.Play(result.Kind switch
        {
            ResultKind.Win or ResultKind.PlayerWins or ResultKind.TeamWin => Sfx.Arcade.Win,
            ResultKind.Lose => Sfx.Arcade.Lose,
            ResultKind.Draw => Sfx.Arcade.Draw,
            _ => Sfx.Arcade.Over,
        });
        Console.WriteLine($"Game over: {state} as {playStyle} => {result.Kind} {result.Line1} {result.Line2}");
    }

    private void ReadScore(IPlayableGameElement? game)
    {
        score = null;
        best = 0;
        newBest = false;
        // Scores belong to a run against the game; a head-to-head result is about who won.
        if (result.Kind is ResultKind.PlayerWins or ResultKind.Lose or ResultKind.Draw) return;
        if (game is not IHighScoreGame hs || hs.FinalScore <= 0) return;
        score = hs.FinalScore;
        try
        {
            var entries = HighScoreTable.Load(hs.HighScoreKey).Entries;
            best = entries.Count == 0 ? score.Value : Math.Max(entries.Max(e => e.Score), score.Value);
            newBest = score.Value >= best;
        }
        catch (Exception e)
        {
            Console.WriteLine($"Game over: couldn't read the {hs.HighScoreKey} table: {e.Message}");
            best = score.Value;
        }
    }

    public void HandleInput(IPlayerConsole player1Console) => Read(player1Console, 1);

    public void Handle2PInput(IPlayerConsole player2Console) => Read(player2Console, 2);

    private void Read(IPlayerConsole console, int player)
    {
        var buttons = console.ReadButtons();
        Light(console, player);
        if (frame < ArmFrame || chosen != GameOverAction.None) return;
        // Whoever was mashing buttons as the game ended has to let go first.
        if (!released[player])
        {
            released[player] = buttons == Buttons.None;
            return;
        }
        if (buttons.IsGreenPushed()) Choose(GameOverAction.PlayAgain);
        else if (buttons.IsRedPushed()) Choose(GameOverAction.Exit);
    }

    private void Choose(GameOverAction action)
    {
        chosen = action;
        Sfx.Play(action == GameOverAction.PlayAgain ? Sfx.Select : Sfx.Back);
        chosenFrames = ChooseFrames;
        var again = action == GameOverAction.PlayAgain;
        var (x, _, colour) = Chip(again);
        particles.Burst(x, ChoiceY, 29, 4, colour, 18);
        particles.Burst(x, ChoiceY, 29, 4, Color.White, 6);
    }

    public void Update()
    {
        frame++;
        particles.Update();
        shake.Update();

        if (chosen != GameOverAction.None && --chosenFrames <= 0)
        {
            GameOverAction = chosen;
            return;
        }

        if (frame == FirstLanding) Land(second: result.Line1 == null);
        if (frame == SecondLanding && result.Line1 != null) Land(second: true);

        // A win gets a real show: a volley in the winner's colours as the headline lands, then a
        // rocket every second or so for as long as the screen is up. A new best gets gold.
        if (result.Celebrates && frame == SecondLanding) fireworks.Celebrate(7, overTicks: 70, size: 0.75f, colors: Palette());
        if (result.Celebrates && frame > SecondLanding + 30 && (frame - SecondLanding) % 22 == 0 && frame < 900) Firework();
        if (newBest && frame == CaptionFrame + CountFrames) fireworks.Celebrate(6, overTicks: 60, size: 0.7f, colors: Palette());
        fireworks.Advance(clockMs());
        if (result.Kind == ResultKind.Lose && frame > SecondLanding && frame % 2 == 0)
            Ember();
        if (result.Kind == ResultKind.Draw && frame >= FirstLanding && frame % 9 == 0)
        {
            particles.Add(0, 18 + random.Next(16), 1.2f + (float)random.NextDouble(), -0.4f, P1, 34);
            particles.Add(63, 18 + random.Next(16), -1.2f - (float)random.NextDouble(), -0.4f, P2, 34);
        }
    }

    /// <summary>A headline line hits the floor: a thud and a spray of its colour.</summary>
    private void Land(bool second)
    {
        var lose = result.Kind == ResultKind.Lose;
        shake.Start(lose ? 10 : second ? 5 : 3, lose && second ? 2 : 1, sidewaysOnly: lose);
        var (top, text) = Line(second);
        if (text == null) return;
        var width = TinyFont.Width(text, Scale);
        var left = 32 - width / 2;
        var colour = Shade(left, top + 14, top);
        var count = result.Kind == ResultKind.Over ? 8 : 16;
        particles.Burst(left, top + 13, width, 2, colour, count);
        if (result.Celebrates) particles.Burst(left, top + 13, width, 2, Color.White, count / 3);
    }

    private void Firework()
    {
        // Out to the sides and over the top, so the headline stays clear.
        var left = random.Next(2) == 0;
        var x = random.Next(3) == 0 ? 20 + random.Next(24) : left ? 6 + random.Next(14) : 44 + random.Next(14);
        fireworks.Launch(x, 8 + random.Next(16), 0.55f + (float)random.NextDouble() * 0.25f, Palette());
    }

    private void Ember()
    {
        var (top, text) = Line(second: true);
        var width = TinyFont.Width(text ?? "XXXX", Scale);
        var x = 32 - width / 2 + random.Next(width);
        var colour = random.Next(3) == 0 ? Color.FromArgb(255, 120, 30) : Color.FromArgb(200, 20, 20);
        particles.Add(x, top + 15, ((float)random.NextDouble() - 0.5f) * 0.2f, 0.05f, colour, 30 + random.Next(20));
    }

    private Color[] Palette() => result.Kind switch
    {
        ResultKind.PlayerWins => result.Winner == 1
            ? new[] { P1, Gold, Color.FromArgb(150, 220, 255) }
            : new[] { P2, Gold, Color.FromArgb(255, 160, 200) },
        ResultKind.TeamWin => new[] { Mint, Gold, P1, P2 },
        _ => new[] { Gold, Color.FromArgb(255, 120, 40), Color.FromArgb(255, 240, 160), Mint },
    };

    // ---- Lights

    /// <summary>
    /// The buttons join in. While the result lands, the winner's buttons chase round (a loss gets
    /// a slow red heartbeat); once the choices are up, Green and Red take turns on both controllers.
    /// </summary>
    private void Light(IPlayerConsole console, int player)
    {
        (bool Red, bool Green, bool Blue, bool Yellow) want;
        if (chosen != GameOverAction.None)
            want = (chosen == GameOverAction.Exit, chosen == GameOverAction.PlayAgain, false, false);
        else if (frame >= ArmFrame)
        {
            var green = frame / 8 % 2 == 0;
            want = (!green, green, false, false);
        }
        else if (result.Celebrates && (result.Kind == ResultKind.TeamWin || player == Math.Max(1, result.Winner)))
        {
            var step = frame / 3 % 4;
            want = (step == 0, step == 1, step == 2, step == 3);
        }
        else if (result.Kind == ResultKind.Lose && player == 1)
            want = (frame % 16 < 3 || frame % 16 is >= 5 and < 7, false, false, false);
        else
            want = (false, false, false, false);

        if (lit[player] == want) return;
        lit[player] = want;
        console.LightButtons(want.Red, want.Green, want.Blue, want.Yellow);
    }

    // ---- Drawing

    public void Draw(IDisplay display)
    {
        DrawFrozenGame(display);
        // Fireworks fill the sky but fade out above the caption and the choices, which must stay readable.
        fireworks.Draw(new FadeBelow(display, top: 36, bottom: 44));

        var shaken = new OffsetDisplay(display);
        shake.Apply(shaken);

        if (title.Length > 0)
        {
            // A dark band so the title doesn't run into the game's own score at the top.
            display.DrawRectangle(0, 0, display.Width, 7, Color.Black, Color.Black);
            TinyFont.DrawCentered(display, 32, 1, ColorFx.Dim(Color.FromArgb(200, 200, 225), Math.Min(1f, frame / 10f) * 0.75f), title);
        }

        DrawHeadline(shaken, second: false);
        DrawHeadline(shaken, second: true);
        if (result.Celebrates) DrawCrowns(shaken);
        particles.Draw(shaken);
        DrawCaption(display);
        DrawChoices(display);
    }

    private void DrawFrozenGame(IDisplay display)
    {
        if (finished == null || backgroundFailed) return;
        var lose = result.Kind == ResultKind.Lose;
        var target = lose ? 0.15f : 0.24f;
        var t = Math.Min(1f, frame / (float)FadeFrames);
        var dim = new DimDisplay(display) { Factor = 1f + (target - 1f) * t, Bleed = lose && frame > 2 };
        try
        {
            finished.Draw(dim);
        }
        catch (Exception e)
        {
            // Some old games can't draw twice; show the result on black instead.
            backgroundFailed = true;
            Console.WriteLine($"Game over: the finished game couldn't be drawn behind the result: {e.Message}");
        }
    }

    /// <summary>The top row and text of a headline line; a one-word headline sits in the middle.</summary>
    private (int Top, string? Text) Line(bool second)
    {
        if (result.Line1 == null) return second ? (18, result.Line2) : (18, null);
        return second ? (27, result.Line2) : (9, result.Line1);
    }

    private int Landing(bool second) => second && result.Line1 != null ? SecondLanding : FirstLanding;

    private void DrawHeadline(IDisplay display, bool second)
    {
        var (top, text) = Line(second);
        if (text == null) return;
        var landing = Landing(second);
        if (frame < landing - DropFrames) return;

        // The top line falls in from above and the bottom one rises from below, so they never cross;
        // then they bounce (a loss just lands, heavily).
        int y;
        if (frame < landing)
        {
            var p = (frame - (landing - DropFrames)) / (float)DropFrames;
            var travel = (int)(48 * (1 - p) * (1 - p));
            y = second && result.Line1 != null ? top + travel : top - travel;
        }
        else
        {
            int[] bounce = result.Kind == ResultKind.Lose ? new[] { 1, 1, 0 } : new[] { -3, -4, -3, -1, 0, -1, 0 };
            var after = frame - landing;
            y = top + (after < bounce.Length ? bounce[after] : 0);
        }

        mask ??= new MaskDisplay(display.Width, display.Height);
        mask.Clear();
        var width = TinyFont.Width(text, Scale);
        var left = 32 - width / 2;
        TinyFont.Draw(mask, left, y, Color.White, text, Scale);

        for (var py = Math.Max(0, y - 1); py <= Math.Min(display.Height - 1, y + 15); py++)
        for (var px = Math.Max(0, left - 1); px <= Math.Min(display.Width - 1, left + width); px++)
        {
            if (mask[px, py])
                display.SetPixel(px, py, Glint(px, py, Shade(px, py, y)));
            else if (mask[px - 1, py] || mask[px + 1, py] || mask[px, py - 1] || mask[px, py + 1] ||
                     mask[px - 1, py - 1] || mask[px + 1, py + 1] || mask[px + 1, py - 1] || mask[px - 1, py + 1])
                display.SetPixel(px, py, Color.Black);
        }
    }

    /// <summary>The headline's colour at a pixel: a top-to-bottom gradient in the result's colours.</summary>
    private Color Shade(int x, int y, int top)
    {
        var t = Math.Clamp((y - top) / 14f, 0f, 1f);
        var (a, b) = result.Kind switch
        {
            ResultKind.Win => (Color.FromArgb(255, 245, 160), Color.FromArgb(255, 140, 0)),
            ResultKind.Lose => (Color.FromArgb(255, 90, 70), Color.FromArgb(150, 0, 12)),
            ResultKind.PlayerWins when result.Winner == 1 => (Color.FromArgb(170, 230, 255), Color.FromArgb(20, 90, 255)),
            ResultKind.PlayerWins => (Color.FromArgb(255, 170, 205), Color.FromArgb(225, 20, 100)),
            ResultKind.TeamWin => (Color.FromArgb(190, 255, 220), Color.FromArgb(10, 170, 120)),
            ResultKind.Draw when x < 32 => (Color.FromArgb(170, 230, 255), Color.FromArgb(20, 90, 255)),
            ResultKind.Draw => (Color.FromArgb(255, 170, 205), Color.FromArgb(225, 20, 100)),
            _ => (Color.FromArgb(150, 235, 255), Color.FromArgb(120, 80, 255)),
        };
        return Mix(a, b, t);
    }

    /// <summary>A band of light sweeps across a win now and then; a game that's over just twinkles.</summary>
    private Color Glint(int x, int y, Color colour)
    {
        if (frame < SecondLanding) return colour;
        if (result.Celebrates || result.Kind == ResultKind.Draw)
        {
            var band = (frame - SecondLanding) * 2 % 150 - 20;
            var d = Math.Abs(x + y / 2 - band);
            if (d < 2) return Mix(colour, Color.White, 0.75f);
            if (d < 4) return Mix(colour, Color.White, 0.35f);
        }
        else if (result.Kind == ResultKind.Over && ColorFx.Twinkle(frame, x * 7 + y * 13, every: 97, length: 2))
            return Color.White;
        return colour;
    }

    private void DrawCrowns(IDisplay display)
    {
        if (frame < FirstLanding) return;
        var (top, text) = Line(second: false);
        if (text == null) return;
        var width = TinyFont.Width(text, Scale);
        var leftX = 32 - width / 2 - 11;
        var rightX = 32 + width / 2 + 5;
        if (leftX < 0 || rightX + 7 > display.Width) return;
        var bob = frame / 8 % 2;
        DrawCrown(display, leftX, top + 6 + bob);
        DrawCrown(display, rightX, top + 6 + 1 - bob);
    }

    private void DrawCrown(IDisplay display, int x, int y)
    {
        for (var j = 0; j < Crown.Length; j++)
        for (var i = 0; i < Crown[j].Length; i++)
        {
            if (Crown[j][i] != '1') continue;
            var jewel = j == 2 && i == 3;
            var tip = j == 0;
            display.SetPixel(x + i, y + j, jewel ? Color.FromArgb(255, 40, 80) : tip ? Color.FromArgb(255, 245, 170) : Gold);
        }
    }

    private void DrawCaption(IDisplay display)
    {
        if (frame < CaptionFrame) return;
        var fade = Math.Min(1f, (frame - CaptionFrame) / 6f);
        const int y = 46;

        if (score is { } s)
        {
            var counted = Math.Min(1f, (frame - CaptionFrame) / (float)CountFrames);
            var shown = (int)(s * counted * (2 - counted)); // eases out as it arrives
            var label = play == PlayStyle.Coop ? "TEAM" : "SCORE";
            var showBest = counted >= 1 && (frame - CaptionFrame - CountFrames) / 50 % 2 == 1;
            if (!showBest)
                TinyFont.DrawCentered(display, 32, y, ColorFx.Dim(Color.White, fade), $"{label} {shown}");
            else if (newBest)
                TinyFont.DrawCentered(display, 32, y, ColorFx.Pulse(Gold, Color.FromArgb(255, 245, 170), frame, 4), "NEW BEST!");
            else
                TinyFont.DrawCentered(display, 32, y, Color.FromArgb(150, 150, 175), $"BEST {best}");
            return;
        }

        var colour = result.Kind switch
        {
            ResultKind.PlayerWins => ColorFx.Dim(result.Winner == 1 ? P2 : P1, 0.85f),
            ResultKind.Lose => Color.FromArgb(200, 60, 50),
            ResultKind.Win => Gold,
            ResultKind.TeamWin => Mint,
            _ => Color.FromArgb(170, 170, 200),
        };
        TinyFont.DrawCentered(display, 32, y, ColorFx.Dim(colour, fade), result.Caption);
    }

    private static (int X, string Text, Color Colour) Chip(bool again) =>
        again ? (2, "AGAIN", AgainGreen) : (33, "MENU", MenuRed);

    private void DrawChoices(IDisplay display)
    {
        if (frame < ArmFrame - 6) return;
        var rise = Math.Max(0, ArmFrame - frame) * 2; // slides up from the bottom edge
        DrawChip(display, again: true, ChoiceY + rise);
        DrawChip(display, again: false, ChoiceY + rise);
    }

    private void DrawChip(IDisplay display, bool again, int y)
    {
        var (x, text, colour) = Chip(again);
        var mine = again ? GameOverAction.PlayAgain : GameOverAction.Exit;
        const int width = 29;
        const int height = 9;

        Color fill, border, ink;
        if (chosen == mine)
        {
            var flash = chosenFrames % 2 == 0;
            fill = flash ? colour : Color.White;
            border = Color.White;
            ink = flash ? Color.White : colour;
        }
        else if (chosen != GameOverAction.None)
        {
            fill = Color.Black;
            border = ColorFx.Dim(colour, 0.25f);
            ink = ColorFx.Dim(colour, 0.3f);
        }
        else
        {
            // Glows in step with its button's light.
            var on = frame >= ArmFrame && (frame / 8 % 2 == 0) == again;
            fill = ColorFx.Dim(colour, on ? 0.55f : 0.2f);
            border = on ? Mix(colour, Color.White, 0.4f) : colour;
            ink = Color.White;
        }

        // While it slides up, only the part on the panel is drawn.
        var visible = Math.Min(height, display.Height - y);
        if (visible <= 0) return;
        display.DrawRectangle(x, y, width, visible, border, fill);
        // Rounded corners.
        foreach (var (cx, cy) in new[] { (x, y), (x + width - 1, y), (x, y + height - 1), (x + width - 1, y + height - 1) })
            if (cy < display.Height) display.SetPixel(cx, cy, Color.Black);
        TinyFont.DrawCentered(display, x + width / 2 + 1, y + 2, ink, text);
    }

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>Passes pixels through, fading them out between two rows and dropping them below.</summary>
    private sealed class FadeBelow : IDisplay
    {
        private readonly IDisplay inner;
        private readonly int top, bottom;

        public FadeBelow(IDisplay inner, int top, int bottom) => (this.inner, this.top, this.bottom) = (inner, top, bottom);

        public int Width => inner.Width;
        public int Height => inner.Height;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }

        public void SetPixel(int x, int y, Color color)
        {
            if (y >= bottom) return;
            inner.SetPixel(x, y, y < top ? color : ColorFx.Dim(color, (bottom - y) / (float)(bottom - top + 1)));
        }

        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
    }
}
