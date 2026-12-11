using System.Drawing;
using System.Numerics;
using Core.Effects;

namespace Round42;

// Effects only: nothing here changes where anything is or what it hits. Each hook is called by the
// game logic at the moment something already happens; hit-stop (big hits) is the one exception and
// it is off when Extras is.
public sealed partial class Round42Game
{
    private sealed class Flash
    {
        public float X, Y, Radius;
        public int Life;
        public Color Color;
    }

    private readonly Random fxRandom = new();
    private readonly Particles sparks = new(0f, 300);
    private readonly List<Ring> rings = new();
    private readonly List<(int Delay, Ring Ring)> queuedRings = new();
    private readonly List<Flash> flashes = new();
    private readonly FloatingText pops = new();
    private readonly Afterimage trails = new(0.32f);
    private readonly List<Lightning> bolts = new();
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly Fireworks fireworks = new();
    private readonly Sweep sweep = new() { Color = Color.FromArgb(120, 230, 255) };
    private int respawnBeam, supernova, bossEntry;
    private Alien? fallenBoss;
    private int fallenBossAge, fallenBossKind;
    private Vector2 fallenBossAt;

    private void UpdateFx()
    {
        sparks.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        for (var i = queuedRings.Count - 1; i >= 0; i--)
        {
            var (delay, ring) = queuedRings[i];
            if (delay <= 1)
            {
                rings.Add(ring);
                queuedRings.RemoveAt(i);
            }
            else queuedRings[i] = (delay - 1, ring);
        }
        foreach (var f in flashes) f.Life--;
        flashes.RemoveAll(f => f.Life <= 0);
        pops.Update();
        trails.Update();
        foreach (var b in bolts) b.Update();
        bolts.RemoveAll(b => !b.Active);
        shake.Update();
        sweep.Update();
        fireworks.Update();
        fireworks.Update(); // tuned for 60 steps a second
        if (respawnBeam > 0) respawnBeam--;
        if (supernova > 0) supernova--;
        if (fallenBoss != null) fallenBossAge++;
        UpdateQueuedBursts();
        if (!IsBoss)
            foreach (var a in fleet)
                if (a.DiveTime > 0) trails.Add((int)MathF.Round(a.Pos.X) - 1, (int)MathF.Round(a.Pos.Y) - 1, 3, 2, AlienColor(a), 6);

        // Hyperspace between rounds: the stars stretch out after a clear and settle on approach.
        space.Speed = phase switch
        {
            Phase.Cleared => 0.35f + Math.Min(age, 20) * 0.16f,
            Phase.Approach when !IsWarp => Math.Max(0.35f, 3.55f - age * 0.12f),
            _ => 0.35f,
        };
    }

    private void ClearFx()
    {
        sparks.Clear();
        debris.Clear();
        rings.Clear();
        queuedRings.Clear();
        flashes.Clear();
        pops.Clear();
        trails.Clear();
        bolts.Clear();
        shake.Stop();
        fireworks.Reset();
        respawnBeam = supernova = 0;
        fallenBoss = null;
        queuedBursts.Clear();
    }

    private void AddRing(Vector2 at, Color color, float maxRadius, float speed = 0.9f, int delay = 0)
    {
        var ring = new Ring(at.X, at.Y, speed, maxRadius) { Color = color, AltColor = ColorFx.Dim(color, 0.45f) };
        if (delay > 0) queuedRings.Add((delay, ring));
        else rings.Add(ring);
    }

    private void Bang(Vector2 at, float radius, Color? color = null, int life = 3) =>
        flashes.Add(new Flash { X = at.X, Y = at.Y, Radius = radius, Life = life, Color = color ?? Color.White });

    private void Spray(Vector2 at, Color color, int count, float speed, int life = 14)
    {
        for (var i = 0; i < count; i++)
        {
            var angle = (float)fxRandom.NextDouble() * MathF.Tau;
            var v = speed * (0.3f + 0.7f * (float)fxRandom.NextDouble());
            sparks.Add(at.X, at.Y, MathF.Cos(angle) * v, MathF.Sin(angle) * v, color, (int)(life * (0.6f + 0.4f * fxRandom.NextDouble())));
        }
    }

    private void Pop(string text, Vector2 at, Color color, int life = 26) =>
        pops.Add(text, at.X, Math.Clamp(at.Y, 9, 50), color, life);

    private void RoundStartFx()
    {
        bolts.Clear();
        fallenBoss = null;
        bossEntry = IsBoss ? 40 : 0;
        // The new fleet assembles out of sparks flung in from the edges while the round card shows.
        foreach (var a in fleet)
        {
            var home = FormationPoint(a.Slot);
            var edge = IsBoss ? new Vector2(home.X, -6) : new Vector2(fxRandom.Next(2) == 0 ? -4 : 68, 8 + fxRandom.Next(30));
            var color = AlienColor(a);
            for (var i = 0; i < (IsBoss ? 3 : 1); i++)
                debris.Fling(edge.X, edge.Y, home.X, home.Y, color, IsBoss ? 10 : 4,
                    () => Bang(home, IsBoss ? 3 : 1.5f, color, 2), spread: IsBoss ? 16 : 5);
        }
    }

    private void MuzzleFx() => Bang(ship - new Vector2(0, 5), 1.5f, Color.FromArgb(180, 240, 255), 2);

    private void ExhaustFx(Vector2 before)
    {
        if (before == ship) return;
        trails.Add((int)MathF.Round(before.X), (int)MathF.Round(before.Y) + 3, 1, 2, Amber, 5);
    }

    private void ChipFx(Vector2 at) => Spray(at, Color.White, 3, 0.7f, 6);

    private void KillFx(Alien alien, int points, bool divingBonus)
    {
        var color = AlienColor(alien);
        Bang(alien.Pos, 3);
        AddRing(alien.Pos, color, 8, 0.8f);
        Spray(alien.Pos, Color.White, 4, 1f, 10);
        Spray(alien.Pos, color, 6, 1.2f, 16);
        Pop($"+{points}", alien.Pos - new Vector2(0, 4), Color.WhiteSmoke);
        if (!divingBonus) return;
        Pop("X2", alien.Pos - new Vector2(0, 10), Amber);
        hitStop.Trigger(2);
    }

    private void PhasorFx(Vector2 target)
    {
        var bolt = new Lightning(ship.X, ship.Y - 3, target.X, target.Y)
        {
            Life = 9, GlowColor = Orchid, Forks = 2, Clip = new Rectangle(0, 7, 64, 50),
        };
        bolts.Add(bolt);
        Bang(target, 4, Color.FromArgb(240, 210, 255));
        Spray(target, Orchid, 10, 1.6f, 12);
        shake.Start(4);
    }

    private void ShipHitFx(bool final)
    {
        AddRing(ship, Ice, final ? 26 : 12, final ? 1.1f : 0.9f);
        Bang(ship, final ? 6 : 4);
        Spray(ship, Ice, final ? 20 : 10, 1.3f, 18);
        shake.Start(final ? 18 : 8, final ? 2 : 1);
        if (Extras) hitStop.Trigger(final ? 6 : 4);
        if (!final) respawnBeam = 12;
    }

    private void ExtraLifeFx()
    {
        Pop("1UP", ship - new Vector2(0, 9), Color.PaleGreen, 40);
        AddRing(ship, Color.PaleGreen, 14, 0.7f);
    }

    private void RoundClearFx(bool perfect)
    {
        if (round == LastRound)
        {
            fireworks.Celebrate(10, overTicks: 120, size: 0.8f, colors: new[] { Ice, Amber, Coral, Orchid, Color.White });
            return;
        }
        if (perfect && Extras)
        {
            // Under the clear banner, or above it after a boss (whose banner sits low).
            var y = IsBoss ? 30 : 44;
            Pop("PERFECT", new Vector2(32, y), Amber, 30);
            Pop("+500", new Vector2(32, y + 7), Color.WhiteSmoke, 30);
        }
    }

    private void GatePassFx(Gate gate)
    {
        var y = (int)gate.Y;
        var color = gate.Exit ? Ice : Orchid;
        Spray(new Vector2(gate.Center - gate.HalfWidth, y), color, 7, 1.2f, 14);
        Spray(new Vector2(gate.Center + gate.HalfWidth, y), color, 7, 1.2f, 14);
        Pop(gate.Exit ? "+300" : "+65", new Vector2(gate.Center, y - 9), Color.WhiteSmoke);
        if (!gate.Exit) return;
        AddRing(ship, Ice, 24, 1.2f);
        sweep.Start(56, 8, 16, 3);
    }

    private void LaserFireFx() => shake.Start(10, 1, sidewaysOnly: true);

    private void LaserBurnFx()
    {
        Spray(new Vector2(laserX, 55), Coral, 2, 0.9f, 8);
        if (age % 2 == 0) Spray(new Vector2(laserX, 55), Amber, 1, 0.6f, 6);
    }

    private void BossDownFx(Alien boss)
    {
        fallenBoss = boss;
        fallenBossAge = 0;
        fallenBossKind = boss.Kind;
        fallenBossAt = boss.Pos;
        laserX = -1;
        Pop("+900", boss.Pos - new Vector2(0, 9), Color.WhiteSmoke, 36);
        shake.Start(20, 2);
        if (Extras) hitStop.Trigger(6);
        var sprite = Titans[boss.Kind];
        switch (boss.Kind)
        {
            case 0:
                // Glass Moth: every pixel of it breaks off as a glinting shard.
                Bang(boss.Pos, 6);
                AddRing(boss.Pos, Ice, 26, 1f);
                AddRing(boss.Pos, Color.White, 18, 0.9f, delay: 6);
                for (var r = 0; r < sprite.Length; r++)
                for (var c = 0; c < sprite[r].Length; c++)
                {
                    if (sprite[r][c] == '.') continue;
                    float dx = c - sprite[r].Length / 2, dy = r - sprite.Length / 2;
                    debris.Add(boss.Pos.X + dx, boss.Pos.Y + dy, dx * 0.09f + Jitter(0.25f), dy * 0.12f - 0.35f + Jitter(0.25f),
                        sprite[r][c] == '2' ? Color.White : Color.FromArgb(150, 235, 255), 36 + fxRandom.Next(16));
                }
                break;
            case 1:
                // Sun Eater: it caves in on itself, then blows out.
                for (var i = 0; i < 10; i++)
                {
                    var a = i * MathF.Tau / 10;
                    var from = boss.Pos + new Vector2(MathF.Cos(a), MathF.Sin(a)) * 20;
                    debris.Fling(from.X, from.Y, boss.Pos.X, boss.Pos.Y, i % 2 == 0 ? Amber : Coral, 3, spread: 2);
                }
                AddRing(boss.Pos, Amber, 30, 1.1f, delay: 12);
                AddRing(boss.Pos, Coral, 22, 0.9f, delay: 16);
                queuedBursts.Add((13, boss.Pos));
                break;
            default:
                // The Last Star: a supernova into the finale's fireworks.
                supernova = 10;
                AddRing(boss.Pos, Color.White, 34, 1.3f);
                AddRing(boss.Pos, Amber, 30, 1.1f, delay: 5);
                AddRing(boss.Pos, Coral, 26, 0.9f, delay: 10);
                foreach (var c in new[] { Color.White, Amber, Ice, Coral }) Spray(boss.Pos, c, 14, 1.8f, 40);
                break;
        }
    }

    private readonly List<(int Delay, Vector2 At)> queuedBursts = new();

    private void UpdateQueuedBursts()
    {
        for (var i = queuedBursts.Count - 1; i >= 0; i--)
        {
            var (delay, at) = queuedBursts[i];
            if (--delay > 0)
            {
                queuedBursts[i] = (delay, at);
                continue;
            }
            queuedBursts.RemoveAt(i);
            Bang(at, 6, Color.FromArgb(255, 230, 170), 4);
            Spray(at, Amber, 18, 1.8f, 30);
            Spray(at, Color.White, 8, 1.2f, 16);
        }
    }

    private float Jitter(float amount) => ((float)fxRandom.NextDouble() * 2 - 1) * amount;
}
