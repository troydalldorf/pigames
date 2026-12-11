using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Inputs;
using Core.Scores;
using Core.Sounds;

namespace Recall;

public enum PairsMode
{
    /// <summary>Four boards of growing size; score for streaks and for few misses.</summary>
    Solo,
    /// <summary>Player 1 against a computer that forgets what it saw a while ago.</summary>
    VsComputer,
    /// <summary>Two players taking turns from either end of the box.</summary>
    Versus,
}

public enum PairsPhase
{
    Deal,
    Play,
    Clear,
    Over,
}

/// <summary>
/// Pairs: the card-matching memory game. Cards are 9x9 with pictures drawn in code (twelve shapes;
/// see <see cref="PairsArt"/>). Move the cursor and press Green to turn a card. Two the same stay
/// found; two different turn back by themselves after 0.9 s, or at once if you press Green again.
///
/// Solo plays four boards: 4x4; 5x4 with "near pairs" (the same shape in another colour, which
/// isn't a match); 6x5; and 6x5 again with drift, where every miss swaps two face-down cards
/// (they flash white). A match scores 10 times your streak; clearing a board adds a bonus for
/// few misses. Versus and VsComputer share one 6x5 board: a match means you go again, a miss
/// passes the turn, and whoever finds more pairs wins.
///
/// Runs in fixed 30-per-second steps from a clock and writes its own button lights.
/// </summary>
public sealed class PairsGame : IDuoPlayableGameElement, IOwnButtonLights, IHighScoreGame, IClockTimed
{
    private const int Pitch = 10;
    private const int CardSize = 9;
    private const float FlipSpeed = 0.2f;     // A card turns over in five steps.
    private const int MatchHold = 12;         // A match shows for 0.4 s before it's taken.
    private const int MissHold = 27;          // A miss stays up for 0.9 s unless Green turns it back sooner.
    private const int ClearSteps = 80;
    private const int OverSteps = 160;
    private const int ComputerStepEvery = 3;  // The computer's cursor moves 10 squares a second.

    private sealed record Level(int Cols, int Rows, int Near, bool Drift);

    private static readonly Level[] SoloLevels =
    {
        new(4, 4, 0, false),
        new(5, 4, 2, false),
        new(6, 5, 4, false),
        new(6, 5, 4, true),
    };

    private static readonly Level SharedLevel = new(6, 5, 3, false);

    private static readonly Color BackColor = Color.FromArgb(24, 38, 84);
    private static readonly Color BackMark = Color.FromArgb(64, 96, 168);
    private static readonly Color FaceColor = Color.FromArgb(26, 26, 32);
    private static readonly Color MissFace = Color.FromArgb(70, 12, 12);

    private sealed class Card
    {
        public int Picture;
        public bool Up;
        public bool Gone;
        public float Face;      // 0 face down, 1 face up; in between it's turning.
        public int FlashUntil;
        public int DealAt;
    }

    private readonly PairsMode mode;
    private readonly Stepper stepper;
    private readonly Random random;
    private readonly Seat[] seats = { null!, new(), new() };
    private readonly IPlayerConsole?[] consoles = new IPlayerConsole?[3];
    private readonly Particles particles = new(gravity: 0f);
    private readonly FloatingText pops = new();
    private readonly List<Ring> rings = new();
    private readonly ScreenShake shake = new();

    private Level level = SoloLevels[0];
    private int levelIndex;
    private readonly List<Card> cards = new();
    private readonly int[] cursor = new int[3];
    private readonly int[] pairs = new int[3];
    private readonly int[] bumpUntil = new int[3];
    private readonly List<int> selected = new();
    private int resolveAt;
    private bool pendingMatch;
    private int combo;
    private int step;
    private int phaseAt;
    private int lastBonus;
    private bool p2Darkened;

    // The computer: when it last saw each card (in turns), and what it's heading for.
    private readonly Dictionary<int, int> seen = new();
    private int turnCount;
    private int? aiTarget;
    private int? aiNext;
    private int aiWaitUntil;

    public PairsGame(PairsMode mode = PairsMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        this.mode = mode;
        stepper = new Stepper(clockMs);
        this.random = random ?? new Random();
        StartLevel(0);
    }

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "recall-pairs";
    public string HighScoreTitle => "RECALL PAIRS";
    public int FinalScore => mode == PairsMode.Solo ? Score : 0;

    // Read-only views, for tests and tools.
    public PairsMode Mode => mode;
    public PairsPhase Phase { get; private set; }
    public int LevelNumber => levelIndex + 1;
    public int Cols => level.Cols;
    public int Rows => level.Rows;
    public int CardCount => cards.Count;
    public int PictureAt(int i) => cards[i].Picture;
    public bool IsUp(int i) => cards[i].Up;
    public bool IsGone(int i) => cards[i].Gone;
    public int Cursor(int player) => cursor[player];
    public int Turn { get; private set; } = 1;
    public int Score { get; private set; }
    public int Misses { get; private set; }
    public int Swaps { get; private set; }
    public int Steps => step;
    public int PairsFound(int player) => pairs[player];
    public bool IsComputer(int player) => mode == PairsMode.VsComputer && player == 2;
    public bool CanAct(int player) => Phase == PairsPhase.Play && Turn == player && !IsComputer(player) && (selected.Count < 2 || !pendingMatch);
    public bool Flippable(int i) => !cards[i].Up && !cards[i].Gone && step >= cards[i].DealAt;
    /// <summary>True while two different cards are showing and Green would turn them back.</summary>
    public bool MissShowing => selected.Count == 2 && !pendingMatch;

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => PlayerInput(1, console);

    public void Handle2PInput(IPlayerConsole console)
    {
        if (mode != PairsMode.Versus)
        {
            // Nobody sits there: turn its lights off once and leave the controller alone.
            if (!p2Darkened) console.LightButtons(false, false, false, false);
            p2Darkened = true;
            return;
        }
        PlayerInput(2, new PlayerConsoleInversionDecorator(console));
    }

    private void PlayerInput(int player, IPlayerConsole console)
    {
        consoles[player] = console;
        var seat = seats[player];
        var active = CanAct(player);
        if (active) seat.Read(console);
        else seat.Idle();
        seat.Light(console, step, green: active && (MissShowing || Flippable(cursor[player])));
    }

    // ---------- Update ----------

    public void Update()
    {
        var due = stepper.Due();
        for (var i = 0; i < due; i++) Step();
    }

    private void Step()
    {
        step++;
        particles.Update();
        pops.Update();
        shake.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        foreach (var c in cards)
        {
            var target = c.Up || c.Gone ? 1f : 0f;
            c.Face = c.Face < target ? Math.Min(target, c.Face + FlipSpeed) : Math.Max(target, c.Face - FlipSpeed);
        }

        switch (Phase)
        {
            case PairsPhase.Deal:
                if (step - phaseAt >= cards.Count + 36)
                {
                    Phase = PairsPhase.Play;
                    StartTurn();
                }
                break;
            case PairsPhase.Play:
                PlayStep();
                break;
            case PairsPhase.Clear:
                if (step - phaseAt == 20 && lastBonus > 0) pops.Add($"BONUS +{lastBonus}", 32, 44, RecallColors.Gold, 50);
                if (step - phaseAt >= ClearSteps)
                {
                    if (levelIndex + 1 < SoloLevels.Length) StartLevel(levelIndex + 1);
                    else EnterOver();
                }
                break;
            case PairsPhase.Over:
                if (step - phaseAt >= OverSteps && State == GameOverState.None)
                    State = mode == PairsMode.Solo ? GameOverState.EndOfGame
                        : pairs[1] > pairs[2] ? GameOverState.Player1Wins
                        : pairs[2] > pairs[1] ? GameOverState.Player2Wins
                        : GameOverState.Draw;
                break;
        }
    }

    private void StartLevel(int index)
    {
        levelIndex = index;
        level = mode == PairsMode.Solo ? SoloLevels[index] : SharedLevel;
        var count = level.Cols * level.Rows / 2;
        var shapes = Enumerable.Range(0, PairsArt.Shapes).OrderBy(_ => random.Next()).Take(count - level.Near).ToList();
        var pictures = shapes.Concat(shapes.Take(level.Near).Select(s => s + PairsArt.Shapes)).ToList();
        var deck = pictures.Concat(pictures).OrderBy(_ => random.Next()).ToList();
        cards.Clear();
        for (var i = 0; i < deck.Count; i++)
            cards.Add(new Card { Picture = deck[i], DealAt = step + 4 + i });
        selected.Clear();
        seen.Clear();
        resolveAt = 0;
        combo = 0;
        Misses = 0;
        aiTarget = aiNext = null;
        cursor[1] = cursor[2] = 0;
        cursor[2] = cards.Count - 1;
        Phase = PairsPhase.Deal;
        phaseAt = step;
    }

    private void StartTurn()
    {
        seats[Turn].Idle();
        aiTarget = aiNext = null;
        aiWaitUntil = step + 15;
    }

    private void PlayStep()
    {
        if (resolveAt > 0 && step >= resolveAt) Resolve();
        if (Phase != PairsPhase.Play) return;
        if (IsComputer(Turn))
        {
            ComputerStep();
            return;
        }

        var seat = seats[Turn];
        var (dx, dy) = seat.Move();
        if (dx != 0 || dy != 0) MoveCursor(Turn, dx, dy);
        if ((seat.TakePresses() & Buttons.Green) == 0) return;
        if (MissShowing) Resolve();
        else TryFlip(cursor[Turn]);
    }

    private void MoveCursor(int player, int dx, int dy)
    {
        var x = Math.Clamp(cursor[player] % level.Cols + dx, 0, level.Cols - 1);
        var y = Math.Clamp(cursor[player] / level.Cols + dy, 0, level.Rows - 1);
        if (y * level.Cols + x != cursor[player] && !IsComputer(player)) Sfx.Play(Sfx.Tick, 0.5f);
        cursor[player] = y * level.Cols + x;
    }

    private void TryFlip(int i)
    {
        if (selected.Count >= 2) return;
        if (!Flippable(i))
        {
            bumpUntil[Turn] = step + 8;
            Sfx.Play(Sfx.Error, 0.5f);
            shake.Start(3, 1, sidewaysOnly: true);
            return;
        }
        cards[i].Up = true;
        Sfx.PlayVaried(Sfx.Card);
        selected.Add(i);
        seen[i] = turnCount;
        if (selected.Count < 2) return;
        pendingMatch = cards[selected[0]].Picture == cards[selected[1]].Picture;
        resolveAt = step + (pendingMatch ? MatchHold : MissHold);
    }

    private void Resolve()
    {
        var a = selected[0];
        var b = selected[1];
        selected.Clear();
        resolveAt = 0;
        if (pendingMatch)
        {
            combo++;
            pairs[Turn]++;
            Sfx.Play(Sfx.Match, 1, Math.Min(1.5f, 1 + 0.06f * (combo - 1)));
            foreach (var i in new[] { a, b })
            {
                cards[i].Gone = true;
                seen.Remove(i);
                var (x, y) = CardXY(i);
                var color = PairsArt.ColorOf(cards[i].Picture);
                particles.Burst(x, y, CardSize, CardSize, color, 12);
                if (mode != PairsMode.Solo)
                    particles.Fling(x + 4, y + 4, 32, Turn == 1 ? 60 : 3, color, 4, spread: 3);
            }
            var (cx, cy) = CardXY(b);
            if (mode == PairsMode.Solo)
            {
                var points = 10 * combo;
                Score += points;
                pops.Add($"+{points}", cx + 4, Math.Max(1, cy - 2), combo >= 3 ? RecallColors.Gold : Color.White);
            }
            if (combo >= 2) rings.Add(new Ring(cx + 4.5f, cy + 4.5f, 1.2f, 10 + 2 * combo) { Color = RecallColors.Player(Turn), AltColor = RecallColors.Gold });

            if (cards.All(c => c.Gone))
            {
                if (mode == PairsMode.Solo)
                {
                    Sfx.Play(Sfx.LevelUp);
                    lastBonus = Math.Max(0, cards.Count - Misses) * 5 * LevelNumber;
                    Score += lastBonus;
                    Phase = PairsPhase.Clear;
                    phaseAt = step;
                    for (var i = 0; i < cards.Count; i++)
                    {
                        var (x, y) = CardXY(i);
                        particles.Burst(x, y, CardSize, CardSize, PairsArt.ColorOf(cards[i].Picture), 3);
                    }
                }
                else EnterOver();
                return;
            }
            StartTurn();   // A match: same player again.
        }
        else
        {
            cards[a].Up = cards[b].Up = false;
            Sfx.Play(Sfx.Miss, 0.7f);
            combo = 0;
            Misses++;
            if (level.Drift) Drift();
            if (mode != PairsMode.Solo) Turn = 3 - Turn;
            turnCount++;
            StartTurn();
        }
    }

    // Drift: two face-down cards with different pictures swap places.
    private void Drift()
    {
        var down = Enumerable.Range(0, cards.Count).Where(i => !cards[i].Up && !cards[i].Gone).OrderBy(_ => random.Next()).ToList();
        if (down.Count < 2) return;
        var p = down[0];
        var q = down.Skip(1).FirstOrDefault(i => cards[i].Picture != cards[p].Picture, -1);
        if (q < 0) return;
        (cards[p].Picture, cards[q].Picture) = (cards[q].Picture, cards[p].Picture);
        cards[p].FlashUntil = cards[q].FlashUntil = step + 10;
        Swaps++;
    }

    private void EnterOver()
    {
        Phase = PairsPhase.Over;
        phaseAt = step;
        rings.Add(new Ring(32, 32, 1.4f, 40) { Color = RecallColors.Gold, AltColor = RecallColors.P1 });
    }

    // ---------- The computer ----------

    // Recent sightings are remembered well; older ones less, down to one time in three.
    private bool Recalls(int seenAtTurn) =>
        random.NextDouble() < Math.Clamp(0.95 - 0.07 * (turnCount - seenAtTurn), 0.3, 0.95);

    private void ComputerStep()
    {
        if (resolveAt > 0 || selected.Count >= 2 || step < aiWaitUntil) return;
        aiTarget ??= ComputerChoose();
        if ((step - aiWaitUntil) % ComputerStepEvery != 0) return;
        var target = aiTarget.Value;
        int cx = cursor[2] % level.Cols, cy = cursor[2] / level.Cols;
        int tx = target % level.Cols, ty = target / level.Cols;
        if (cx != tx) MoveCursor(2, Math.Sign(tx - cx), 0);
        else if (cy != ty) MoveCursor(2, 0, Math.Sign(ty - cy));
        else
        {
            TryFlip(target);
            aiTarget = null;
            aiWaitUntil = step + 10;
        }
    }

    private int ComputerChoose()
    {
        var down = Enumerable.Range(0, cards.Count).Where(Flippable).ToList();
        var unseen = down.Where(i => !seen.ContainsKey(i)).ToList();
        var recalled = down.Where(i => seen.TryGetValue(i, out var t) && Recalls(t)).ToList();
        int Any(List<int> pool) => pool[random.Next(pool.Count)];

        if (selected.Count == 0)
        {
            var pair = recalled.GroupBy(i => cards[i].Picture).FirstOrDefault(g => g.Count() >= 2);
            if (pair != null)
            {
                aiNext = pair.ElementAt(1);
                return pair.First();
            }
            return unseen.Count > 0 ? Any(unseen) : Any(down);
        }

        var first = cards[selected[0]].Picture;
        if (aiNext is { } next && Flippable(next) && cards[next].Picture == first)
        {
            aiNext = null;
            return next;
        }
        var match = recalled.Where(i => cards[i].Picture == first).ToList();
        if (match.Count > 0) return match[0];
        return unseen.Count > 0 ? Any(unseen) : Any(down);
    }

    // ---------- Drawing ----------

    private int OriginX => (64 - (level.Cols * Pitch - 1)) / 2;
    private int OriginY => 7 + (49 - (level.Rows * Pitch - 1)) / 2;
    private (int X, int Y) CardXY(int i) => (OriginX + i % level.Cols * Pitch, OriginY + i / level.Cols * Pitch);

    public void Draw(IDisplay display)
    {
        var d = new OffsetDisplay(display);
        shake.Apply(d);
        var rotated = new RotatedDisplay(display);

        if (mode == PairsMode.Solo) DrawSoloHud(display);
        else
        {
            DrawStrip(display, 1, 58);
            // Nobody sits opposite the computer, so its strip faces player 1.
            if (mode == PairsMode.VsComputer) DrawStrip(display, 2, 1);
            else DrawStrip(rotated, 2, 58);
        }

        for (var i = 0; i < cards.Count; i++) DrawCard(d, i);
        DrawCursor(d);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        pops.Draw(display);

        if (Phase == PairsPhase.Deal && step - phaseAt >= 6)
        {
            DrawBanner(display, 1);
            if (mode == PairsMode.Versus) DrawBanner(rotated, 2);
        }
        if (Phase == PairsPhase.Over && step - phaseAt >= 20)
        {
            DrawResult(display, 1);
            if (mode == PairsMode.Versus) DrawResult(rotated, 2);
        }
    }

    private void DrawSoloHud(IDisplay display)
    {
        TinyFont.Draw(display, 1, 1, Color.FromArgb(122, 138, 168), $"LV{LevelNumber}");
        var s = Score.ToString();
        TinyFont.Draw(display, 63 - TinyFont.Width(s), 1, Color.White, s);
        if (combo >= 2 && Phase == PairsPhase.Play)
            TinyFont.DrawCentered(display, 32, 1, step / 4 % 2 == 0 ? RecallColors.Gold : Color.FromArgb(160, 110, 0), $"X{combo}");
    }

    private void DrawStrip(IDisplay display, int player, int y)
    {
        var active = Phase == PairsPhase.Play && Turn == player;
        var color = active ? RecallColors.Player(player) : RecallColors.Grey;
        var label = IsComputer(player) ? "CPU" : mode == PairsMode.VsComputer ? "YOU" : $"P{player}";
        TinyFont.Draw(display, 2, y, color, label);
        var n = pairs[player].ToString();
        TinyFont.Draw(display, 62 - TinyFont.Width(n), y, color, n);
        if (active && step / 10 % 3 != 0) TinyFont.DrawCentered(display, 32, y, color, IsComputer(player) ? "THINKING" : "TURN");
    }

    private void DrawCard(IDisplay d, int i)
    {
        var c = cards[i];
        if (step < c.DealAt) return;
        var (x, y) = CardXY(i);
        if (step < c.DealAt + 2)
        {
            Gfx.Fill(d, x, y, CardSize, CardSize, Color.White);
            return;
        }
        var w = Math.Max(1, (int)Math.Round(CardSize * Math.Abs(Math.Cos(Math.PI * c.Face))));
        var x0 = x + (CardSize - w) / 2;
        if (c.Face > 0.5f)
        {
            if (w < CardSize)
            {
                Gfx.Fill(d, x0, y, w, CardSize, RecallColors.Dim(PairsArt.ColorOf(c.Picture), c.Gone ? 0.3f : 0.6f));
                return;
            }
            if (c.Gone)
            {
                PairsArt.DrawPicture(d, x + 1, y + 1, c.Picture, 0.28f);
                return;
            }
            var miss = MissShowing && selected.Contains(i) && resolveAt - step < 18;
            Gfx.Fill(d, x, y, CardSize, CardSize, miss ? MissFace : FaceColor);
            PairsArt.DrawPicture(d, x + 1, y + 1, c.Picture);
        }
        else
        {
            var white = step < c.FlashUntil;
            Gfx.Fill(d, x0, y, w, CardSize, white ? Color.White : BackColor);
            if (w >= 7 && !white)
            {
                d.SetPixel(x + 4, y + 3, BackMark);
                d.SetPixel(x + 3, y + 4, BackMark);
                d.SetPixel(x + 5, y + 4, BackMark);
                d.SetPixel(x + 4, y + 5, BackMark);
            }
        }
    }

    private void DrawCursor(IDisplay d)
    {
        if (Phase != PairsPhase.Play) return;
        var player = Turn;
        var (x, y) = CardXY(cursor[player]);
        Color color;
        if (step < bumpUntil[player]) color = RecallColors.Bad;
        else if (IsComputer(player)) color = RecallColors.P2;
        else
        {
            var bright = mode == PairsMode.Solo ? Color.White : RecallColors.Player(player);
            color = step / 8 % 3 == 2 ? RecallColors.Dim(bright, 0.45f) : bright;
        }
        Gfx.Box(d, x - 1, y - 1, CardSize + 2, CardSize + 2, color);
    }

    // Shown while a board is dealt, on the near side of the middle for each player.
    private void DrawBanner(IDisplay d, int player)
    {
        string top, bottom;
        if (mode == PairsMode.Solo)
        {
            top = $"LEVEL {LevelNumber}";
            bottom = level.Drift ? "MISS SHUFFLES" : level.Near > 0 ? "WATCH COLOURS" : $"{cards.Count / 2} PAIRS";
        }
        else
        {
            top = "FIND THE MOST";
            bottom = Turn == player ? "YOU START" : IsComputer(Turn) ? "CPU STARTS" : "THEY START";
        }
        var w = Math.Max(TinyFont.Width(top), TinyFont.Width(bottom)) + 6;
        var y = mode == PairsMode.Solo ? 24 : 34;
        Gfx.Panel(d, 32 - w / 2, y, w, 15, RecallColors.Player(player));
        TinyFont.DrawCentered(d, 32, y + 2, RecallColors.Gold, top);
        TinyFont.DrawCentered(d, 32, y + 8, Color.White, bottom);
    }

    private void DrawResult(IDisplay d, int player)
    {
        string top;
        string bottom;
        if (mode == PairsMode.Solo)
        {
            top = "ALL CLEAR";
            bottom = Score.ToString();
        }
        else
        {
            var mine = pairs[player];
            var theirs = pairs[3 - player];
            top = mine > theirs ? "YOU WIN" : mine < theirs ? (IsComputer(3 - player) ? "CPU WINS" : "THEY WIN") : "DRAW";
            bottom = $"{mine} - {theirs}";
        }
        var y = mode == PairsMode.Versus ? 34 : 24;
        Gfx.Panel(d, 8, y, 48, 15, RecallColors.Gold);
        TinyFont.DrawCentered(d, 32, y + 2, Color.White, top);
        TinyFont.DrawCentered(d, 32, y + 8, RecallColors.Gold, bottom);
    }
}
