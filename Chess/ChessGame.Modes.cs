using System.Drawing;
using Chess.Rules;
using Core;
using Core.Effects;
using Core.Sounds;

namespace Chess;

public partial class ChessGame
{
    // ---------- Shared: picking a piece up and putting it down ----------

    private List<Move>? legalCache;
    private ulong legalHash;
    private int legalPly = -1;

    /// <summary>The legal moves for the side to move, worked out once per position.</summary>
    private List<Move> Legal()
    {
        if (legalCache == null || legalHash != pos.Hash || legalPly != pos.Ply)
        {
            legalCache = pos.LegalMoves();
            legalHash = pos.Hash;
            legalPly = pos.Ply;
        }
        return legalCache;
    }

    /// <summary>Green with turns (Classic and Mate Rush): pick up one of your pieces, or put the held one down.</summary>
    private void PickOrPlace(Seat seat, List<Move> legal, Action<Move> commit, bool choosePromotion)
    {
        var c = seat.Cursor;
        if (seat.Held == c)
        {
            seat.Held = null;
            Sfx.Play(Sfx.Back, 0.8f);
            return;
        }
        if (seat.Held != null)
        {
            var options = legal.Where(m => m.From == seat.Held && m.To == c).ToList();
            if (options.Count == 1)
            {
                seat.Held = null;
                commit(options[0]);
                return;
            }
            if (options.Count > 1)
            {
                if (choosePromotion)
                {
                    seat.Promotion = PromotionChoices(options);
                    seat.PromotionIndex = 0;
                    seat.HeldDx = 0;
                }
                else
                {
                    seat.Held = null;
                    commit(options.First(m => m.Promo == P.Queen));
                }
                return;
            }
        }
        if (legal.Any(m => m.From == c))
        {
            seat.Held = c;
            Sfx.Play(Sfx.Click);
            return;
        }
        Bump(seat);
    }

    /// <summary>Whether Green would do something where the cursor is (it lights up).</summary>
    private bool GreenWouldAct(Seat seat)
    {
        var c = seat.Cursor;
        if (IsRush)
        {
            if (rushOver) return false;
            var colour = ColourOf(seat.Player);
            if (seat.Held is { } h && (h == c || RushMoves(colour, h).Any(m => m.To == c))) return true;
            var piece = pos.Board[c];
            return piece != 0 && P.ColourOf(piece) == colour && Ready(c) && RushMoves(colour, c).Count > 0;
        }
        if (step < busyUntil) return false;
        if (Mode == ChessMode.MateRush && mateStage != MateStage.Solving) return false;
        if (ColourOf(seat.Player) != pos.Side) return false;
        var legal = Legal();
        if (seat.Held is { } held && (held == c || legal.Any(m => m.From == held && m.To == c))) return true;
        return legal.Any(m => m.From == c);
    }

    // ---------- Classic ----------

    private ChessAi? classicAi;
    private Task<Move?>? thinking;
    private int thinkingSince;
    private Move? aiMove;
    private int aiStage;
    private int aiNextStep;
    private Outcome outcome = Outcome.None;

    /// <summary>True while the computer is still working out its move (tests wait for it).</summary>
    public bool ComputerThinking => thinking is { IsCompleted: false };

    public Outcome ClassicOutcome => outcome;

    private void ClassicStep()
    {
        if (step < busyUntil) return;
        if (outcome != Outcome.None)
        {
            var mover = pos.Side ^ 1;   // Whoever moved last.
            if (outcome == Outcome.Checkmate) StartFinale(mover + 1, "CHECKMATE");
            else StartFinale(0, outcome switch
            {
                Outcome.Stalemate => "STALEMATE",
                Outcome.FiftyMoves => "50 MOVES",
                Outcome.Repetition => "REPETITION",
                _ => "NO MATERIAL",
            });
            return;
        }
        var player = pos.Side + 1;
        if (IsComputer(player)) ClassicComputer();
        else ClassicHuman(seats[player]);
    }

    private void ClassicHuman(Seat seat)
    {
        if (seat.Promotion != null)
        {
            PromotionStep(seat, CommitClassic);
            return;
        }
        MoveCursor(seat);
        seat.PendingBlue = false;   // Blue is held down for the threat map; a press does nothing else.
        if (seat.PendingRed)
        {
            seat.PendingRed = false;
            if (Mode == ChessMode.Classic1P) Undo(seat);
            else
            {
                if (seat.Held != null) Sfx.Play(Sfx.Back, 0.8f);
                seat.Held = null;
            }
        }
        if (seat.PendingGreen)
        {
            seat.PendingGreen = false;
            PickOrPlace(seat, Legal(), CommitClassic, choosePromotion: true);
        }
    }

    private void CommitClassic(Move m)
    {
        foreach (var seat in seats.Skip(1)) seat.Held = null;
        Animate(m);
        outcome = pos.Status();
    }

    // Red, against the computer: take back your last move and its reply.
    private void Undo(Seat seat)
    {
        if (pos.Ply < 2)
        {
            Bump(seat);
            return;
        }
        var from = pos.LastMove!.Value.From;
        pos.Unmake();
        pos.Unmake();
        foreach (var s in seats.Skip(1)) s.Captured.RemoveAll(c => c.Ply > pos.Ply);
        seat.Held = null;
        Sfx.Play(Sfx.Back);
        Sparkle(from, Ice, 6);
        Pop(1, seat.Cursor, "UNDO", Gold);
    }

    // The computer thinks in the background, then walks its cursor to the piece, picks it up,
    // and carries it to its square, so the player can follow what it's doing.
    private void ClassicComputer()
    {
        var seat = seats[2];
        if (aiMove == null)
        {
            if (thinking == null)
            {
                thinkingSince = step;
                var snapshot = pos.Clone();
                var ai = classicAi!;
                thinking = Task.Run(() => ai.Choose(snapshot));
            }
            if (!thinking.IsCompleted || step - thinkingSince < 15) return;
            aiMove = thinking.Result;
            thinking = null;
            aiStage = 0;
            aiNextStep = step + 3;
            if (aiMove == null) return;
        }
        if (step < aiNextStep) return;
        var move = aiMove.Value;
        var target = aiStage == 0 ? move.From : move.To;
        if (seat.Cursor != target)
        {
            var x = Sq.X(seat.Cursor) + Math.Sign(Sq.X(target) - Sq.X(seat.Cursor));
            var y = Sq.Y(seat.Cursor) + Math.Sign(Sq.Y(target) - Sq.Y(seat.Cursor));
            seat.Cursor = Sq.At(x, y);
            aiNextStep = step + 2;
            return;
        }
        if (aiStage == 0)
        {
            seat.Held = move.From;
            aiStage = 1;
            aiNextStep = step + 6;
            return;
        }
        aiMove = null;
        CommitClassic(move);
    }

    // ---------- Rush ----------

    public const int CooldownSteps = 75;           // 2.5 s.
    public const int CalmSteps = 45 * StepsPerSecond; // Without a capture for this long, cooldowns halve.
    private const int TelegraphSteps = 12;

    private readonly int[] readyAt = new int[64];
    private int lastCaptureStep;
    private bool speedUp;
    private bool rushOver;
    private int rushWinner;
    private Move? cpuPlan;
    private int cpuPlanAt;
    private int cpuNext;

    public bool SpeedUp => speedUp;
    public bool Ready(int square) => step >= readyAt[square];
    public int Cooldown => speedUp ? CooldownSteps / 2 : CooldownSteps;
    /// <summary>The computer's next move in Rush, glowing on the board before it happens.</summary>
    public Move? Telegraphed => cpuPlan;

    private void StartRush()
    {
        lastCaptureStep = step;
        cpuNext = step + 20;
        Banner("GO", Gold, 18);
    }

    private readonly List<Move> rushBuffer = new(64);

    /// <summary>Rush moves for a colour: no castling, no en passant, no check, and pawns always become queens.</summary>
    private List<Move> RushMoves(int colour, int? from = null)
    {
        rushBuffer.Clear();
        pos.Generate(rushBuffer, colour, special: false);
        return rushBuffer.Where(m => (from == null || m.From == from) && (m.Promo == 0 || m.Promo == P.Queen)).ToList();
    }

    private void RushStep()
    {
        if (rushOver)
        {
            if (step >= busyUntil) StartFinale(rushWinner, rushWinner == 0 ? "KINGS ONLY" : "KING TAKEN");
            return;
        }
        if (!speedUp && step - lastCaptureStep >= CalmSteps)
        {
            speedUp = true;
            Banner("SPEED UP", Red, 45);
            flash.Start(4, Color.FromArgb(50, 8, 4));
            for (var s = 0; s < 64; s++) readyAt[s] = Math.Min(readyAt[s], step + Cooldown);
        }
        for (var player = 1; player <= 2; player++)
            if (!IsComputer(player) && (player == 1 || Mode == ChessMode.Rush2P) && !rushOver)
                RushHuman(seats[player]);
        if (Mode == ChessMode.Rush1P && !rushOver) RushComputer();
    }

    private void RushHuman(Seat seat)
    {
        var colour = ColourOf(seat.Player);
        // Whatever you were holding was taken from under you.
        if (seat.Held is { } h && (pos.Board[h] == 0 || P.ColourOf(pos.Board[h]) != colour)) seat.Held = null;
        MoveCursor(seat);
        if (seat.PendingRed)
        {
            seat.PendingRed = false;
            if (seat.Held != null) Sfx.Play(Sfx.Back, 0.8f);
            seat.Held = null;
        }
        if (seat.PendingBlue)
        {
            seat.PendingBlue = false;
            JumpToReady(seat);
        }
        if (!seat.PendingGreen) return;
        seat.PendingGreen = false;

        var c = seat.Cursor;
        if (seat.Held == c)
        {
            seat.Held = null;
            Sfx.Play(Sfx.Back, 0.8f);
            return;
        }
        if (seat.Held is { } held)
        {
            var moves = RushMoves(colour, held).Where(m => m.To == c).ToList();
            if (moves.Count > 0)
            {
                seat.Held = null;
                RushCommit(moves[0], seat.Player);
                return;
            }
        }
        var piece = pos.Board[c];
        if (piece != 0 && P.ColourOf(piece) == colour && Ready(c) && RushMoves(colour, c).Count > 0)
        {
            seat.Held = c;
            Sfx.Play(Sfx.Click);
            return;
        }
        Bump(seat);
    }

    // Blue: the cursor jumps to your next piece that is ready to move, in reading order as you see the board.
    private void JumpToReady(Seat seat)
    {
        var colour = ColourOf(seat.Player);
        var mine = Enumerable.Range(0, 64)
            .Where(s => pos.Board[s] != 0 && P.ColourOf(pos.Board[s]) == colour && Ready(s) && RushMoves(colour, s).Count > 0)
            .OrderBy(s => seat.Player == 1 ? s : 63 - s).ToList();
        if (mine.Count == 0) return;
        int Order(int s) => seat.Player == 1 ? s : 63 - s;
        seat.Cursor = mine.FirstOrDefault(s => Order(s) > Order(seat.Cursor), mine[0]);
    }

    private void RushCommit(Move m, int player)
    {
        var captured = pos.Board[m.To];
        Animate(m);
        readyAt[m.From] = 0;
        readyAt[m.To] = step + SlideSteps + Cooldown;
        if (captured == 0) return;
        lastCaptureStep = step;
        if (P.Type(captured) == P.King)
        {
            rushOver = true;
            rushWinner = player;
        }
        else if (pos.Board.All(p => p == 0 || P.Type(p) == P.King))
        {
            rushOver = true;
            rushWinner = 0;
        }
        foreach (var seat in seats.Skip(1))
            if (seat.Held == m.To) seat.Held = null;
    }

    // The computer in Rush plays by reflex: every so often it scores each move of its ready
    // pieces (take things, don't hang things, run from threats, push pawns), shows its choice
    // for a moment, then moves. Stronger levels react sooner and look at threats that are coming.
    private void RushComputer()
    {
        if (cpuPlan is { } plan)
        {
            if (step < cpuPlanAt) return;
            cpuPlan = null;
            var piece = pos.Board[plan.From];
            if (piece != 0 && P.ColourOf(piece) == P.Black && Ready(plan.From) && RushMoves(P.Black, plan.From).Contains(plan))
                RushCommit(plan, 2);
            cpuNext = step + ThinkDelay();
            return;
        }
        if (step < cpuNext) return;
        var choice = RushChoose();
        if (choice == null)
        {
            cpuNext = step + 6;
            return;
        }
        cpuPlan = choice;
        cpuPlanAt = step + TelegraphSteps;
    }

    private int ThinkDelay() => Strength switch
    {
        Strength.Easy => random.Next(36, 55),
        Strength.Normal => random.Next(22, 37),
        _ => random.Next(12, 23),
    };

    private static int RushValue(int type) => type switch { P.Pawn => 1, P.Knight or P.Bishop => 3, P.Rook => 5, P.Queen => 9, P.King => 100, _ => 0 };

    private Move? RushChoose()
    {
        var (soon, noise, lookAhead) = Strength switch
        {
            Strength.Easy => (0, 4.0, 0.0),
            Strength.Normal => (18, 2.0, 1.0),
            _ => (30, 0.8, 2.0),
        };
        Move? best = null;
        var bestScore = double.MinValue;
        foreach (var m in RushMoves(P.Black))
        {
            if (!Ready(m.From)) continue;
            var me = P.Type(pos.Board[m.From]);
            var target = pos.Board[m.To];
            double score = 0;
            if (target != 0) score += P.Type(target) == P.King ? 1000 : RushValue(P.Type(target)) * 10;
            var threatened = AttackedSoon(m.From, P.White, soon);
            pos.Make(m);
            var after = P.Type(pos.Board[m.To]);
            if (AttackedSoon(m.To, P.White, soon)) score -= RushValue(after) * 9;
            else if (threatened) score += RushValue(me) * 7;     // Running from danger to safety.
            if (lookAhead > 0)
            {
                // What this piece would threaten from its new square.
                var threat = 0;
                rushBuffer.Clear();
                pos.Generate(rushBuffer, P.Black, capturesOnly: true, special: false);
                foreach (var t in rushBuffer)
                    if (t.From == m.To) threat = Math.Max(threat, P.Type(pos.Board[t.To]) == P.King ? 30 : RushValue(P.Type(pos.Board[t.To])));
                score += threat * lookAhead;
            }
            pos.Unmake();
            if (me == P.Pawn) score += 0.6 + (after == P.Queen ? 80 : 0);
            if (me == P.King && target == 0 && !threatened) score -= 2;
            score += random.NextDouble() * noise;
            if (score > bestScore)
            {
                bestScore = score;
                best = m;
            }
        }
        return best;
    }

    private readonly List<Move> attackBuffer = new(64);

    /// <summary>True if a piece of <paramref name="by"/> could take on the square within <paramref name="within"/> steps.</summary>
    private bool AttackedSoon(int square, int by, int within)
    {
        attackBuffer.Clear();
        pos.Generate(attackBuffer, by, capturesOnly: true, special: false);
        foreach (var m in attackBuffer)
            if (m.To == square && readyAt[m.From] <= step + within) return true;
        return false;
    }

    // ---------- Mate Rush ----------

    public const int MateStartSteps = 90 * StepsPerSecond;
    public const int MateBonusSteps = 8 * StepsPerSecond;
    public const int MatePenaltySteps = 10 * StepsPerSecond;
    public const int MateSkipSteps = 5 * StepsPerSecond;

    internal enum MateStage { Showing, Solving, Reply, Wrong, Solved }

    private MateStage mateStage;
    private int mateUntil;
    private int timeLeft;
    private int solIndex;
    private Puzzle? puzzle;
    private readonly HashSet<string> usedPuzzles = new();

    public int TimeLeft => timeLeft;
    public int Score { get; private set; }
    public int Solved { get; private set; }
    public int Missed { get; private set; }
    public int Skipped { get; private set; }
    public Puzzle? CurrentPuzzle => puzzle;
    public bool Solving => phase == Phase.Play && mateStage == MateStage.Solving && step >= busyUntil;
    /// <summary>The solution's next move for the player, for tests.</summary>
    public string? ExpectedMove => puzzle != null && solIndex < puzzle.Moves.Length ? puzzle.Moves[solIndex] : null;

    private void StartMateRush()
    {
        timeLeft = MateStartSteps;
        NextPuzzle();
    }

    private void NextPuzzle()
    {
        puzzle = PickPuzzle();
        usedPuzzles.Add(puzzle.Id);
        pos.Load(puzzle.Setup);
        slides.Clear();
        var seat = seats[1];
        seat.Held = null;
        seat.Promotion = null;
        solIndex = 0;
        mateStage = MateStage.Showing;
        mateUntil = step + 30;
        Banner(puzzle.Title, Gold, 30, both: false);
    }

    // Mates in one to start; after ten solves, mates in two and tactics in turn. Within a tier
    // the puzzles get harder as the score climbs.
    private Puzzle PickPuzzle()
    {
        var tier = Solved < 10 ? 1 : Solved % 2 == 0 ? 2 : 3;
        var list = Puzzles.All.Where(p => p.Tier == tier).OrderBy(p => p.Rating).ToList();
        var progress = tier == 1 ? Solved / 10.0 : Math.Min(1.0, (Solved - 10) / 30.0);
        var centre = (int)(progress * (list.Count - 1));
        var spread = Math.Max(4, list.Count / 6);
        for (var tries = 0; tries < 200; tries++)
        {
            var i = Math.Clamp(centre + random.Next(-spread, spread + 1), 0, list.Count - 1);
            if (!usedPuzzles.Contains(list[i].Id)) return list[i];
        }
        return list.FirstOrDefault(p => !usedPuzzles.Contains(p.Id)) ?? list[random.Next(list.Count)];
    }

    private void MateStep()
    {
        switch (mateStage)
        {
            case MateStage.Showing:
                if (step < mateUntil) return;
                // The opponent's move that sets up the puzzle glides in.
                Animate(pos.ParseUci(puzzle!.Moves[0]) ?? throw new InvalidOperationException($"Puzzle {puzzle.Id}: bad first move"));
                solIndex = 1;
                mateStage = MateStage.Solving;
                return;
            case MateStage.Reply:
                if (step < mateUntil) return;
                Animate(pos.ParseUci(puzzle!.Moves[solIndex]) ?? throw new InvalidOperationException($"Puzzle {puzzle.Id}: bad reply"));
                solIndex++;
                mateStage = MateStage.Solving;
                return;
            case MateStage.Solved:
                if (step >= mateUntil) NextPuzzle();
                return;
            case MateStage.Wrong:
                Tick();
                if (step < mateUntil) return;
                // The wrong move goes back where it came from.
                var undone = pos.LastMove!.Value;
                var piece = pos.Board[undone.To];
                pos.Unmake();
                slides.Add(new Slide(piece, undone.To, undone.From, step, 0, -1, false));
                busyUntil = step + SlideSteps + 1;
                mateStage = MateStage.Solving;
                return;
            case MateStage.Solving:
                if (step < busyUntil) return;
                if (!Tick()) return;
                MateHuman(seats[1]);
                return;
        }
    }

    /// <summary>Runs the clock down a step; false (and the run ends) when it reaches zero.</summary>
    private bool Tick()
    {
        timeLeft--;
        if (timeLeft > 0) return true;
        timeLeft = 0;
        StartFinale(-1, "TIME UP");
        return false;
    }

    private void MateHuman(Seat seat)
    {
        MoveCursor(seat);
        if (seat.PendingRed)
        {
            seat.PendingRed = false;
            if (seat.Held != null) Sfx.Play(Sfx.Back, 0.8f);
            seat.Held = null;
        }
        if (seat.PendingBlue)
        {
            seat.PendingBlue = false;
            Skipped++;
            Sfx.Play(Sfx.Swish);
            timeLeft = Math.Max(1, timeLeft - MateSkipSteps);
            Pop(1, seat.Cursor, "-5", Red);
            NextPuzzle();
            return;
        }
        if (!seat.PendingGreen) return;
        seat.PendingGreen = false;
        PickOrPlace(seat, Legal(), CommitMate, choosePromotion: false);
    }

    private void CommitMate(Move m)
    {
        var expected = puzzle!.Moves[solIndex];
        // Promotions follow the solution when it's the same pawn move (it may want a knight).
        if (m.Promo != 0 && m.Uci[..4] == expected[..4]) m = pos.ParseUci(expected) ?? m;
        Animate(m);
        var mate = pos.Status() == Outcome.Checkmate;
        if (m.Uci == expected || mate)
        {
            if (mate || solIndex + 1 >= puzzle.Moves.Length)
            {
                var points = puzzle.Tier == 1 ? 100 : 250;
                Score += points;
                Solved++;
                timeLeft += MateBonusSteps;
                Pop(1, m.To, "+" + points, Lime);
                Sfx.Play(Sfx.Score);
                Banner(mate ? "MATE" : "SOLVED", Lime, 36, "+8 SEC", both: false);
                flash.Start(3, Color.FromArgb(10, 40, 14));
                var king = pos.KingSq[P.Black];
                if (mate && king >= 0) Sparkle(king, Ice, 16);
                mateStage = MateStage.Solved;
                mateUntil = step + 40;
            }
            else
            {
                solIndex++;
                mateStage = MateStage.Reply;
                mateUntil = step + SlideSteps + 10;
            }
            return;
        }
        Missed++;
        timeLeft = Math.Max(1, timeLeft - MatePenaltySteps);
        Pop(1, m.To, "-10", Red);
        Sfx.Play(Sfx.Miss);
        Bump(seats[1]);
        flash.Start(3, Color.FromArgb(40, 6, 4));
        mateStage = MateStage.Wrong;
        mateUntil = step + SlideSteps + 16;
    }

    // ---------- The end ----------

    private const int FinaleSteps = 190;
    private const int DissolveAt = 40;
    private int finaleWinner;   // 1 or 2, 0 for a draw, -1 for the end of a Mate Rush run.
    private string finaleTitle = "";

    public int Winner => finaleWinner;
    public string FinaleTitle => finaleTitle;

    private void StartFinale(int winner, string title)
    {
        phase = Phase.Finale;
        phaseAt = step;
        finaleWinner = winner;
        finaleTitle = title;
        foreach (var seat in seats.Skip(1))
        {
            seat.Held = null;
            seat.Promotion = null;
        }
        if (winner <= 0) return;
        // The loser's king topples, then the rest of their army breaks up, nearest the king first.
        var loser = ColourOf(3 - winner);
        var king = pos.KingSq[loser];
        var kx = king >= 0 ? Sq.X(king) : 3;
        var ky = king >= 0 ? Sq.Y(king) : loser == P.White ? 7 : 0;
        var cells = new List<(int, int)>();
        for (var s = 0; s < 64; s++)
            if (pos.Board[s] != 0 && P.ColourOf(pos.Board[s]) == loser && s != king) cells.Add((Sq.X(s), Sq.Y(s)));
        var colour = ColorFx.Dim(loser == P.White ? Gold : Ice, 0.7f);
        dissolve.Start(cells, (x, y) => Math.Max(Math.Abs(x - kx), Math.Abs(y - ky)),
            (x, y) => particles.Shatter(Origin + 1 + x * Pitch, Origin + 1 + y * Pitch, 5, 6, colour),
            delay: DissolveAt, stepsPerWave: 5);
        flash.Start(4, ColorFx.Dim(PlayerColors[winner], 0.2f));
        if (king >= 0) Sparkle(king, Red, 12);
    }

    private void FinaleStep()
    {
        dissolve.Update();
        var since = step - phaseAt;
        if (finaleWinner > 0 && since % 5 == 0)
        {
            var colour = ColourOf(finaleWinner);
            var mine = Enumerable.Range(0, 64).Where(s => pos.Board[s] != 0 && P.ColourOf(pos.Board[s]) == colour).ToList();
            if (mine.Count > 0) Sparkle(mine[random.Next(mine.Count)], PlayerColors[finaleWinner], 2);
        }
        if (since < FinaleSteps || State != GameOverState.None) return;
        State = finaleWinner switch
        {
            1 => GameOverState.Player1Wins,
            2 => GameOverState.Player2Wins,
            0 => GameOverState.Draw,
            _ => GameOverState.ScoreComplete,
        };
    }
}
