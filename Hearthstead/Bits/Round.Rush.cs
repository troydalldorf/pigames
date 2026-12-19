using Core.Sounds;

namespace Hearthstead.Bits;

/// <summary>Gold Rush: both players get the same order of ore. First to carry it all to the hearth wins.</summary>
public sealed partial class Round
{
    /// <summary>How many of each ore the order asks for, by block id.</summary>
    public readonly int[] Order = new int[Blocks.Count];
    private readonly List<(Player Player, int Cell, int Link, double At)> chain = new();

    private double prospect;

    /// <summary>Finds the ore the marker along the top of the view points at.</summary>
    private void Prospect(Player p)
    {
        p.Nearest = -1;
        var best = double.MaxValue;
        for (var i = 0; i < World.N; i++)
        {
            var b = World.Cells[i];
            if (!Blocks.IsOre(b) || Need(p, b) == 0) continue;
            var (x, y, z) = World.Where(i);
            if (y >= World.Core != p.Side > 0) continue;
            var d = Far(x + .5 - p.X, z + .5 - p.Z);
            if (d < best) (best, p.Nearest) = (d, i);
        }
    }

    private void SetupRush()
    {
        Length = 150;
        foreach (var p in Players) p.Items.Add(new Item(Tool.Wall, 6));
        Array.Clear(Order);
        foreach (var ore in Blocks.Ores.OrderBy(_ => Random.Next()).Take(Random.NextDouble() < .45 ? 3 : 2))
            Order[ore] = ore == Blocks.Crystal ? 3 + Random.Next(4) : 4 + Random.Next(5);
    }

    /// <summary>Pieces of an ore the player still has to dig.</summary>
    public int Need(Player p, byte ore) => Math.Max(0, Order[ore] - p.Banked[ore] - p.Carried[ore]);
    public bool HasAll(Player p) => Blocks.Ores.All(o => Need(p, o) == 0);

    /// <summary>Cracking one ore pops the ones touching it, up to six, a tenth of a second apart.</summary>
    private void PopVein(Player p, int start, byte ore)
    {
        var found = new List<int> { start };
        for (var h = 0; h < found.Count && found.Count < 6; h++)
        {
            var (x, y, z) = World.Where(found[h]);
            foreach (var d in World.Sides)
            {
                if (found.Count >= 6 || !World.Inside(x + d.X, y + d.Y, z + d.Z)) continue;
                var n = World.At(x + d.X, y + d.Y, z + d.Z);
                if (World.Cells[n] == ore && !found.Contains(n)) found.Add(n);
            }
        }
        for (var k = 0; k < found.Count; k++) chain.Add((p, found[k], k, Time + k * .1));
    }

    private void StepRush()
    {
        if ((prospect -= Dt) <= 0)
        {
            prospect = .4;
            foreach (var p in Players)
                if (!p.Computer) Prospect(p);
        }
        for (var k = 0; k < chain.Count; k++)
            if (chain[k].At <= Time) Pop(chain[k].Player, chain[k].Cell, chain[k].Link);
        chain.RemoveAll(c => c.At <= Time);
    }

    private void Pop(Player p, int i, int link)
    {
        var ore = World.Cells[i];
        if (!Blocks.IsOre(ore)) return;
        var (x, y, z) = World.Where(i);
        World.Set(i, 0);
        Burst(x + .5, y + .5, z + .5, OreColor(ore), 7);
        if (!p.Computer) Sfx.Play(Sfx.Pickup, .7f, (float)Math.Pow(2, link / 6.0));
        if (Need(p, ore) == 0)
        {
            p.Say("ENOUGH " + Blocks.OreName(ore), new Rgb(150, 150, 150), .8);
            return;
        }
        p.Carried[ore]++;
        if (HasAll(p)) p.Say("TAKE IT HOME!", Warm, 2.2);
        else p.Say("+" + Blocks.OreName(ore), OreColor(ore), .8);
    }

    /// <summary>Green next to your rival knocks a piece out of their hands and into yours.</summary>
    private bool Rob(Player p, in View v)
    {
        var q = Rival(p)!;
        if (q.Safe > 0 || InReach(v, q.X, q.Y, q.Z, 3) == 0 || !Sees(p, q)) return false;
        var has = Blocks.Ores.Where(o => q.Carried[o] > 0).ToArray();
        if (has.Length == 0) return false;
        var ore = has[Random.Next(has.Length)];
        q.Carried[ore]--;
        if (Need(p, ore) > 0) p.Carried[ore]++;
        q.Safe = 3;
        Shove(q, q.X - p.X, q.Z - p.Z, 10);
        p.Say("STOLE " + Blocks.OreName(ore), OreColor(ore));
        q.Say("ROBBED!", Bad);
        Sfx.Play(Sfx.Hit);
        return true;
    }

    private static void Shove(Player p, double dx, double dz, double speed)
    {
        var d = Math.Max(.01, Far(dx, dz));
        (p.KickX, p.KickZ, p.Vy, p.Grounded) = (dx / d * speed, dz / d * speed, 5 * p.Side, false);
    }

    private void TryBank(Player p)
    {
        var n = p.Carried.Sum();
        if (n == 0 || p.Side < 0 || Far(p.X - 24.5, p.Z - 24.5) > 2.8 || chain.Any(c => c.Player == p)) return;
        foreach (var o in Blocks.Ores)
        {
            p.Banked[o] += p.Carried[o];
            p.Carried[o] = 0;
        }
        p.Say("BANKED " + n, Warm);
        Burst(24.5, World.HearthY + 2.5, 24.5, Colors[p.Id], 20);
        Sfx.Play(p.Computer ? Sfx.Warning : Sfx.Bonus, p.Computer ? .4f : .8f);
        if (Blocks.Ores.All(o => p.Banked[o] >= Order[o])) End(p.Id, $"IN {Time:0} SEC");
    }
}
