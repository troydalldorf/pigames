using Core.Sounds;

namespace Hearthstead.Bits;

/// <summary>
/// Hide and Seek, two halves: one hides (as a copied block, or dug in) while the other looks away, then
/// has 45 seconds to be found. Then they swap. Longest hidden wins.
/// </summary>
public sealed partial class Round
{
    public const double SeekSeconds = 45, HideSeconds = 15, PingEvery = 8;
    /// <summary>Whose turn it is to hide.</summary>
    public int Hider { get; private set; }
    public bool Seeking { get; private set; }
    /// <summary>Seconds each player stayed hidden.</summary>
    public readonly double[] Hid = new double[2];
    /// <summary>Above 0 while the heart is beating.</summary>
    public double Beat { get; private set; }
    private double nextBeat, nextPing;

    private void SetupHide()
    {
        Seeking = false;
        foreach (var p in Players)
        {
            if (p.Id == Hider) p.Items.Add(new Item(Tool.Mask, 1));
            p.Items.Add(new Item(Tool.Wall, 6));
        }
    }

    private void StartHiding()
    {
        var h = Players[Hider];
        Players[1 - Hider].Locked = true;
        Length = h.Computer ? 4 : HideSeconds;
        if (h.Computer) HideComputer(h);
    }

    public bool Mask(Player p, byte id)
    {
        if (!p.Grounded || id is Blocks.Air or Blocks.Hearth) return false;
        int x = (int)Math.Floor(p.X), y = (int)Math.Floor(p.Y - p.Side * .6), z = (int)Math.Floor(p.Z);
        if (!World.Inside(x, y, z) || World.Cells[World.At(x, y, z)] != 0 || World.Blocked(x + .5, p.Y, z + .5)) return false;
        (p.X, p.Z, p.MaskCell, p.MaskBlock) = (x + .5, z + .5, World.At(x, y, z), id);
        World.Set(p.MaskCell, id);
        if (!p.Computer) Sfx.Play(Sfx.Spawn, .5f);
        return true;
    }

    public void Unmask(Player p)
    {
        if (!p.Masked) return;
        if (World.Cells[p.MaskCell] == p.MaskBlock) World.Set(p.MaskCell, 0);
        p.MaskCell = -1;
    }

    /// <summary>The seeker hitting a hider who isn't disguised. (A disguise is found by digging it.)</summary>
    private bool Tag(Player p, in View v)
    {
        var q = Rival(p)!;
        if (!Seeking || p.Id == Hider || q.Masked || InReach(v, q.X, q.Y, q.Z, 3) == 0 || !Sees(p, q)) return false;
        Found();
        return true;
    }

    private void Found()
    {
        if (!Seeking || Phase != RoundPhase.Play) return;
        var h = Players[Hider];
        Unmask(h);
        Burst(h.X, h.Y, h.Z, Colors[h.Id], 24);
        Sfx.Play(Sfx.Match);
        EndHalf();
    }

    private void EndHalf()
    {
        Hid[Hider] = Math.Min(SeekSeconds, Math.Round(Time));
        if (Hider == 1)
        {
            End(Hid[0] == Hid[1] ? -1 : Hid[0] > Hid[1] ? 0 : 1, $"HID {Hid[0]:0} - {Hid[1]:0}");
            return;
        }
        Phase = RoundPhase.Half;
        Result = new[] { Hid[0] >= SeekSeconds ? "NOT FOUND!" : "FOUND!", $"HID {Hid[0]:0} SEC", "NOW SWAP" };
        Time = 0;
    }

    private void StepHide()
    {
        Player h = Players[Hider], k = Players[1 - Hider];
        if (!Seeking)
        {
            if (Time < Length) return;
            Seeking = true;
            (Time, Length, nextPing, k.Locked) = (0, SeekSeconds, 6, false);
            k.Say("GO FIND THEM!", Good);
            h.Say("STAY HIDDEN", Warm);
            Sfx.Play(Sfx.Go);
            return;
        }
        if ((nextPing -= Dt) <= 0)
        {
            nextPing = PingEvery;
            k.Ping = 1.8;
            k.Say($"PING {Math.Sqrt(Math.Pow(h.X - k.X, 2) + Math.Pow(h.Y - k.Y, 2) + Math.Pow(h.Z - k.Z, 2)):0} M", new Rgb(255, 90, 200), 1.8);
            Sfx.Play(Sfx.Freeze, .5f);
            // The computer gets about as much as the marker tells a person: the direction and roughly how far.
            var m = k.Mind;
            var blur = Math.Max(2.5, 6 - Time / 10);
            (m.GuessX, m.GuessZ, m.GuessSide, m.HasGuess, m.Arrived) = (h.X + (Random.NextDouble() - .5) * blur, h.Z + (Random.NextDouble() - .5) * blur, h.Side, true, true);
        }
        Beat -= Dt;
        if ((nextBeat -= Dt) <= 0)
        {
            var d = Math.Sqrt(Math.Pow(h.X - k.X, 2) + Math.Pow(h.Y - k.Y, 2) + Math.Pow(h.Z - k.Z, 2));
            (nextBeat, Beat) = (Math.Clamp(d / 9, .3, 1.5), .14);
            Sfx.Play(Sfx.Thud, .35f, .8f);
        }
        if (Time >= Length) EndHalf();
    }
}
