using System.Drawing;
using Core.Effects;

namespace Mastermind;

/// <summary>A guess on the board, and what it learned.</summary>
internal sealed record Row(int[] Pegs, Clue Clue, int[] Spot, int At, int Before, int After, int[] HeatBefore)
{
    /// <summary>Steps for the pegs to fly from the draft up to their row.</summary>
    public const int Fly = 6;
    /// <summary>Steps between one clue pin landing and the next.</summary>
    public const int ClueGap = 4;
    /// <summary>Steps for the codes-left counter to roll down once the clues are in.</summary>
    public const int CountSteps = 16;

    public int ClueAt(int k) => At + Fly + k * ClueGap;
    public int DoneAt => At + Fly + Pegs.Length * ClueGap;
    public bool Solved => Clue.Exact == Pegs.Length;

    /// <summary>The colour of the k-th classic pin: exact pins first, then near ones, then blanks.</summary>
    public int PinKind(int k) => k < Clue.Exact ? MmRules.Exact : k < Clue.Exact + Clue.Near ? MmRules.Near : MmRules.Miss;
}

/// <summary>
/// One player's attempt at one code: the rows guessed so far, the draft being edited, and every code
/// the clues still allow. The game decides when it may act; this keeps the board's own rules.
/// </summary>
internal sealed partial class Breaker
{
    public Breaker(int seat)
    {
        Seat = seat;
    }

    /// <summary>0 for the solo board, else the player (1 or 2).</summary>
    public int Seat { get; }
    public Variant V { get; private set; } = Variant.Standard;
    public int[] Secret { get; private set; } = Array.Empty<int>();
    public List<Row> Rows { get; } = new();
    public int?[] Draft { get; private set; } = new int?[4];
    public int Cursor { get; private set; }
    public Possibilities Space { get; private set; } = null!;
    public int CodeAt { get; private set; }

    /// <summary>The heat map is on for this code (solo: bought with an intel charge).</summary>
    public bool Intel { get; set; }
    public int IntelAt { get; set; } = -100;

    /// <summary>Duel: this player has locked in the code their rival must crack.</summary>
    public bool Locked { get; set; }
    /// <summary>Duel: the step the cursor peg was last changed, so it shows for a moment.</summary>
    public int TouchedAt { get; private set; } = -100;

    public int FillFlashAt { get; private set; } = -100;
    public int BumpAt { get; private set; } = -100;

    // Effects, in this seat's own coordinates.
    public readonly Particles Fx = new(gravity: 0.07f, maxParticles: 220);
    public readonly FloatingText Pops = new();
    public readonly List<Ring> Rings = new();
    public int FlashFrom { get; private set; } = -100;
    public int FlashSteps { get; private set; }
    public Color FlashColor { get; private set; }

    public Row? Last => Rows.Count > 0 ? Rows[^1] : null;
    public bool Solved => Last?.Solved == true;
    public bool Full => Rows.Count >= V.Rows;
    public bool Done => Solved || Full;
    public bool DraftFull => Draft.All(p => p != null);
    public int[] DraftCode => Draft.Select(p => p ?? 0).ToArray();

    /// <summary>The step the winning row was sent, or MaxValue if it hasn't been.</summary>
    public int SolvedAt => Solved ? Last!.At : int.MaxValue;

    /// <summary>True while the last row's clues are still landing.</summary>
    public bool Busy(int step) => Last != null && step < Last.DoneAt;

    public void NewCode(Variant variant, int[] secret, int step)
    {
        V = variant;
        Secret = secret;
        Rows.Clear();
        Draft = new int?[variant.Pegs];
        Cursor = 0;
        Space = new Possibilities(variant);
        CodeAt = step;
        Intel = false;
        Locked = false;
    }

    /// <summary>Starts a blank draft for setting a code (duel), without a secret to crack.</summary>
    public void StartSetting(Variant variant, int step)
    {
        V = variant;
        Rows.Clear();
        Draft = new int?[variant.Pegs];
        Cursor = 0;
        Locked = false;
        CodeAt = step;
    }

    public void Move(int dx) => Cursor = (Cursor + dx + V.Pegs) % V.Pegs;

    /// <summary>Up steps through the colours, down goes back; from an empty slot up starts at the first colour.</summary>
    public void Cycle(int dy, int step)
    {
        var current = Draft[Cursor];
        Draft[Cursor] = current == null
            ? dy > 0 ? 0 : V.Colors - 1
            : (current.Value + dy + V.Colors) % V.Colors;
        TouchedAt = step;
    }

    public void Erase()
    {
        Draft[Cursor] = null;
    }

    public void Randomize(Random random, int step)
    {
        for (var i = 0; i < V.Pegs; i++) Draft[i] = random.Next(V.Colors);
        TouchedAt = step;
    }

    /// <summary>
    /// Sends the draft as a guess. An unfinished draft isn't sent: the cursor jumps to the first gap,
    /// which flashes. Returns the new row, or null.
    /// </summary>
    public Row? Send(int step)
    {
        if (Done || Busy(step)) return null;
        if (!DraftFull)
        {
            Cursor = Array.FindIndex(Draft, p => p == null);
            FillFlashAt = step;
            return null;
        }
        var guess = DraftCode;
        var clue = MmRules.Score(guess, Secret);
        var spot = new int[V.Pegs];
        MmRules.Spot(guess, Secret, spot);
        var before = Space.Count;
        var heat = Space.HeatSnapshot();
        Space.Apply(guess, clue, V.Clues == ClueStyle.Spot ? spot : ReadOnlySpan<int>.Empty);
        var row = new Row(guess, clue, spot, step, before, Space.Count, heat);
        Rows.Add(row);
        // The next draft starts as a copy of this one: most guesses change a peg or two.
        return row;
    }

    /// <summary>A press that can't do anything: the cursor shakes.</summary>
    public void Bump(int step) => BumpAt = step;

    /// <summary>Would the draft still be possible, given every clue so far?</summary>
    public bool DraftLive => DraftFull && Space.Contains(DraftCode);

    public void Flash(int step, int steps, Color color)
    {
        FlashFrom = step;
        FlashSteps = steps;
        FlashColor = color;
    }

    public void UpdateEffects()
    {
        Fx.Update();
        Pops.Update();
        foreach (var ring in Rings) ring.Update();
        Rings.RemoveAll(r => !r.Active);
    }

    public void ClearEffects()
    {
        Fx.Clear();
        Pops.Clear();
        Rings.Clear();
    }
}
