using Core.Sounds;

namespace Hearthstead.Bits;

/// <summary>
/// Night Raid: 25 seconds to build, then 45 of Gloamers creeping in from the rim for the hearth's three
/// flames. Two hits pop one, walls hold them while they chew, and light slows them.
/// </summary>
public sealed partial class Round
{
    public const double BuildSeconds = 25, RaidSeconds = 45;
    public int Flames { get; private set; } = 3;
    public int Popped { get; private set; }
    public bool Night => Kind == GameKind.NightRaid && Phase == RoundPhase.Play && Time > BuildSeconds;
    public bool Held { get; private set; }
    /// <summary>100 a Gloamer, and 500 a flame still burning if the hearth holds.</summary>
    public int RaidScore => Popped * 100 + (Held ? Flames * 500 : 0);
    private int toSpawn, raiders;
    private double nextSpawn;
    private bool nightCalled;

    private void SetupRaid()
    {
        Length = BuildSeconds + RaidSeconds;
        raiders = toSpawn = Players.Length > 1 ? 30 : 14;
        foreach (var p in Players)
        {
            p.Items.Add(new Item(Tool.Wall, 14));
            p.Items.Add(new Item(Tool.Lamp, 5));
        }
    }

    private void EndRaid(bool held)
    {
        Held = held;
        End(-1, $"POPPED {Popped}", held ? $"{Flames} FLAME{(Flames > 1 ? "S" : "")} LEFT" : "SCORE " + RaidScore);
        if (held) Result = Result.Append("SCORE " + RaidScore).ToArray();
    }

    private bool Swat(Player p, in View v)
    {
        Gloamer? near = null;
        var best = 3.5;
        foreach (var g in Gloamers)
        {
            if (g.Hp <= 0) continue; // The other player just popped it.
            var d = InReach(v, g.X, g.Y + .6, g.Z, 3.5);
            if (d > 0 && d < best) (near, best) = (g, d);
        }
        if (near == null) return false;
        if (p.Cooldown > 0) return true;
        p.Cooldown = .32;
        near.Hp--;
        near.Flash = .15;
        double dx = near.X - p.X, dz = near.Z - p.Z, len = Math.Max(.01, Far(dx, dz));
        (near.KickX, near.KickZ) = (dx / len * 9, dz / len * 9);
        Sfx.Play(Sfx.Hit, .6f);
        if (near.Hp > 0) return true;
        Popped++;
        Burst(near.X, near.Y + .6, near.Z, new Rgb(190, 120, 255), 16);
        Sfx.Play(Sfx.Pop);
        return true;
    }

    private void StepRaid()
    {
        if (!Night) return;
        if (!nightCalled)
        {
            nightCalled = true;
            foreach (var p in Players) p.Say("HERE THEY COME", new Rgb(190, 160, 255));
            Sfx.Play(Sfx.Warning);
        }
        if (toSpawn > 0 && (nextSpawn -= Dt) <= 0)
        {
            toSpawn--;
            nextSpawn = 28.0 / raiders;
            var a = Random.NextDouble() * Math.Tau;
            for (var r = 20; r > 6; r--)
            {
                int x = (int)(24 + Math.Cos(a) * r), z = (int)(24 + Math.Sin(a) * r);
                if (World.TopAt(x, z) <= 0) continue;
                Gloamers.Add(new Gloamer { X = x + .5, Y = World.TopAt(x, z) + 1, Z = z + .5, Phase = Random.NextDouble() * 9 });
                break;
            }
        }
        foreach (var g in Gloamers)
        {
            Creep(g);
            if (Phase != RoundPhase.Play) return;
        }
        Gloamers.RemoveAll(g => g.Hp <= 0);
        if (toSpawn == 0 && Gloamers.Count == 0) EndRaid(true);
    }

    private void Creep(Gloamer g)
    {
        if (g.Hp <= 0) return;
        g.Flash -= Dt;
        double dx = 24.5 - g.X, dz = 24.5 - g.Z, d = Far(dx, dz);
        if (d < 1.5)
        {
            g.Hp = 0;
            Flames--;
            Flash = .5;
            Burst(g.X, g.Y + .5, g.Z, new Rgb(255, 120, 40), 14);
            foreach (var p in Players) p.Say(Flames == 1 ? "LAST FLAME!" : "FLAME LOST!", new Rgb(255, 90, 50));
            Sfx.Play(Sfx.Hurt);
            if (Flames <= 0) EndRaid(false);
            return;
        }
        int ix = (int)Math.Floor(g.X), iy = (int)Math.Floor(g.Y + .01), iz = (int)Math.Floor(g.Z);
        g.Lit = World.Inside(ix, iy, iz) && World.Lit.Glow[World.At(ix, iy, iz)] > 8;
        var speed = 1.8 * (g.Lit ? .45 : 1);
        double mx = (dx / d * speed + g.KickX) * Dt, mz = (dz / d * speed + g.KickZ) * Dt;
        g.KickX *= 1 - 6 * Dt;
        g.KickZ *= 1 - 6 * Dt;
        int nx = (int)Math.Floor(g.X + mx + Math.Sign(mx) * .25), nz = (int)Math.Floor(g.Z + mz + Math.Sign(mz) * .25);
        if (World.Solid(nx, iy, nz))
        {
            if (!World.Solid(nx, iy + 1, nz) && !World.Solid(ix, iy + 1, iz)) g.Y = iy + 1;
            else
            {
                mx = mz = 0;
                if ((g.Chew += Dt) > 1.5)
                {
                    g.Chew = 0;
                    var yy = World.Solid(nx, iy + 1, nz) ? iy + 1 : iy;
                    var i = World.At(nx, yy, nz);
                    if (World.Cells[i] != Blocks.Hearth)
                    {
                        World.Set(i, 0);
                        Burst(nx + .5, yy + .5, nz + .5, new Rgb(150, 90, 200), 6);
                        Sfx.PlayVaried(Sfx.Break, .4f);
                    }
                }
            }
        }
        g.X += mx;
        g.Z += mz;
        int fx = (int)Math.Floor(g.X), fy = (int)Math.Floor(g.Y + .01), fz = (int)Math.Floor(g.Z), drop = 0;
        while (drop < 8 && !World.Solid(fx, fy - 1 - drop, fz)) drop++;
        // They float over anything deeper, the well included.
        if (drop is > 0 and < 8) g.Y -= Math.Min(drop + g.Y - fy, 6 * Dt);
        foreach (var p in Players)
        {
            if (p.Safe > 0 || Far(g.X - p.X, g.Z - p.Z) > .9 || Math.Abs(g.Y + .6 - p.Y) > 1.5) continue;
            p.Safe = 2;
            Shove(p, p.X - g.X, p.Z - g.Z, 9);
            var lost = Math.Min(4, p.Items[0].Count);
            p.Items[0].Count -= lost;
            p.Say(lost > 0 ? $"LOST {lost} WALLS" : "OUCH!", new Rgb(255, 120, 200));
            Sfx.Play(Sfx.Hurt, .7f);
        }
    }
}
