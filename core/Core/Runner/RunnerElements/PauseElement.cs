using Core.Sounds;
using System.Diagnostics;
using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Core.Runner.RunnerElements;

/// <summary>
/// The pause screen. The game stays frozen and dimmed behind a big breathing pause sign and
/// "PAUSED", in calm cool colours (red is for losing). Two choices sit at the bottom, coloured like
/// their buttons: Green (or Yellow, the button that paused) plays on; Red goes to the menu, but only
/// when held for a moment, so a stray tap can't throw away a run. Playing on counts down 3-2-1 while
/// the game brightens back up, so nobody is caught out the instant it moves. Either player can choose.
/// Timing comes from a clock, not frames, so it feels the same whatever rate the game ran at.
/// </summary>
public class PauseElement : IDuoPlayableGameElement, IOwnButtonLights
{
    private const double ArmMs = 250;        // Buttons count from here (once they've been let go).
    private const double FadeMs = 220;       // The game dims over this long.
    private const double SignMs = 60;        // The pause sign pops in...
    private const double HeadlineMs = 110;   // ...then "PAUSED" drops in...
    private const double DropMs = 160;
    private const double ChoicesMs = 170;    // ...and the choices slide up.
    private const double SlideMs = 150;
    private const double HoldMs = 900;       // Red held this long goes to the menu.
    private const double LeaveMs = 220;      // The chosen chip flashes this long before the screen goes.
    private const double HintMs = 1600;      // How long "HOLD RED TO QUIT" shows after a tap.
    private const double BeatMs = 380;       // One count of the 3-2-1.
    private const int Beats = 3;
    private const float Dimmed = 0.25f;
    private const int ChoiceY = 55;
    private const int HintY = 45;

    private static readonly Color PlayGreen = Color.FromArgb(40, 210, 80);
    private static readonly Color MenuRed = Color.FromArgb(235, 45, 45);
    private static readonly Color Ice = Color.FromArgb(205, 245, 255);
    private static readonly Color Cyan = Color.FromArgb(40, 200, 255);
    private static readonly Color Violet = Color.FromArgb(120, 80, 255);

    private enum Phase { Paused, Countdown, Leaving }

    private readonly Func<double> clockMs;
    private readonly Particles particles = new(gravity: 0.04f, maxParticles: 120);
    private readonly bool[] released = new bool[3];
    private readonly bool[] redDown = new bool[3];
    private readonly (bool, bool, bool, bool)?[] lit = new (bool, bool, bool, bool)?[3];
    private MaskDisplay? mask;

    private IPlayableGameElement? game;
    private bool backgroundFailed;
    private string title = "";
    private Phase phase;
    private double startMs, phaseMs, lastMs, nowMs;
    private double holdMs, hintUntilMs;
    private int beat = -1;

    /// <param name="fontFactory">Not used: everything is drawn with <see cref="TinyFont"/>.</param>
    /// <param name="clockMs">Milliseconds from any start; tests pass their own.</param>
    public PauseElement(IFontFactory? fontFactory = null, Func<double>? clockMs = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        Reset();
    }

    public GamePauseAction PauseAction { get; private set; }

    public GameOverState State => PauseAction == GamePauseAction.Paused ? GameOverState.None : GameOverState.EndOfGame;

    /// <summary>How far the menu hold has got, 0 to 1.</summary>
    public float HoldProgress => (float)Math.Clamp(holdMs / HoldMs, 0, 1);

    /// <summary>True while the 3-2-1 runs.</summary>
    public bool CountingDown => phase == Phase.Countdown;

    /// <summary>Pauses with nothing behind (the old entry point).</summary>
    public void Reset() => Begin(null, null);

    /// <summary>
    /// Pauses <paramref name="paused"/>, which is drawn dimmed behind the screen (but never updated),
    /// with <paramref name="gameTitle"/> along the top.
    /// </summary>
    public void Begin(IPlayableGameElement? paused, string? gameTitle)
    {
        game = paused;
        backgroundFailed = false;
        title = (gameTitle ?? "").ToUpperInvariant();
        if (TinyFont.Width(title) > 64) title = title[..16];
        PauseAction = GamePauseAction.Paused;
        phase = Phase.Paused;
        startMs = phaseMs = lastMs = nowMs = clockMs();
        holdMs = 0;
        hintUntilMs = double.NegativeInfinity;
        beat = -1;
        Array.Clear(released);
        Array.Clear(redDown);
        Array.Clear(lit);
        particles.Clear();
    }

    private double Since => nowMs - startMs;
    private double InPhase => nowMs - phaseMs;

    // ---- Input

    public void HandleInput(IPlayerConsole player1Console) => Read(player1Console, 1);

    public void Handle2PInput(IPlayerConsole player2Console) => Read(player2Console, 2);

    private void Read(IPlayerConsole console, int player)
    {
        var buttons = console.ReadButtons();
        Light(console, player);
        redDown[player] = false;
        if (phase != Phase.Paused || clockMs() - startMs < ArmMs) return;
        // The Yellow that paused (or anything mashed as it did) has to be let go first.
        if (!released[player])
        {
            released[player] = buttons == Buttons.None;
            return;
        }
        if (buttons.IsGreenPushed() || buttons.IsYellowPushed())
            StartCountdown();
        else if (buttons.IsBluePushed() && game is IPauseHint hint)
        {
            hint.TakeHint();
            StartCountdown();
        }
        else
            redDown[player] = buttons.IsRedPushed();
    }

    private void StartCountdown()
    {
        phase = Phase.Countdown;
        phaseMs = nowMs;
        holdMs = 0;
        beat = -1;
        particles.Burst(2, ChoiceY, 29, 4, PlayGreen, 14);
        particles.Burst(2, ChoiceY, 29, 4, Color.White, 5);
    }

    // ---- Update

    public void Update()
    {
        nowMs = clockMs();
        var dt = Math.Clamp(nowMs - lastMs, 0, 100);
        lastMs = nowMs;
        particles.Update();

        switch (phase)
        {
            case Phase.Paused:
                var holding = redDown[1] || redDown[2];
                if (holding)
                {
                    holdMs += dt;
                    if (holdMs >= HoldMs) Leave();
                }
                else if (holdMs > 0)
                {
                    // A tap (or a hold let go early) drains back and says how to quit.
                    hintUntilMs = nowMs + HintMs;
                    holdMs = Math.Max(0, holdMs - dt * 3);
                }
                break;

            case Phase.Countdown:
                var b = (int)(InPhase / BeatMs);
                if (b != beat && b < Beats)
                {
                    beat = b;
                    particles.Burst(26, 26, 12, 8, Beats - b == 1 ? PlayGreen : Cyan, 10);
                    Sfx.Play(Sfx.Arcade.CountBeat, pitch: 1 + b * 0.12f);
                }
                if (InPhase >= BeatMs * Beats)
                {
                    PauseAction = GamePauseAction.Resume;
                    Sfx.Play(Sfx.Arcade.CountGo);
                }
                break;

            case Phase.Leaving:
                if (InPhase >= LeaveMs) PauseAction = GamePauseAction.Exit;
                break;
        }
    }

    private void Leave()
    {
        Sfx.Play(Sfx.Arcade.Quit);
        phase = Phase.Leaving;
        phaseMs = nowMs;
        holdMs = HoldMs;
        particles.Burst(33, ChoiceY, 29, 4, MenuRed, 18);
        particles.Burst(33, ChoiceY, 29, 4, Color.White, 6);
    }

    // ---- Lights

    /// <summary>
    /// While paused, Green and Yellow (play on) take turns with Red (menu), slowly. Holding Red keeps
    /// it lit alone; the countdown flashes Green on each beat.
    /// </summary>
    private void Light(IPlayerConsole console, int player)
    {
        (bool Red, bool Green, bool Blue, bool Yellow) want;
        switch (phase)
        {
            case Phase.Leaving:
                want = (true, false, false, false);
                break;
            case Phase.Countdown:
                var flash = InPhase % BeatMs < 120;
                want = (false, flash, false, false);
                break;
            default:
                if (holdMs > 0)
                    want = (true, false, false, false);
                else
                {
                    var play = PlayTurn;
                    want = (!play, play, play && game is IPauseHint, play);
                }
                break;
        }

        if (lit[player] == want) return;
        lit[player] = want;
        console.LightButtons(want.Red, want.Green, want.Blue, want.Yellow);
    }

    /// <summary>Whose turn it is to glow: the play-on buttons or the menu button.</summary>
    private bool PlayTurn => Since % 1100 < 550;

    // ---- Drawing

    public void Draw(IDisplay display)
    {
        DrawFrozenGame(display);

        if (title.Length > 0)
        {
            var titleFade = phase == Phase.Countdown ? 1 - Progress() : Math.Min(1f, (float)(Since / FadeMs));
            display.DrawRectangle(0, 0, display.Width, 7, Color.Black, Color.Black);
            TinyFont.DrawCentered(display, 32, 1, ColorFx.Dim(Color.FromArgb(200, 200, 225), titleFade * 0.75f), title);
        }

        if (phase == Phase.Countdown)
            DrawCountdown(display);
        else
        {
            DrawSign(display);
            DrawHeadline(display);
            DrawHint(display);
            DrawChoices(display);
        }
        particles.Draw(display);
    }

    /// <summary>How far through the 3-2-1 we are, 0 to 1.</summary>
    private float Progress() => (float)Math.Clamp(InPhase / (BeatMs * Beats), 0, 1);

    private void DrawFrozenGame(IDisplay display)
    {
        if (game == null || backgroundFailed) return;
        var factor = phase switch
        {
            Phase.Countdown => Dimmed + (1 - Dimmed) * Progress() * Progress(),
            Phase.Leaving => Dimmed * (1 - (float)Math.Min(1, InPhase / LeaveMs) * 0.6f),
            _ => 1 + (Dimmed - 1) * (float)Math.Min(1, Since / FadeMs),
        };
        try
        {
            game.Draw(new DimDisplay(display) { Factor = factor });
        }
        catch (Exception e)
        {
            // Some old games can't draw twice; pause on black instead.
            backgroundFailed = true;
            Console.WriteLine($"Pause: the game couldn't be drawn behind the pause screen: {e.Message}");
        }
    }

    /// <summary>The ❚❚ sign: two bars that pop in, then breathe.</summary>
    private void DrawSign(IDisplay display)
    {
        if (Since < SignMs) return;
        var pop = Math.Min(1f, (float)((Since - SignMs) / 120));
        var height = 4 + (int)(10 * pop);
        var top = 18 - height / 2;
        var breath = 0.72f + 0.28f * (0.5f + 0.5f * MathF.Sin((float)(Since / 1700 * Math.Tau)));
        foreach (var left in new[] { 24, 35 })
        {
            display.DrawRectangle(left - 1, top - 1, 7, height + 2, Color.Black, Color.Black);
            for (var y = 0; y < height; y++)
            {
                var colour = ColorFx.Dim(Glint(left + 2, top + y, Gradient(y / (float)Math.Max(1, height - 1))), breath);
                var inset = y == 0 || y == height - 1 ? 1 : 0; // rounded ends
                display.DrawLine(left + inset, top + y, left + 4 - inset, top + y, colour);
            }
        }
    }

    private void DrawHeadline(IDisplay display)
    {
        if (Since < HeadlineMs) return;
        const string text = "PAUSED";
        const int scale = 2;
        const int rest = 29;
        var p = Math.Min(1f, (float)((Since - HeadlineMs) / DropMs));
        var y = rest - (int)(8 * (1 - p) * (1 - p));
        if (p >= 1)
        {
            // A small settle once it lands.
            int[] bounce = { -1, -1, 0 };
            var after = (int)((Since - HeadlineMs - DropMs) / 33);
            if (after < bounce.Length) y += bounce[after];
        }
        DrawOutlined(display, text, scale, y, py => Gradient((py - y) / 9f), p);
    }

    /// <summary>Draws centred text with a black outline, each pixel coloured by its row.</summary>
    private void DrawOutlined(IDisplay display, string text, int scale, int y, Func<int, Color> shade, float fade = 1)
    {
        mask ??= new MaskDisplay(display.Width, display.Height);
        mask.Clear();
        var width = TinyFont.Width(text, scale);
        var left = 32 - width / 2;
        var height = TinyFont.CharHeight * scale;
        TinyFont.Draw(mask, left, y, Color.White, text, scale);

        for (var py = Math.Max(0, y - 1); py <= Math.Min(display.Height - 1, y + height); py++)
        for (var px = Math.Max(0, left - 1); px <= Math.Min(display.Width - 1, left + width); px++)
        {
            if (mask[px, py])
                display.SetPixel(px, py, ColorFx.Dim(Glint(px, py, shade(py)), fade));
            else if (mask[px - 1, py] || mask[px + 1, py] || mask[px, py - 1] || mask[px, py + 1] ||
                     mask[px - 1, py - 1] || mask[px + 1, py + 1] || mask[px + 1, py - 1] || mask[px - 1, py + 1])
                display.SetPixel(px, py, Color.Black);
        }
    }

    /// <summary>Ice at the top, through cyan, to violet at the bottom.</summary>
    private static Color Gradient(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5f ? Mix(Ice, Cyan, t * 2) : Mix(Cyan, Violet, (t - 0.5f) * 2);
    }

    /// <summary>Every few seconds a soft band of light sweeps across the sign and headline.</summary>
    private Color Glint(int x, int y, Color colour)
    {
        var band = (int)(Since / 30) % 110 - 20;
        var d = Math.Abs(x + y / 2 - band);
        if (d < 2) return Mix(colour, Color.White, 0.6f);
        if (d < 3) return Mix(colour, Color.White, 0.25f);
        return colour;
    }

    private void DrawHint(IDisplay display)
    {
        if (phase == Phase.Leaving) return;
        if (redDown[1] || redDown[2])
            TinyFont.DrawCentered(display, 32, HintY, Mix(MenuRed, Color.White, 0.35f), "HOLD TO QUIT");
        else if (nowMs < hintUntilMs)
        {
            var fade = (float)Math.Min(1, (hintUntilMs - nowMs) / 300);
            TinyFont.DrawCentered(display, 32, HintY, ColorFx.Dim(Color.FromArgb(230, 170, 170), fade), "HOLD RED TO QUIT");
        }
        else if (game is IPauseHint hint && Since >= ChoicesMs)
            TinyFont.DrawCentered(display, 32, HintY, Color.FromArgb(90, 140, 255), hint.HintLabel);
    }

    private void DrawChoices(IDisplay display)
    {
        if (Since < ChoicesMs) return;
        var p = Math.Min(1f, (float)((Since - ChoicesMs) / SlideMs));
        var rise = (int)(10 * (1 - p) * (1 - p));
        DrawPlayChip(display, ChoiceY + rise);
        DrawMenuChip(display, ChoiceY + rise);
    }

    private void DrawPlayChip(IDisplay display, int y)
    {
        var on = PlayTurn && holdMs <= 0;
        var leaving = phase == Phase.Leaving;
        var fill = leaving ? Color.Black : ColorFx.Dim(PlayGreen, on ? 0.55f : 0.2f);
        var border = leaving ? ColorFx.Dim(PlayGreen, 0.25f) : on ? Mix(PlayGreen, Color.White, 0.4f) : PlayGreen;
        var ink = leaving ? ColorFx.Dim(PlayGreen, 0.3f) : Color.White;
        DrawChip(display, 2, y, "PLAY", border, fill, ink, 0, fill);
    }

    private void DrawMenuChip(IDisplay display, int y)
    {
        if (phase == Phase.Leaving)
        {
            var flash = (int)(InPhase / 40) % 2 == 0;
            DrawChip(display, 33, y, "MENU", Color.White, flash ? MenuRed : Color.White, flash ? Color.White : MenuRed, 0, MenuRed);
            return;
        }
        var holding = holdMs > 0;
        var on = !PlayTurn || holding;
        // While held, the empty part goes dark so the bright fill reads as progress.
        var fill = ColorFx.Dim(MenuRed, holding ? 0.12f : on ? 0.45f : 0.2f);
        var border = on ? Mix(MenuRed, Color.White, 0.4f) : MenuRed;
        // While Red is held the chip fills from the left with bright red.
        DrawChip(display, 33, y, "MENU", border, fill, Color.White, HoldProgress, Mix(MenuRed, Color.FromArgb(255, 170, 140), 0.3f));
    }

    private static void DrawChip(IDisplay display, int x, int y, string text, Color border, Color fill, Color ink,
        float filled, Color fillColour)
    {
        const int width = 29;
        const int height = 9;
        var visible = Math.Min(height, display.Height - y);
        if (visible <= 0) return;
        display.DrawRectangle(x, y, width, visible, border, fill);
        var bar = (int)((width - 2) * filled);
        if (bar > 0 && visible > 2)
            display.DrawRectangle(x + 1, y + 1, bar, Math.Min(height - 2, visible - 1), fillColour, fillColour);
        // Rounded corners.
        foreach (var (cx, cy) in new[] { (x, y), (x + width - 1, y), (x, y + height - 1), (x + width - 1, y + height - 1) })
            if (cy < display.Height) display.SetPixel(cx, cy, Color.Black);
        TinyFont.DrawCentered(display, x + width / 2 + 1, y + 2, ink, text);
    }

    private void DrawCountdown(IDisplay display)
    {
        if (beat < 0) return;
        var into = Math.Clamp((float)((InPhase - beat * BeatMs) / BeatMs), 0, 1);
        var number = (Beats - beat).ToString();

        // A ring spreads out from the number on each beat.
        var ringColour = ColorFx.Dim(Beats - beat == 1 ? PlayGreen : Cyan, (1 - into) * 0.8f);
        display.DrawCircle(32, 30, 9 + (int)(into * 22), ringColour);

        // Each number lands big and settles, then fades as the next comes.
        var scale = into < 0.12f ? 5 : 4;
        var height = TinyFont.CharHeight * scale;
        var top = 30 - height / 2;
        var fade = into > 0.8f ? (1 - into) / 0.2f : 1;
        var last = Beats - beat == 1;
        DrawOutlined(display, number, scale, top,
            py => last
                ? Mix(Color.FromArgb(200, 255, 210), PlayGreen, Math.Clamp((py - top) / (float)height, 0, 1))
                : Gradient((py - top) / (float)height),
            fade);
    }

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
