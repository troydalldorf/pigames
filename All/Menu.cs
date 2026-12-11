using System.Diagnostics;
using System.Drawing;
using All.Shelves;
using Core;
using Core.Display;
using Core.Fonts;
using Core.Runner;
using Core.Settings;
using Core.Sounds;

namespace All;

/// <summary>
/// The game-select screen. Games sit on genre shelves: left and right slide through the shelf's
/// carousel of animated icons, up and down change shelf. Green starts a one-mode game; for a game
/// with several modes the first Green arms the mode chips, left and right pick one, and Green
/// again starts it (Red backs out). Starting zooms the icon up to fill the panel and dissolves it;
/// coming back plays the zoom in reverse. After a long idle the menu tours the games on its own.
/// All motion runs off a clock, so it plays the same however long a frame takes.
/// When a new build is staged (see <see cref="StagedUpdates"/>) the menu offers it: Green installs
/// it and restarts the arcade, Red puts it off until the next game ends. Left untouched for ten
/// minutes, with nobody at the cabinet, the menu installs it by itself.
/// Shelves the menu fills itself: NEW (the seven games that joined the arcade most recently), TOP
/// PLAYS (the most-started games) and SYSTEM, whose one tile opens
/// the <see cref="SettingsScreen"/>. Left alone long enough, the panel dims until someone comes
/// back. Every move makes a sound.
/// </summary>
public class Menu : IPlayableGameElement, IOwnButtonLights
{
    // Seconds.
    public const double LaunchZoom = 0.35, LaunchHold = 0.9, LaunchEnd = 1.4, ReturnTime = 0.3;
    public const double AttractAfter = 45, AttractStep = 2.4;
    public const double InstallDelay = 0.8, AutoInstallAfter = 600, FailedShown = 4, SettingsTimeout = 60;
    private const double RepeatDelay = 0.35, RepeatInterval = 0.12;
    // Green must read pressed this many frames in a row, so one glitched read can't start a game.
    private const int GreenConfirmReads = 2;

    // Layout, in panel pixels.
    private const int BarHeight = 7, TileX = 19, TileY = 10, Spacing = 34, NameY = 39, ChipY = 52;
    private static readonly Color TileGround = Color.FromArgb(8, 7, 13);
    private static readonly Color ChipIdle = Color.FromArgb(61, 58, 74), ChipIdleText = Color.FromArgb(138, 134, 160);

    private enum Phase { Browse, Armed, Launching, Returning, Offer, Installing, Settings }
    private static readonly Color Yes = Color.FromArgb(70, 220, 110), Later = Color.FromArgb(235, 80, 80);

    private readonly List<GameEntry>[] shelves;
    private readonly int[] cursor;
    private readonly Action<GameEntry, GameMode> launch;
    private readonly Func<double> clock;
    private readonly MenuMemory memory;
    private readonly IUpdateSource? updates;
    private readonly PixelCanvas frame = new(64, 64);
    private readonly PixelCanvas icon = new(24, 24);
    private readonly List<Spark> sparks = new();
    private readonly int[] dissolveOrder;
    private readonly ArcadeSettings settings;
    private readonly Action<string>? shell;
    private SettingsScreen? settingsScreen;
    private int? brightnessShown;
    private bool greenHeld;

    private int shelf;
    private Phase phase = Phase.Browse;
    private double phaseStart, lastTime, lastInput;
    private double carX, slideY, nameBounce;
    private bool landed = true;
    private bool attract;
    private double attractNext;
    private int attractMoves;
    private GameEntry? launching;
    private int launchingMode;

    private JoystickDirection heldDirection = JoystickDirection.None;
    private double nextRepeatAt;
    private bool stickNeedsRelease; // After a game or a wake-up, a stick still held must be let go first.
    private int greenReads;
    private bool greenArmed; // Set once Green has been seen released, so a held Green never launches.
    private bool redDown = true;
    private (bool Red, bool Green)? lights;
    private PendingUpdate? offer;
    private string? putOff; // The update Red put off; it's offered again once a game has been played.
    private bool installTried;
    private double failedUntil = double.MinValue;

    public Menu(GameRunner runner, IFontFactory fontFactory) : this(runner, Catalog.Build(fontFactory))
    {
    }

    private Menu(GameRunner runner, IReadOnlyList<GameEntry> games)
        : this(games,
            (game, mode) => runner.Run(mode.Create, mode.DisplayInterval, name: $"{game.Name} {mode.Label}",
                play: mode.Play, title: game.Name, stepsPerSecond: mode.StepsPerSecond),
            StopwatchClock(), new MenuMemory(MenuMemory.DefaultPath), new StagedUpdates(games.Select(g => g.Name).ToList()),
            ArcadeSettings.Current)
    {
    }

    /// <param name="settings">The cabinet's settings; null keeps defaults for this run only (the sim).</param>
    /// <param name="shell">Runs the settings screen's power-off command; null runs it for real.</param>
    public Menu(IReadOnlyList<GameEntry> games, Action<GameEntry, GameMode> launch, Func<double> clock, MenuMemory memory,
        IUpdateSource? updates = null, ArcadeSettings? settings = null, Action<string>? shell = null)
    {
        this.launch = launch;
        this.clock = clock;
        this.memory = memory;
        this.updates = updates;
        this.settings = settings ?? ArcadeSettings.Load(null);
        this.shell = shell;
        shelves = Catalog.Shelves.Select(s => games.Where(g => g.Shelf == s.Id).ToList()).ToArray();
        shelves[(int)Shelf.System].Add(new GameEntry(Catalog.SettingsName, Shelf.System,
            new[] { new GameMode("OPEN", () => throw new InvalidOperationException("Settings isn't a game")) }));
        cursor = new int[shelves.Length];
        memory.NoteGames(games.Select(g => g.Name), GameDates.Added, DateTimeOffset.Now);
        RebuildRecent(games);
        shelf = shelves[(int)Shelf.Recent].Count > 0 ? (int)Shelf.Recent : (int)Shelf.Shooters;
        lastTime = lastInput = clock();
        var random = new Random(42);
        dissolveOrder = Enumerable.Range(0, 256).OrderBy(_ => random.Next()).ToArray();
    }

    private static Func<double> StopwatchClock()
    {
        var stopwatch = Stopwatch.StartNew();
        return () => stopwatch.Elapsed.TotalSeconds;
    }

    // ---- What the sim (and anything else) can see.
    public Shelf CurrentShelf => (Shelf)shelf;
    public GameEntry Selected => Games[Wrap(cursor[shelf], Games.Count)];
    public string SelectedMode => Selected.Modes[memory.ModeFor(Selected.Name, Selected.Modes.Count)].Label;
    public bool IsArmed => phase == Phase.Armed;
    public bool IsBusy => phase is Phase.Launching or Phase.Returning;
    public bool IsAttract => attract;
    public bool IsOffering => phase == Phase.Offer;
    public bool IsInstalling => phase == Phase.Installing;
    public bool ShowsUpdateFailed => clock() < failedUntil;
    public bool InSettings => phase == Phase.Settings;
    public SettingsScreen? Settings => settingsScreen;
    /// <summary>The brightness the menu last gave the panel, in percent.</summary>
    public int? BrightnessShown => brightnessShown;
    /// <summary>True while the panel is dimmed because nobody's been at the cabinet.</summary>
    public bool IsDimmed => attract && settings.DimAfterMinutes > 0 && clock() - lastInput >= settings.DimAfterMinutes * 60;
    public IReadOnlyList<GameEntry> ShelfGames(Shelf s) => shelves[(int)s];
    public PixelCanvas Frame => frame;

    private List<GameEntry> Games => shelves[shelf];
    private ShelfInfo Info => Catalog.Shelves[shelf];
    private static int Wrap(int i, int n) => n == 0 ? 0 : (i % n + n) % n;

    private void RebuildRecent(IEnumerable<GameEntry>? all = null)
    {
        var known = (all ?? shelves.Where((_, i) => !Catalog.IsMenuShelf((Shelf)i)).SelectMany(s => s)).ToDictionary(g => g.Name);
        var recent = shelves[(int)Shelf.Recent];
        recent.Clear();
        recent.AddRange(memory.Recent.Where(known.ContainsKey).Select(n => known[n]));
        var fresh = shelves[(int)Shelf.New];
        fresh.Clear();
        // Newest of the games still in the catalog (a removed game's date stays in the file, unused).
        fresh.AddRange(memory.Newest(int.MaxValue).Where(known.ContainsKey).Take(Catalog.NewCount).Select(n => known[n]));
        var top = shelves[(int)Shelf.MostPlayed];
        top.Clear();
        top.AddRange(memory.MostPlayed.Where(known.ContainsKey).Select(n => known[n]));
    }

    // ---- Input

    public void HandleInput(IPlayerConsole console)
    {
        var now = clock();
        if (phase == Phase.Launching && now - phaseStart >= LaunchEnd) Launch();
        if (IsBusy)
        {
            Light(console, false, false);
            return;
        }
        if (phase == Phase.Installing)
        {
            Light(console, false, false);
            if (!installTried && now - phaseStart >= InstallDelay) Install(now);
            return;
        }

        var buttons = console.ReadButtons();
        if (phase == Phase.Settings)
        {
            SettingsInput(console, buttons, now);
            return;
        }
        if (buttons.IsGreenPushed())
        {
            greenReads++;
            if (greenArmed && greenReads == GreenConfirmReads && Woke(now)) Green(now);
        }
        else
        {
            greenReads = 0;
            greenArmed = true;
            Stick(console.ReadJoystick(), now);
        }

        var red = buttons.IsRedPushed();
        if (red && !redDown && Woke(now)) Red();
        redDown = red;

        if (phase == Phase.Offer) Light(console, red: true, green: (int)(now * 3) % 3 != 0);
        else if (phase == Phase.Browse) Light(console, red: false, green: !attract || (int)(now * 2) % 2 == 0);
        else Light(console, red: phase == Phase.Armed, green: phase == Phase.Armed);
    }

    private void SettingsInput(IPlayerConsole console, Buttons buttons, double now)
    {
        var screen = settingsScreen!;
        // Green counts only after GreenConfirmReads reads in a row, as on the shelves, so one
        // glitched read can't change a setting.
        var green = buttons.IsGreenPushed();
        greenReads = green ? greenReads + 1 : 0;
        var confirmed = greenReads >= GreenConfirmReads;
        if (confirmed && !greenHeld && greenArmed)
        {
            lastInput = now;
            screen.GreenPressed(now);
        }
        if (!green) greenArmed = true;
        greenHeld = confirmed;
        if (confirmed) lastInput = now;
        screen.Hold(confirmed && greenArmed, now);
        if (!green) Stick(console.ReadJoystick(), now);
        var red = buttons.IsRedPushed();
        if (red && !redDown && !screen.PoweringOff)
        {
            Sfx.Play(Sfx.Arcade.Cancel);
            phase = Phase.Browse;
            settingsScreen = null;
            lastInput = now;
        }
        redDown = red;
        Light(console, red: !screen.PoweringOff, green: !screen.PoweringOff && (screen.HoldProgress(now) == 0 || (int)(now * 8) % 2 == 0));
    }

    /// <summary>Notes the input. Returns false if it only woke the menu from attract mode.</summary>
    private bool Woke(double now)
    {
        lastInput = now;
        if (!attract) return true;
        attract = false;
        greenArmed = false;
        stickNeedsRelease = true;
        return false;
    }

    private void Stick(JoystickDirection stick, double now)
    {
        var direction = stick.IsUp() ? JoystickDirection.Up
            : stick.IsDown() ? JoystickDirection.Down
            : stick.IsLeft() ? JoystickDirection.Left
            : stick.IsRight() ? JoystickDirection.Right
            : JoystickDirection.None;

        if (direction == JoystickDirection.None)
        {
            heldDirection = JoystickDirection.None;
            stickNeedsRelease = false;
            return;
        }
        if (stickNeedsRelease) return;
        if (phase == Phase.Offer)
        {
            lastInput = now; // Only the buttons answer the prompt, but someone's there.
            return;
        }

        if (direction != heldDirection)
        {
            // New push: move once, then wait before repeating.
            heldDirection = direction;
            nextRepeatAt = now + RepeatDelay;
            if (!Woke(now)) return;
        }
        else if (now >= nextRepeatAt)
        {
            nextRepeatAt = now + RepeatInterval;
            lastInput = now;
        }
        else
        {
            return;
        }

        if (phase == Phase.Settings)
        {
            settingsScreen!.Move(direction, now);
            return;
        }

        if (phase == Phase.Armed)
        {
            if (direction is JoystickDirection.Left or JoystickDirection.Right)
            {
                var g = Selected;
                var m = memory.ModeFor(g.Name, g.Modes.Count);
                memory.PickedMode(g.Name, Wrap(m + (direction == JoystickDirection.Left ? -1 : 1), g.Modes.Count));
                Sfx.Play(Sfx.Arcade.ModeChange, pitch: direction == JoystickDirection.Left ? 0.9f : 1.1f);
            }
            else
            {
                phase = Phase.Browse;
                Sfx.Play(Sfx.Arcade.Cancel);
            }
            return;
        }

        switch (direction)
        {
            case JoystickDirection.Left: Move(-1); break;
            case JoystickDirection.Right: Move(1); break;
            case JoystickDirection.Up: ChangeShelf(-1); break;
            case JoystickDirection.Down: ChangeShelf(1); break;
        }
    }

    private void Green(double now)
    {
        if (phase == Phase.Offer)
        {
            phase = Phase.Installing;
            phaseStart = now;
            Sfx.Play(Sfx.Select);
            return;
        }
        var g = Selected;
        if (g.Name == Catalog.SettingsName && g.Shelf == Shelf.System)
        {
            phase = Phase.Settings;
            phaseStart = now;
            settingsScreen = new SettingsScreen(settings, shell, memory.Plays.Values.Sum());
            greenArmed = false; // The Green that opened it mustn't also act on the first row.
            greenHeld = true;
            Sfx.Play(Sfx.Select);
            return;
        }
        if (phase == Phase.Browse && g.Modes.Count > 1)
        {
            phase = Phase.Armed;
            phaseStart = now;
            Sfx.Play(Sfx.Arcade.Arm);
            return;
        }
        Sfx.Play(Sfx.Arcade.Launch);
        launching = g;
        launchingMode = memory.ModeFor(g.Name, g.Modes.Count);
        phase = Phase.Launching;
        phaseStart = now;
    }

    private void Red()
    {
        if (phase == Phase.Armed)
        {
            phase = Phase.Browse;
            Sfx.Play(Sfx.Arcade.Cancel);
        }
        if (phase == Phase.Offer)
        {
            putOff = offer?.Id;
            phase = Phase.Browse;
            Sfx.Play(Sfx.Back);
        }
    }

    private void Install(double now)
    {
        installTried = true;
        if (offer != null && updates != null && updates.Install(offer)) return; // On the cabinet, the arcade restarts.
        // It didn't take: say so, and don't offer this one again until it's staged afresh.
        putOff = offer?.Id;
        failedUntil = now + FailedShown;
        phase = Phase.Browse;
        installTried = false;
        lastInput = now;
    }

    private void Move(int d)
    {
        if (Games.Count == 0) return;
        if (!attract) Sfx.Play(Sfx.Arcade.MenuMove, pitch: d < 0 ? 0.92f : 1f);
        cursor[shelf] = Wrap(cursor[shelf] + d, Games.Count);
        carX = d * Spacing;
        nameBounce = 1;
        landed = false;
    }

    private void ChangeShelf(int d)
    {
        // The tour skips the shelves the menu fills itself: it shows off games, not settings.
        do shelf = Wrap(shelf + d, shelves.Length);
        while (shelves[shelf].Count == 0 || (attract && Catalog.IsMenuShelf((Shelf)shelf)));
        if (!attract) Sfx.Play(Sfx.Arcade.ShelfChange, pitch: d < 0 ? 1.12f : 1f);
        slideY = d * 40;
        nameBounce = 1;
        carX = 0;
        landed = true;
    }

    private void Launch()
    {
        var game = launching!;
        var mode = launchingMode;
        memory.Played(game.Name, mode);
        RebuildRecent();
        if (shelf == (int)Shelf.Recent) cursor[shelf] = 0; // The game just played is first now.

        var started = clock();
        launch(game, game.Modes[mode]);
        memory.PlayedFor(game.Name, clock() - started);
        RebuildRecent();
        // Top Plays re-sorts as counts change: keep the cursor on the game just played.
        if (shelf == (int)Shelf.MostPlayed)
        {
            var at = shelves[shelf].IndexOf(game);
            cursor[shelf] = at >= 0 ? at : Wrap(cursor[shelf], Math.Max(1, shelves[shelf].Count));
        }

        // Back from the game: ignore anything still held until it's released, and don't let the
        // time spent playing count as menu time.
        phase = Phase.Returning;
        phaseStart = lastTime = lastInput = clock();
        greenArmed = false;
        greenReads = 0;
        redDown = true;
        heldDirection = JoystickDirection.None;
        stickNeedsRelease = true;
        lights = null; // The game set the lights its own way.
        putOff = null; // A game's over, so ask again about an update that was put off.
    }

    private void Light(IPlayerConsole console, bool red, bool green)
    {
        if (lights == (red, green)) return;
        lights = (red, green);
        console.LightButtons(red, green, false, false);
    }

    // ---- Update

    public void Update()
    {
        var now = clock();
        var dt = Math.Clamp(now - lastTime, 0, 0.1);
        lastTime = now;

        carX -= carX * Ease(dt, 13);
        slideY -= slideY * Ease(dt, 12);
        nameBounce -= nameBounce * Ease(dt, 10);
        if (!landed && Math.Abs(carX) < 1.5)
        {
            landed = true;
            for (var i = 0; i < 10; i++)
            {
                var a = i / 10.0 * Math.PI * 2;
                sparks.Add(new Spark(32 + Math.Cos(a) * 14, 23 + Math.Sin(a) * 14, Math.Cos(a) * 14, Math.Sin(a) * 14, 1));
            }
        }
        for (var i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s = s with { X = s.X + s.Vx * dt, Y = s.Y + s.Vy * dt, Life = s.Life - dt * 2.4 };
            if (s.Life <= 0) sparks.RemoveAt(i);
            else sparks[i] = s;
        }

        if (phase == Phase.Returning && now - phaseStart >= ReturnTime)
        {
            phase = Phase.Browse;
            landed = false;
            carX = 0.1;
        }

        var pending = updates?.Pending(now);
        if (phase == Phase.Offer && pending?.Id != offer?.Id) phase = Phase.Browse; // Withdrawn or replaced.
        if (pending != null && phase is Phase.Browse or Phase.Offer)
        {
            if (now - lastInput >= AutoInstallAfter)
            {
                offer = pending;
                attract = false;
                phase = Phase.Installing;
                phaseStart = now;
            }
            else if (phase == Phase.Browse && pending.Id != putOff)
            {
                Sfx.Play(Sfx.Arcade.Offer);
                offer = pending;
                attract = false;
                phase = Phase.Offer;
                phaseStart = now;
                greenArmed = false; // A Green already on its way down to start a game doesn't install.
                greenReads = 0;
            }
        }

        // Settings left open go back to the shelves, so the cabinet can still idle, dim and update.
        if (phase == Phase.Settings && !settingsScreen!.PoweringOff && now - lastInput >= SettingsTimeout)
        {
            phase = Phase.Browse;
            settingsScreen = null;
        }

        if (phase == Phase.Browse && !attract && now - lastInput >= AttractAfter)
        {
            attract = true;
            attractNext = now + AttractStep;
            attractMoves = 0;
        }
        if (attract && now >= attractNext)
        {
            attractNext = now + AttractStep;
            Move(1);
            if (++attractMoves % 4 == 0) ChangeShelf(1);
        }
    }

    private static double Ease(double dt, double rate) => 1 - Math.Exp(-dt * rate);

    // ---- Draw

    public void Draw(IDisplay display)
    {
        var t = clock();
        frame.Clear();
        frame.ResetState();
        switch (phase)
        {
            case Phase.Browse:
            case Phase.Armed:
                DrawBrowse(t);
                break;
            case Phase.Launching:
                DrawLaunch(t - phaseStart, t);
                break;
            case Phase.Returning:
                DrawZoom(1 - Math.Min(1, (t - phaseStart) / ReturnTime), t);
                break;
            case Phase.Offer:
                DrawOffer(t);
                break;
            case Phase.Installing:
                DrawInstalling(t - phaseStart);
                break;
            case Phase.Settings:
                Backdrops.Draw(frame, Info.Id, t);
                frame.ResetState();
                frame.R(0, 0, 64, 64, Color.FromArgb(10, 9, 16)); // A plain ground keeps the rows readable.
                settingsScreen!.Draw(frame, t, Info.Colour);
                break;
        }
        frame.CopyTo(display);
        ShowBrightness(display);
    }

    private void DrawBrowse(double t)
    {
        var col = Info.Colour;
        var list = Games;
        var selected = Selected;
        Backdrops.Draw(frame, Info.Id, t);

        frame.Clip = new Rectangle(0, BarHeight, 64, 64 - BarHeight);
        frame.OffsetY = (int)Math.Round(slideY);
        for (var i = -2; i <= 2; i++)
        {
            var x = TileX + i * Spacing + (int)Math.Round(carX);
            if (x > 63 || x < -26) continue;
            var dim = i == 0 ? 1f : (float)Math.Max(0.3, 1 - Math.Abs(x - TileX) / (double)Spacing * 0.7);
            Tile(x, TileY, list[Wrap(cursor[shelf] + i, list.Count)], t, dim, i == 0, col);
        }

        var name = selected.Name.ToUpperInvariant();
        var w = BigFont.Width(name);
        var ny = NameY + (int)Math.Round(nameBounce * 6);
        if (w <= 62)
        {
            BigFont.Draw(frame, (64 - w) / 2, ny, Color.White, name);
        }
        else
        {
            var o = (int)(t * 16 % (w + 24));
            BigFont.Draw(frame, 2 - o, ny, Color.White, name);
            BigFont.Draw(frame, 2 - o + w + 24, ny, Color.White, name);
        }

        if (t < failedUntil)
        {
            if ((int)(t * 3) % 3 != 0) TinyFont.Draw(frame, (64 - TinyFont.Width("UPDATE FAILED")) / 2, ChipY + 1, Later, "UPDATE FAILED");
        }
        else if (attract)
        {
            if ((int)(t * 2) % 2 == 1) TinyFont.Draw(frame, 11, ChipY + 1, col, "PRESS GREEN");
        }
        else
        {
            DrawChips(selected, t, col);
        }

        frame.ResetState();
        frame.R(0, 0, 64, BarHeight, PixelCanvas.Scale(col, 0.18f));
        TinyFont.Draw(frame, 2, 1, col, Info.Title);
        var count = $"{Wrap(cursor[shelf], list.Count) + 1}/{list.Count}";
        TinyFont.Draw(frame, 63 - TinyFont.Width(count), 1, PixelCanvas.Scale(col, 0.7f), count);

        foreach (var s in sparks)
        {
            frame.Dim = (float)Math.Max(0, s.Life);
            frame.S(s.X, s.Y, col);
        }
        frame.Dim = 1;
    }

    /// <summary>Sets the panel's brightness from the settings, or dims it while nobody's at the cabinet.</summary>
    private void ShowBrightness(IDisplay display)
    {
        var want = IsDimmed ? ArcadeSettings.DimmedBrightness : settings.Brightness;
        if (brightnessShown == want) return;
        brightnessShown = want;
        if (display is IAdjustableBrightness panel) panel.BrightnessPercent = want;
    }

    private void Tile(int x, int y, GameEntry game, double t, float dim, bool centre, Color col)
    {
        frame.Dim = dim;
        frame.B(x, y, 26, 26, centre ? col : PixelCanvas.Scale(col, 0.6f));
        frame.R(x + 1, y + 1, 24, 24, TileGround);
        frame.Dim = 1;
        Icons.Draw(icon, game.Name, t, col);
        frame.Blit(icon, x + 1, y + 1, 1, dim);
    }

    private void DrawChips(GameEntry game, double t, Color col)
    {
        var modes = game.Modes;
        var picked = memory.ModeFor(game.Name, modes.Count);
        var widths = modes.Select(m => TinyFont.Width(m.Label) + 4).ToArray();
        var total = widths.Sum() + 3 * (modes.Count - 1);
        var x = (64 - total) / 2;
        var armed = phase == Phase.Armed;
        if (armed && (int)(t * 4) % 2 == 1)
        {
            TinyFont.Draw(frame, x - 6, ChipY + 1, col, "<");
            TinyFont.Draw(frame, x + total + 3, ChipY + 1, col, ">");
        }
        for (var i = 0; i < modes.Count; i++)
        {
            var w = widths[i];
            var on = i == picked && (armed || modes.Count > 1);
            if (on && armed)
            {
                frame.R(x, ChipY, w, 7, col);
                TinyFont.Draw(frame, x + 2, ChipY + 1, Color.Black, modes[i].Label);
            }
            else if (on)
            {
                frame.B(x, ChipY, w, 7, col);
                TinyFont.Draw(frame, x + 2, ChipY + 1, col, modes[i].Label);
            }
            else
            {
                frame.B(x, ChipY, w, 7, ChipIdle);
                TinyFont.Draw(frame, x + 2, ChipY + 1, ChipIdleText, modes[i].Label);
            }
            x += w + 3;
        }
    }

    private void DrawLaunch(double p, double t)
    {
        DrawZoom(Math.Min(1, p / LaunchZoom), t);
        if (p < LaunchZoom) return;
        if (p < LaunchHold)
        {
            frame.R(0, 51, 64, 9, Color.Black);
            if ((int)(p * 8) % 2 == 1) BigFont.Draw(frame, 17, 52, Info.Colour, "READY");
            return;
        }
        var gone = Math.Min(256, (int)((p - LaunchHold) / (LaunchEnd - LaunchHold) * 256));
        for (var i = 0; i < gone; i++)
        {
            var c = dissolveOrder[i];
            frame.R(c % 16 * 4, c / 16 * 4, 4, 4, Color.Black);
        }
    }

    private void DrawZoom(double p, double t)
    {
        var e = 1 - Math.Pow(1 - p, 3);
        var s = 1 + e * (64 / 24.0 - 1);
        var n = 24 * s;
        var cy = 23 + (32 - 23) * e;
        var game = launching ?? Selected;
        if (phase == Phase.Returning) game = Selected;
        Icons.Draw(icon, game.Name, t, Info.Colour);
        frame.Blit(icon, (int)Math.Round(32 - n / 2), (int)Math.Round(cy - n / 2), s, 0.85f);
    }

    /// <summary>The update prompt: what's new in a box over the shelf's backdrop, and the two buttons.</summary>
    private void DrawOffer(double t)
    {
        var col = Info.Colour;
        var u = offer!;
        Backdrops.Draw(frame, Info.Id, t);
        frame.ResetState();
        frame.R(0, 0, 64, BarHeight, PixelCanvas.Scale(col, 0.18f));
        TinyFont.Draw(frame, 2, 1, col, "UPDATE");

        frame.B(3, 10, 58, 40, col);
        frame.R(4, 11, 56, 38, TileGround);
        var n = u.NewGames.Count;
        int y;
        if (n > 0)
        {
            Centre(BigFont.Width, BigFont.Draw, 14, Color.White, $"{n} NEW");
            Centre(BigFont.Width, BigFont.Draw, 23, Color.White, n == 1 ? "GAME" : "GAMES");
            // The new games' names, scrolling if they don't fit the box.
            var names = string.Join("  ", u.NewGames.Select(g => g.ToUpperInvariant()));
            var w = TinyFont.Width(names);
            frame.Clip = new Rectangle(5, 32, 54, 6);
            if (w <= 54) TinyFont.Draw(frame, (64 - w) / 2, 33, col, names);
            else
            {
                var o = (int)(t * 14 % (w + 16));
                TinyFont.Draw(frame, 5 - o, 33, col, names);
                TinyFont.Draw(frame, 5 - o + w + 16, 33, col, names);
            }
            frame.ResetState();
            y = 41;
        }
        else
        {
            Centre(BigFont.Width, BigFont.Draw, 16, Color.White, "UPDATE");
            var what = u.Changes switch { 1 => "1 CHANGE", > 1 => $"{u.Changes} CHANGES", _ => "NEW VERSION" };
            Centre(w => TinyFont.Width(w), (d, x, yy, c, s) => TinyFont.Draw(d, x, yy, c, s), 27, col, what);
            y = 36;
        }
        if (u.GoneGames.Count > 0)
        {
            var gone = u.GoneGames.Count == 1 ? "1 GAME GONE" : $"{u.GoneGames.Count} GAMES GONE";
            Centre(w => TinyFont.Width(w), (d, x, yy, c, s) => TinyFont.Draw(d, x, yy, c, s), y, Later, gone);
        }

        // GREEN: YES  RED: LATER, as chips in the buttons' colours; YES pulses.
        const int yesW = 15, laterW = 23, gap = 4;
        var cx = (64 - yesW - gap - laterW) / 2;
        frame.Dim = 0.55f + 0.45f * (float)(0.5 + 0.5 * Math.Sin(t * 5));
        frame.B(cx, ChipY, yesW, 7, Yes);
        TinyFont.Draw(frame, cx + 2, ChipY + 1, Yes, "YES");
        frame.Dim = 1;
        frame.B(cx + yesW + gap, ChipY, laterW, 7, PixelCanvas.Scale(Later, 0.7f));
        TinyFont.Draw(frame, cx + yesW + gap + 2, ChipY + 1, PixelCanvas.Scale(Later, 0.8f), "LATER");
    }

    private void Centre(Func<string, int> width, Action<IDisplay, int, int, Color, string> draw, int y, Color c, string text) =>
        draw(frame, (64 - width(text)) / 2, y, c, text);

    private void DrawInstalling(double p)
    {
        var col = Info.Colour;
        BigFont.Draw(frame, (64 - BigFont.Width("UPDATING")) / 2, 22, Color.White, "UPDATING");
        // A row of dots filling in, then "BACK SOON" while the arcade restarts.
        for (var i = 0; i < 8; i++)
            frame.R(13 + i * 5, 33, 3, 3, i < p / InstallDelay * 8 ? col : PixelCanvas.Scale(col, 0.2f));
        if (p >= InstallDelay) TinyFont.Draw(frame, (64 - TinyFont.Width("BACK SOON")) / 2, 41, PixelCanvas.Scale(col, 0.8f), "BACK SOON");
    }

    public GameOverState State => GameOverState.None;

    private readonly record struct Spark(double X, double Y, double Vx, double Vy, double Life);
}
