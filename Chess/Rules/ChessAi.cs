using System.Diagnostics;

namespace Chess.Rules;

public enum Strength { Easy, Normal, Hard }

/// <summary>
/// The computer for Classic chess. It runs an alpha-beta search with iterative deepening, a
/// capture-only quiescence search, a transposition table and a small opening book, and stops
/// when its time is up. Easy and Normal add noise to how they score their choices, so they
/// make human-looking mistakes. Hard plays its best move.
/// </summary>
public sealed class ChessAi
{
    public const int Mate = 100_000;
    private const int Inf = 1_000_000;

    public static readonly int[] Value = { 0, 100, 320, 330, 500, 900, 0 };

    private readonly Random random;
    private readonly int budgetMs;
    private readonly int maxDepth;
    private readonly int noise;
    private Stopwatch clock = new();
    private long nodes;
    private bool stopped;
    private volatile bool cancelled;

    // Transposition table: one entry per slot, replaced always.
    private const int TableBits = 18;
    private readonly ulong[] ttKey = new ulong[1 << TableBits];
    private readonly int[] ttScore = new int[1 << TableBits];
    private readonly Move[] ttMove = new Move[1 << TableBits];
    private readonly sbyte[] ttDepth = new sbyte[1 << TableBits];
    private readonly byte[] ttKind = new byte[1 << TableBits]; // 0 exact, 1 lower bound, 2 upper bound
    private readonly Move[,] killers = new Move[64, 2];

    public ChessAi(Strength strength, Random? random = null, int? budgetMs = null)
    {
        this.random = random ?? new Random();
        Strength = strength;
        (this.budgetMs, maxDepth, noise) = strength switch
        {
            Strength.Easy => (300, 2, 140),
            Strength.Normal => (1000, 5, 30),
            _ => (3000, 30, 0),
        };
        if (budgetMs != null) this.budgetMs = budgetMs.Value;
    }

    public Strength Strength { get; }
    public int LastDepth { get; private set; }
    public long LastNodes => nodes;

    /// <summary>Stops a search in progress (the game is closing).</summary>
    public void Cancel() => cancelled = true;

    // ---------- Opening book ----------

    // Short main lines for the computer playing either side. It picks among the lines that match the game so far.
    private static readonly string[] Book =
    {
        "e2e4 e7e5 g1f3 b8c6 f1b5 a7a6 b5a4 g8f6 e1g1 f8e7",
        "e2e4 e7e5 g1f3 b8c6 f1c4 f8c5 c2c3 g8f6 d2d3 d7d6",
        "e2e4 e7e5 g1f3 b8c6 d2d4 e5d4 f3d4 g8f6 b1c3 f8b4",
        "e2e4 c7c5 g1f3 d7d6 d2d4 c5d4 f3d4 g8f6 b1c3 a7a6",
        "e2e4 c7c5 g1f3 b8c6 d2d4 c5d4 f3d4 g8f6 b1c3 e7e5",
        "e2e4 e7e6 d2d4 d7d5 b1c3 g8f6 c1g5 f8e7 e4e5 f6d7",
        "e2e4 c7c6 d2d4 d7d5 b1c3 d5e4 c3e4 c8f5 e4g3 f5g6",
        "d2d4 d7d5 c2c4 e7e6 b1c3 g8f6 c1g5 f8e7 e2e3 e8g8",
        "d2d4 d7d5 c2c4 c7c6 g1f3 g8f6 b1c3 d5c4 a2a4 c8f5",
        "d2d4 g8f6 c2c4 e7e6 b1c3 f8b4 e2e3 e8g8 f1d3 d7d5",
        "d2d4 g8f6 c2c4 g7g6 b1c3 f8g7 e2e4 d7d6 g1f3 e8g8",
        "c2c4 e7e5 b1c3 g8f6 g1f3 b8c6 g2g3 d7d5 c4d5 f6d5",
        "g1f3 d7d5 g2g3 g8f6 f1g2 g7g6 e1g1 f8g7 d2d3 e8g8",
    };

    private Move? BookMove(Position pos)
    {
        if (!pos.FromStart) return null;
        var played = string.Join(" ", pos.Moves.Select(m => m.Uci));
        var options = new List<string>();
        foreach (var line in Book)
        {
            var moves = line.Split(' ');
            if (pos.Ply >= moves.Length) continue;
            if (string.Join(" ", moves.Take(pos.Ply)) != played) continue;
            options.Add(moves[pos.Ply]);
        }
        if (options.Count == 0) return null;
        return pos.ParseUci(options[random.Next(options.Count)]);
    }

    // ---------- Search ----------

    /// <summary>Chooses a move for the side to move, or null if it has none. The position is left as it was.</summary>
    public Move? Choose(Position pos)
    {
        cancelled = false;
        var book = BookMove(pos);
        if (book != null) return book;

        var root = pos.LegalMoves();
        if (root.Count == 0) return null;
        if (root.Count == 1) return root[0];

        clock = Stopwatch.StartNew();
        nodes = 0;
        stopped = false;
        Array.Clear(killers);
        // Each root move gets a fixed amount of noise for this whole search, so Easy and Normal
        // misjudge some moves consistently rather than flickering between depths.
        var bias = root.ToDictionary(m => m, _ => noise == 0 ? 0 : random.Next(-noise, noise + 1));

        var best = root[0];
        var scores = new Dictionary<Move, int>();
        for (var depth = 1; depth <= maxDepth; depth++)
        {
            var ordered = root.OrderByDescending(m => scores.TryGetValue(m, out var s) ? s : -Inf).ThenByDescending(m => OrderScore(pos, m, default, 0)).ToList();
            var alpha = -Inf;      // Best biased score so far.
            var raw = -Inf;        // Best true score so far.
            Move? iterationBest = null;
            var iterationScores = new Dictionary<Move, int>();
            foreach (var m in ordered)
            {
                // A move scoring below raw - 2 * noise can't win even with the most favourable noise,
                // so the search only needs to prove that much.
                var floor = raw == -Inf ? -Inf : raw - 2 * noise - 1;
                pos.Make(m);
                var score = -Search(pos, depth - 1, -Inf, -floor, 1);
                pos.Unmake();
                if (stopped) break;
                iterationScores[m] = score;
                raw = Math.Max(raw, score);
                var biased = score + bias[m];
                if (biased > alpha)
                {
                    alpha = biased;
                    iterationBest = m;
                }
            }
            if (stopped) break;
            if (iterationBest != null) best = iterationBest.Value;
            scores = iterationScores;
            LastDepth = depth;
            if (raw > Mate - 100) break;            // A forced mate was found; no need to look further.
            if (clock.ElapsedMilliseconds * 3 > budgetMs) break; // The next depth would not finish in time.
        }
        return best;
    }

    private bool TimeUp()
    {
        if ((++nodes & 1023) != 0) return stopped;
        if (cancelled || clock.ElapsedMilliseconds > budgetMs) stopped = true;
        return stopped;
    }

    private int Search(Position pos, int depth, int alpha, int beta, int ply)
    {
        if (TimeUp()) return 0;
        if (ply > 0 && (pos.HalfMoves >= 100 || pos.Repetitions() >= 2)) return 0;

        var inCheck = pos.InCheck();
        if (inCheck) depth++;   // Look one move further when in check.
        if (depth <= 0) return Quiesce(pos, alpha, beta, ply);

        var slot = (int)(pos.Hash & ((1 << TableBits) - 1));
        var hashMove = default(Move);
        if (ttKey[slot] == pos.Hash)
        {
            hashMove = ttMove[slot];
            if (ttDepth[slot] >= depth)
            {
                var s = ttScore[slot];
                if (ttKind[slot] == 0) return s;
                if (ttKind[slot] == 1 && s >= beta) return s;
                if (ttKind[slot] == 2 && s <= alpha) return s;
            }
        }

        // Null move: if passing still holds beta, this line is good enough to cut.
        if (!inCheck && depth >= 3 && HasPieces(pos, pos.Side) && Evaluate(pos) >= beta)
        {
            pos.MakeNull();
            var score = -Search(pos, depth - 3, -beta, -beta + 1, ply + 1);
            pos.UnmakeNull();
            if (stopped) return 0;
            if (score >= beta) return beta;
        }

        var moves = new List<Move>(48);
        pos.Generate(moves, pos.Side);
        moves.Sort((a, b) => OrderScore(pos, b, hashMove, ply).CompareTo(OrderScore(pos, a, hashMove, ply)));

        var me = pos.Side;
        var legal = 0;
        var bestScore = -Inf;
        var bestMove = default(Move);
        var startAlpha = alpha;
        foreach (var m in moves)
        {
            pos.Make(m);
            if (pos.InCheck(me))
            {
                pos.Unmake();
                continue;
            }
            legal++;
            int score;
            if (legal == 1) score = -Search(pos, depth - 1, -beta, -alpha, ply + 1);
            else
            {
                // Later moves are probably worse: prove it with a narrow window, and research if not.
                score = -Search(pos, depth - 1, -alpha - 1, -alpha, ply + 1);
                if (score > alpha && score < beta) score = -Search(pos, depth - 1, -beta, -alpha, ply + 1);
            }
            pos.Unmake();
            if (stopped) return 0;
            if (score > bestScore)
            {
                bestScore = score;
                bestMove = m;
            }
            if (score > alpha) alpha = score;
            if (alpha >= beta)
            {
                if (pos.Board[m.To] == 0 && ply < 64)
                {
                    killers[ply, 1] = killers[ply, 0];
                    killers[ply, 0] = m;
                }
                break;
            }
        }

        if (legal == 0) return inCheck ? -Mate + ply : 0;

        ttKey[slot] = pos.Hash;
        ttScore[slot] = bestScore;
        ttMove[slot] = bestMove;
        ttDepth[slot] = (sbyte)Math.Min(depth, 127);
        ttKind[slot] = (byte)(bestScore >= beta ? 1 : bestScore <= startAlpha ? 2 : 0);
        return bestScore;
    }

    private int Quiesce(Position pos, int alpha, int beta, int ply)
    {
        if (TimeUp()) return 0;
        var stand = Evaluate(pos);
        if (stand >= beta) return stand;
        if (stand > alpha) alpha = stand;
        if (ply > 40) return stand;

        var moves = new List<Move>(16);
        pos.Generate(moves, pos.Side, capturesOnly: true);
        moves.Sort((a, b) => OrderScore(pos, b, default, 0).CompareTo(OrderScore(pos, a, default, 0)));
        var me = pos.Side;
        foreach (var m in moves)
        {
            pos.Make(m);
            if (pos.InCheck(me))
            {
                pos.Unmake();
                continue;
            }
            var score = -Quiesce(pos, -beta, -alpha, ply + 1);
            pos.Unmake();
            if (stopped) return 0;
            if (score >= beta) return score;
            if (score > alpha) alpha = score;
        }
        return alpha;
    }

    private static bool HasPieces(Position pos, int side)
    {
        for (var s = 0; s < 64; s++)
        {
            var p = pos.Board[s];
            if (p != 0 && P.ColourOf(p) == side && P.Type(p) is not (P.Pawn or P.King)) return true;
        }
        return false;
    }

    // Hash move first, then captures (most valuable victim, least valuable attacker), promotions, killers.
    private int OrderScore(Position pos, Move m, Move hashMove, int ply)
    {
        if (m == hashMove && hashMove != default) return 1_000_000;
        var victim = P.Type(pos.Board[m.To]);
        if ((m.Flags & MoveFlags.EnPassant) != 0) victim = P.Pawn;
        var score = 0;
        if (victim != 0) score += 100_000 + Value[victim] * 10 - Value[P.Type(pos.Board[m.From])] / 10;
        if (m.Promo != 0) score += 90_000 + Value[m.Promo];
        if (ply < 64 && (m == killers[ply, 0] || m == killers[ply, 1])) score += 50_000;
        return score;
    }

    // ---------- Evaluation ----------

    // Piece-square tables from white's side, row 0 = rank 8 (the far side for white).
    private static readonly int[] PawnTable =
    {
         0,  0,  0,  0,  0,  0,  0,  0,
        50, 50, 50, 50, 50, 50, 50, 50,
        10, 10, 20, 30, 30, 20, 10, 10,
         5,  5, 10, 25, 25, 10,  5,  5,
         0,  0,  0, 20, 20,  0,  0,  0,
         5, -5,-10,  0,  0,-10, -5,  5,
         5, 10, 10,-20,-20, 10, 10,  5,
         0,  0,  0,  0,  0,  0,  0,  0,
    };
    private static readonly int[] KnightTable =
    {
        -50,-40,-30,-30,-30,-30,-40,-50,
        -40,-20,  0,  0,  0,  0,-20,-40,
        -30,  0, 10, 15, 15, 10,  0,-30,
        -30,  5, 15, 20, 20, 15,  5,-30,
        -30,  0, 15, 20, 20, 15,  0,-30,
        -30,  5, 10, 15, 15, 10,  5,-30,
        -40,-20,  0,  5,  5,  0,-20,-40,
        -50,-40,-30,-30,-30,-30,-40,-50,
    };
    private static readonly int[] BishopTable =
    {
        -20,-10,-10,-10,-10,-10,-10,-20,
        -10,  0,  0,  0,  0,  0,  0,-10,
        -10,  0,  5, 10, 10,  5,  0,-10,
        -10,  5,  5, 10, 10,  5,  5,-10,
        -10,  0, 10, 10, 10, 10,  0,-10,
        -10, 10, 10, 10, 10, 10, 10,-10,
        -10,  5,  0,  0,  0,  0,  5,-10,
        -20,-10,-10,-10,-10,-10,-10,-20,
    };
    private static readonly int[] RookTable =
    {
         0,  0,  0,  0,  0,  0,  0,  0,
         5, 10, 10, 10, 10, 10, 10,  5,
        -5,  0,  0,  0,  0,  0,  0, -5,
        -5,  0,  0,  0,  0,  0,  0, -5,
        -5,  0,  0,  0,  0,  0,  0, -5,
        -5,  0,  0,  0,  0,  0,  0, -5,
        -5,  0,  0,  0,  0,  0,  0, -5,
         0,  0,  0,  5,  5,  0,  0,  0,
    };
    private static readonly int[] QueenTable =
    {
        -20,-10,-10, -5, -5,-10,-10,-20,
        -10,  0,  0,  0,  0,  0,  0,-10,
        -10,  0,  5,  5,  5,  5,  0,-10,
         -5,  0,  5,  5,  5,  5,  0, -5,
          0,  0,  5,  5,  5,  5,  0, -5,
        -10,  5,  5,  5,  5,  5,  0,-10,
        -10,  0,  5,  0,  0,  0,  0,-10,
        -20,-10,-10, -5, -5,-10,-10,-20,
    };
    private static readonly int[] KingMiddle =
    {
        -30,-40,-40,-50,-50,-40,-40,-30,
        -30,-40,-40,-50,-50,-40,-40,-30,
        -30,-40,-40,-50,-50,-40,-40,-30,
        -30,-40,-40,-50,-50,-40,-40,-30,
        -20,-30,-30,-40,-40,-30,-30,-20,
        -10,-20,-20,-20,-20,-20,-20,-10,
         20, 20,  0,  0,  0,  0, 20, 20,
         20, 30, 10,  0,  0, 10, 30, 20,
    };
    private static readonly int[] KingEnd =
    {
        -50,-40,-30,-20,-20,-30,-40,-50,
        -30,-20,-10,  0,  0,-10,-20,-30,
        -30,-10, 20, 30, 30, 20,-10,-30,
        -30,-10, 30, 40, 40, 30,-10,-30,
        -30,-10, 30, 40, 40, 30,-10,-30,
        -30,-10, 20, 30, 30, 20,-10,-30,
        -30,-30,  0,  0,  0,  0,-30,-30,
        -50,-30,-30,-30,-30,-30,-30,-50,
    };

    /// <summary>The position's score in centipawns, from the side to move's point of view.</summary>
    public static int Evaluate(Position pos)
    {
        int score = 0, heavy = 0;
        for (var s = 0; s < 64; s++)
        {
            var t = P.Type(pos.Board[s]);
            if (t is P.Queen) heavy += 2;
            else if (t is P.Rook or P.Bishop or P.Knight) heavy += 1;
        }
        var endgame = heavy <= 6;
        for (var s = 0; s < 64; s++)
        {
            var p = pos.Board[s];
            if (p == 0) continue;
            var white = p > 0;
            var t = P.Type(p);
            // Black reads the tables upside down.
            var i = white ? s : (7 - Sq.Y(s)) * 8 + Sq.X(s);
            var v = Value[t] + t switch
            {
                P.Pawn => PawnTable[i],
                P.Knight => KnightTable[i],
                P.Bishop => BishopTable[i],
                P.Rook => RookTable[i],
                P.Queen => QueenTable[i],
                _ => endgame ? KingEnd[i] : KingMiddle[i],
            };
            score += white ? v : -v;
        }
        return pos.Side == P.White ? score : -score;
    }
}
