namespace Chess.Rules;

/// <summary>Piece types. On the board a white piece is +type and a black piece is -type; 0 is empty.</summary>
public static class P
{
    public const int Pawn = 1, Knight = 2, Bishop = 3, Rook = 4, Queen = 5, King = 6;
    public const int White = 0, Black = 1;

    public static int Type(int piece) => Math.Abs(piece);
    public static int ColourOf(int piece) => piece > 0 ? White : Black;
    public static int Make(int type, int colour) => colour == White ? type : -type;
    public static char Letter(int type) => " pnbrqk"[type];
}

[Flags]
public enum MoveFlags : byte { None = 0, DoublePush = 1, EnPassant = 2, Castle = 4 }

/// <summary>A move from one square to another. Squares are 0..63: index = row * 8 + column, row 0 is rank 8.</summary>
public readonly record struct Move(int From, int To, int Promo = 0, MoveFlags Flags = MoveFlags.None)
{
    public string Uci => Sq.Name(From) + Sq.Name(To) + (Promo != 0 ? P.Letter(Promo).ToString() : "");
    public override string ToString() => Uci;
}

public static class Sq
{
    public static int X(int s) => s & 7;
    public static int Y(int s) => s >> 3;
    public static int At(int x, int y) => y * 8 + x;
    public static string Name(int s) => $"{(char)('a' + X(s))}{8 - Y(s)}";
    public static int Parse(string name) => At(name[0] - 'a', 8 - (name[1] - '0'));
}

public enum Outcome { None, Checkmate, Stalemate, FiftyMoves, Repetition, Material }

/// <summary>
/// A chess position with the full rules: castling, en passant, promotion, check, and the draw
/// rules. Moves are made and unmade in place, which the computer's search needs to be quick.
/// Rush uses the same board but asks for moves for either side at any time, without castling,
/// en passant or the check filter.
/// </summary>
public sealed class Position
{
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    public readonly int[] Board = new int[64];
    public int Side;              // Who is to move: P.White or P.Black.
    public int Castling;          // 1 white short, 2 white long, 4 black short, 8 black long.
    public int EpSquare = -1;     // The square a pawn passed over on its double step, if any.
    public int HalfMoves;         // Since the last capture or pawn move, for the 50-move rule.
    public int FullMoves = 1;
    public ulong Hash;
    public readonly int[] KingSq = { -1, -1 };

    private readonly List<Undo> undos = new();
    private readonly List<ulong> hashes = new();

    private readonly record struct Undo(Move Move, int Moved, int Captured, int CapturedSq, int Castling, int Ep, int HalfMoves, ulong Hash);

    public int Ply => undos.Count;
    public Move? LastMove => undos.Count > 0 ? undos[^1].Move : null;
    public IEnumerable<Move> Moves => undos.Select(u => u.Move);

    public Position(string fen = StartFen) => Load(fen);

    private string initialFen = StartFen;

    /// <summary>True when the game began from the normal starting position (the opening book only applies then).</summary>
    public bool FromStart => initialFen.Split(' ')[0] == StartFen.Split(' ')[0];

    /// <summary>A copy with the same history, so the computer's search knows the opening and the repetitions.</summary>
    public Position Clone()
    {
        var p = new Position(initialFen);
        foreach (var u in undos)
        {
            if (u.Moved == 0) p.MakeNull();
            else p.Make(u.Move);
        }
        return p;
    }

    // ---------- FEN ----------

    public void Load(string fen)
    {
        Array.Clear(Board);
        initialFen = fen;
        undos.Clear();
        hashes.Clear();
        var parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var y = 0;
        var x = 0;
        foreach (var ch in parts[0])
        {
            if (ch == '/') { y++; x = 0; continue; }
            if (char.IsDigit(ch)) { x += ch - '0'; continue; }
            var type = " pnbrqk".IndexOf(char.ToLowerInvariant(ch));
            Board[Sq.At(x, y)] = P.Make(type, char.IsUpper(ch) ? P.White : P.Black);
            x++;
        }
        Side = parts.Length > 1 && parts[1] == "b" ? P.Black : P.White;
        Castling = 0;
        if (parts.Length > 2)
            foreach (var ch in parts[2])
                Castling |= ch switch { 'K' => 1, 'Q' => 2, 'k' => 4, 'q' => 8, _ => 0 };
        EpSquare = parts.Length > 3 && parts[3] != "-" ? Sq.Parse(parts[3]) : -1;
        HalfMoves = parts.Length > 4 ? int.Parse(parts[4]) : 0;
        FullMoves = parts.Length > 5 ? int.Parse(parts[5]) : 1;
        FindKings();
        Hash = ComputeHash();
        hashes.Add(Hash);
    }

    public string ToFen()
    {
        var sb = new System.Text.StringBuilder();
        for (var y = 0; y < 8; y++)
        {
            var empty = 0;
            for (var x = 0; x < 8; x++)
            {
                var p = Board[Sq.At(x, y)];
                if (p == 0) { empty++; continue; }
                if (empty > 0) { sb.Append(empty); empty = 0; }
                var c = P.Letter(P.Type(p));
                sb.Append(p > 0 ? char.ToUpperInvariant(c) : c);
            }
            if (empty > 0) sb.Append(empty);
            if (y < 7) sb.Append('/');
        }
        var castle = (Castling & 1) != 0 ? "K" : "";
        castle += (Castling & 2) != 0 ? "Q" : "";
        castle += (Castling & 4) != 0 ? "k" : "";
        castle += (Castling & 8) != 0 ? "q" : "";
        return $"{sb} {(Side == P.White ? 'w' : 'b')} {(castle == "" ? "-" : castle)} {(EpSquare < 0 ? "-" : Sq.Name(EpSquare))} {HalfMoves} {FullMoves}";
    }

    public void FindKings()
    {
        KingSq[0] = KingSq[1] = -1;
        for (var s = 0; s < 64; s++)
            if (P.Type(Board[s]) == P.King) KingSq[P.ColourOf(Board[s])] = s;
    }

    // ---------- Hashing ----------

    private static readonly ulong[,] PieceKeys = new ulong[13, 64];
    private static readonly ulong[] CastleKeys = new ulong[16];
    private static readonly ulong[] EpKeys = new ulong[8];
    private static readonly ulong SideKey;

    static Position()
    {
        var r = new Random(20261210);
        ulong Next() => (ulong)r.NextInt64() ^ ((ulong)r.NextInt64() << 1);
        for (var p = 0; p < 13; p++)
            for (var s = 0; s < 64; s++)
                PieceKeys[p, s] = Next();
        for (var i = 0; i < 16; i++) CastleKeys[i] = Next();
        for (var i = 0; i < 8; i++) EpKeys[i] = Next();
        SideKey = Next();
    }

    private static ulong Key(int piece, int s) => PieceKeys[piece + 6, s];

    public ulong ComputeHash()
    {
        ulong h = 0;
        for (var s = 0; s < 64; s++)
            if (Board[s] != 0) h ^= Key(Board[s], s);
        h ^= CastleKeys[Castling];
        if (EpSquare >= 0) h ^= EpKeys[Sq.X(EpSquare)];
        if (Side == P.Black) h ^= SideKey;
        return h;
    }

    // ---------- Attacks ----------

    private static readonly (int Dx, int Dy)[] KnightSteps = { (1, 2), (2, 1), (-1, 2), (-2, 1), (1, -2), (2, -1), (-1, -2), (-2, -1) };
    private static readonly (int Dx, int Dy)[] KingSteps = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };
    private static readonly (int Dx, int Dy)[] RookDirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };
    private static readonly (int Dx, int Dy)[] BishopDirs = { (1, 1), (1, -1), (-1, 1), (-1, -1) };

    /// <summary>True if any piece of <paramref name="by"/> attacks the square.</summary>
    public bool IsAttacked(int s, int by)
    {
        int x = Sq.X(s), y = Sq.Y(s);
        // Pawns: a white pawn attacks upward (row - 1), so it sits a row below the square.
        var py = by == P.White ? y + 1 : y - 1;
        if (py is >= 0 and < 8)
        {
            var pawn = P.Make(P.Pawn, by);
            if (x > 0 && Board[Sq.At(x - 1, py)] == pawn) return true;
            if (x < 7 && Board[Sq.At(x + 1, py)] == pawn) return true;
        }
        var knight = P.Make(P.Knight, by);
        foreach (var (dx, dy) in KnightSteps)
        {
            int nx = x + dx, ny = y + dy;
            if (nx is >= 0 and < 8 && ny is >= 0 and < 8 && Board[Sq.At(nx, ny)] == knight) return true;
        }
        var king = P.Make(P.King, by);
        foreach (var (dx, dy) in KingSteps)
        {
            int nx = x + dx, ny = y + dy;
            if (nx is >= 0 and < 8 && ny is >= 0 and < 8 && Board[Sq.At(nx, ny)] == king) return true;
        }
        int rook = P.Make(P.Rook, by), bishop = P.Make(P.Bishop, by), queen = P.Make(P.Queen, by);
        foreach (var (dx, dy) in RookDirs)
            if (SliderHits(x, y, dx, dy, rook, queen)) return true;
        foreach (var (dx, dy) in BishopDirs)
            if (SliderHits(x, y, dx, dy, bishop, queen)) return true;
        return false;
    }

    private bool SliderHits(int x, int y, int dx, int dy, int a, int b)
    {
        x += dx;
        y += dy;
        while (x is >= 0 and < 8 && y is >= 0 and < 8)
        {
            var p = Board[Sq.At(x, y)];
            if (p != 0) return p == a || p == b;
            x += dx;
            y += dy;
        }
        return false;
    }

    public bool InCheck(int side) => KingSq[side] >= 0 && IsAttacked(KingSq[side], side ^ 1);
    public bool InCheck() => InCheck(Side);

    // ---------- Move generation ----------

    /// <summary>
    /// Adds the pseudo-legal moves of <paramref name="side"/> (moves that may leave its own king
    /// attacked). Classic chess filters these with <see cref="LegalMoves"/>; Rush uses them as they are.
    /// </summary>
    public void Generate(List<Move> moves, int side, bool capturesOnly = false, bool special = true)
    {
        for (var s = 0; s < 64; s++)
        {
            var piece = Board[s];
            if (piece == 0 || P.ColourOf(piece) != side) continue;
            int x = Sq.X(s), y = Sq.Y(s);
            switch (P.Type(piece))
            {
                case P.Pawn:
                    GeneratePawn(moves, s, x, y, side, capturesOnly, special);
                    break;
                case P.Knight:
                    Steps(moves, s, x, y, side, KnightSteps, capturesOnly);
                    break;
                case P.King:
                    Steps(moves, s, x, y, side, KingSteps, capturesOnly);
                    if (special && !capturesOnly) GenerateCastles(moves, side);
                    break;
                case P.Bishop:
                    Slides(moves, s, x, y, side, BishopDirs, capturesOnly);
                    break;
                case P.Rook:
                    Slides(moves, s, x, y, side, RookDirs, capturesOnly);
                    break;
                case P.Queen:
                    Slides(moves, s, x, y, side, BishopDirs, capturesOnly);
                    Slides(moves, s, x, y, side, RookDirs, capturesOnly);
                    break;
            }
        }
    }

    private void GeneratePawn(List<Move> moves, int s, int x, int y, int side, bool capturesOnly, bool special)
    {
        var dy = side == P.White ? -1 : 1;
        var ny = y + dy;
        if (ny is < 0 or > 7) return;
        var lastRow = side == P.White ? 0 : 7;
        var one = Sq.At(x, ny);
        if (Board[one] == 0 && (!capturesOnly || ny == lastRow))
        {
            AddPawn(moves, s, one, ny == lastRow, capturesOnly);
            var startRow = side == P.White ? 6 : 1;
            if (!capturesOnly && y == startRow && Board[Sq.At(x, ny + dy)] == 0)
                moves.Add(new Move(s, Sq.At(x, ny + dy), 0, MoveFlags.DoublePush));
        }
        for (var dx = -1; dx <= 1; dx += 2)
        {
            var nx = x + dx;
            if (nx is < 0 or > 7) continue;
            var t = Sq.At(nx, ny);
            var target = Board[t];
            if (target != 0 && P.ColourOf(target) != side) AddPawn(moves, s, t, ny == lastRow, capturesOnly);
            else if (special && target == 0 && t == EpSquare) moves.Add(new Move(s, t, 0, MoveFlags.EnPassant));
        }
    }

    private static void AddPawn(List<Move> moves, int from, int to, bool promotes, bool queenOnly)
    {
        if (!promotes)
        {
            moves.Add(new Move(from, to));
            return;
        }
        moves.Add(new Move(from, to, P.Queen));
        if (queenOnly) return;
        moves.Add(new Move(from, to, P.Knight));
        moves.Add(new Move(from, to, P.Rook));
        moves.Add(new Move(from, to, P.Bishop));
    }

    private void Steps(List<Move> moves, int s, int x, int y, int side, (int Dx, int Dy)[] steps, bool capturesOnly)
    {
        foreach (var (dx, dy) in steps)
        {
            int nx = x + dx, ny = y + dy;
            if (nx is < 0 or > 7 || ny is < 0 or > 7) continue;
            var t = Sq.At(nx, ny);
            var target = Board[t];
            if (target == 0 ? !capturesOnly : P.ColourOf(target) != side) moves.Add(new Move(s, t));
        }
    }

    private void Slides(List<Move> moves, int s, int x, int y, int side, (int Dx, int Dy)[] dirs, bool capturesOnly)
    {
        foreach (var (dx, dy) in dirs)
        {
            int nx = x + dx, ny = y + dy;
            while (nx is >= 0 and < 8 && ny is >= 0 and < 8)
            {
                var t = Sq.At(nx, ny);
                var target = Board[t];
                if (target == 0)
                {
                    if (!capturesOnly) moves.Add(new Move(s, t));
                }
                else
                {
                    if (P.ColourOf(target) != side) moves.Add(new Move(s, t));
                    break;
                }
                nx += dx;
                ny += dy;
            }
        }
    }

    private void GenerateCastles(List<Move> moves, int side)
    {
        var them = side ^ 1;
        if (side == P.White)
        {
            if (KingSq[0] != 60) return;
            if ((Castling & 1) != 0 && Board[61] == 0 && Board[62] == 0 && Board[63] == P.Rook &&
                !IsAttacked(60, them) && !IsAttacked(61, them) && !IsAttacked(62, them))
                moves.Add(new Move(60, 62, 0, MoveFlags.Castle));
            if ((Castling & 2) != 0 && Board[59] == 0 && Board[58] == 0 && Board[57] == 0 && Board[56] == P.Rook &&
                !IsAttacked(60, them) && !IsAttacked(59, them) && !IsAttacked(58, them))
                moves.Add(new Move(60, 58, 0, MoveFlags.Castle));
        }
        else
        {
            if (KingSq[1] != 4) return;
            if ((Castling & 4) != 0 && Board[5] == 0 && Board[6] == 0 && Board[7] == -P.Rook &&
                !IsAttacked(4, them) && !IsAttacked(5, them) && !IsAttacked(6, them))
                moves.Add(new Move(4, 6, 0, MoveFlags.Castle));
            if ((Castling & 8) != 0 && Board[3] == 0 && Board[2] == 0 && Board[1] == 0 && Board[0] == -P.Rook &&
                !IsAttacked(4, them) && !IsAttacked(3, them) && !IsAttacked(2, them))
                moves.Add(new Move(4, 2, 0, MoveFlags.Castle));
        }
    }

    /// <summary>The legal moves for the side to move.</summary>
    public List<Move> LegalMoves()
    {
        var pseudo = new List<Move>(48);
        Generate(pseudo, Side);
        var legal = new List<Move>(pseudo.Count);
        var me = Side;
        foreach (var m in pseudo)
        {
            Make(m);
            if (!InCheck(me)) legal.Add(m);
            Unmake();
        }
        return legal;
    }

    public bool HasLegalMove()
    {
        var pseudo = new List<Move>(48);
        Generate(pseudo, Side);
        var me = Side;
        foreach (var m in pseudo)
        {
            Make(m);
            var ok = !InCheck(me);
            Unmake();
            if (ok) return true;
        }
        return false;
    }

    // ---------- Making moves ----------

    // Castling rights lost when a piece leaves or lands on these squares.
    private static readonly int[] CastleMask = BuildCastleMask();

    private static int[] BuildCastleMask()
    {
        var mask = Enumerable.Repeat(15, 64).ToArray();
        mask[60] = 15 & ~3;
        mask[63] = 15 & ~1;
        mask[56] = 15 & ~2;
        mask[4] = 15 & ~12;
        mask[7] = 15 & ~4;
        mask[0] = 15 & ~8;
        return mask;
    }

    public void Make(Move m)
    {
        var moved = Board[m.From];
        var capSq = m.To;
        if ((m.Flags & MoveFlags.EnPassant) != 0) capSq = m.To + (moved > 0 ? 8 : -8);
        var captured = Board[capSq];
        undos.Add(new Undo(m, moved, captured, capSq, Castling, EpSquare, HalfMoves, Hash));

        var h = Hash;
        h ^= CastleKeys[Castling];
        if (EpSquare >= 0) h ^= EpKeys[Sq.X(EpSquare)];

        if (captured != 0)
        {
            Board[capSq] = 0;
            h ^= Key(captured, capSq);
        }
        var placed = m.Promo != 0 ? P.Make(m.Promo, P.ColourOf(moved)) : moved;
        Board[m.From] = 0;
        h ^= Key(moved, m.From);
        Board[m.To] = placed;
        h ^= Key(placed, m.To);

        if ((m.Flags & MoveFlags.Castle) != 0)
        {
            var (rf, rt) = m.To switch { 62 => (63, 61), 58 => (56, 59), 6 => (7, 5), _ => (0, 3) };
            var rook = Board[rf];
            Board[rf] = 0;
            Board[rt] = rook;
            h ^= Key(rook, rf) ^ Key(rook, rt);
        }

        if (P.Type(moved) == P.King) KingSq[P.ColourOf(moved)] = m.To;
        if (P.Type(captured) == P.King) KingSq[P.ColourOf(captured)] = -1;

        Castling &= CastleMask[m.From] & CastleMask[m.To];
        EpSquare = (m.Flags & MoveFlags.DoublePush) != 0 ? (m.From + m.To) / 2 : -1;
        HalfMoves = P.Type(moved) == P.Pawn || captured != 0 ? 0 : HalfMoves + 1;
        if (Side == P.Black) FullMoves++;
        Side ^= 1;

        h ^= CastleKeys[Castling];
        if (EpSquare >= 0) h ^= EpKeys[Sq.X(EpSquare)];
        h ^= SideKey;
        Hash = h;
        hashes.Add(h);
    }

    public void Unmake()
    {
        var u = undos[^1];
        undos.RemoveAt(undos.Count - 1);
        hashes.RemoveAt(hashes.Count - 1);
        var m = u.Move;
        Side ^= 1;
        if (Side == P.Black) FullMoves--;
        Board[m.From] = u.Moved;
        Board[m.To] = 0;
        if (u.Captured != 0) Board[u.CapturedSq] = u.Captured;
        if ((m.Flags & MoveFlags.Castle) != 0)
        {
            var (rf, rt) = m.To switch { 62 => (63, 61), 58 => (56, 59), 6 => (7, 5), _ => (0, 3) };
            Board[rf] = Board[rt];
            Board[rt] = 0;
        }
        if (P.Type(u.Moved) == P.King) KingSq[P.ColourOf(u.Moved)] = m.From;
        if (P.Type(u.Captured) == P.King) KingSq[P.ColourOf(u.Captured)] = u.CapturedSq;
        Castling = u.Castling;
        EpSquare = u.Ep;
        HalfMoves = u.HalfMoves;
        Hash = u.Hash;
    }

    /// <summary>A null move (the side to move passes), for the search only.</summary>
    public void MakeNull()
    {
        undos.Add(new Undo(default, 0, 0, 0, Castling, EpSquare, HalfMoves, Hash));
        var h = Hash;
        if (EpSquare >= 0) h ^= EpKeys[Sq.X(EpSquare)];
        EpSquare = -1;
        Side ^= 1;
        Hash = h ^ SideKey;
        hashes.Add(Hash);
    }

    public void UnmakeNull()
    {
        var u = undos[^1];
        undos.RemoveAt(undos.Count - 1);
        hashes.RemoveAt(hashes.Count - 1);
        Side ^= 1;
        EpSquare = u.Ep;
        Hash = u.Hash;
    }

    // ---------- Status ----------

    /// <summary>How many times the current position has occurred (same side to move, rights and all).</summary>
    public int Repetitions()
    {
        var count = 0;
        // Only positions since the last capture or pawn move can repeat; they're the last HalfMoves entries.
        var from = Math.Max(0, hashes.Count - 1 - HalfMoves);
        for (var i = hashes.Count - 1; i >= from; i -= 2)
            if (hashes[i] == Hash) count++;
        return count;
    }

    /// <summary>True when neither side can possibly mate: bare kings, or a king and one minor piece against a king.</summary>
    public bool InsufficientMaterial()
    {
        var minors = 0;
        for (var s = 0; s < 64; s++)
        {
            var t = P.Type(Board[s]);
            if (t is P.Pawn or P.Rook or P.Queen) return false;
            if (t is P.Knight or P.Bishop) minors++;
        }
        return minors <= 1;
    }

    /// <summary>Whether the game is over for the side to move, and why.</summary>
    public Outcome Status()
    {
        if (!HasLegalMove()) return InCheck() ? Outcome.Checkmate : Outcome.Stalemate;
        if (HalfMoves >= 100) return Outcome.FiftyMoves;
        if (Repetitions() >= 3) return Outcome.Repetition;
        if (InsufficientMaterial()) return Outcome.Material;
        return Outcome.None;
    }

    /// <summary>Counts leaf positions to a depth: the standard test of a move generator.</summary>
    public long Perft(int depth)
    {
        if (depth == 0) return 1;
        var moves = new List<Move>(48);
        Generate(moves, Side);
        long total = 0;
        var me = Side;
        foreach (var m in moves)
        {
            Make(m);
            if (!InCheck(me)) total += Perft(depth - 1);
            Unmake();
        }
        return total;
    }

    /// <summary>Finds the legal move with this UCI text ("e2e4", "e7e8q"), or null.</summary>
    public Move? ParseUci(string uci)
    {
        foreach (var m in LegalMoves())
            if (m.Uci == uci) return m;
        return null;
    }
}
