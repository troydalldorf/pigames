using System.Numerics;
using Core.Sounds;

namespace Round42;

public sealed partial class Round42Game
{
    private enum Formation { Wedge, Helix, Pincer, Crown, Crosswind, Orbit }
    private static readonly string[] Callsigns = { "SPEARHEAD", "HELIX", "PINCER", "CROWN", "CROSSWIND", "ORBIT" };
    private int formationIndex;
    private Alien? gunner;
    private string EncounterName => IsWarp ? "THREAD THE GAPS" : IsBoss ? round switch
    {
        13 => "GLASS MOTH", 27 => "SUN EATER", _ => "THE LAST STAR"
    } : Callsigns[formationIndex];

    private sealed class Alien
    {
        public Vector2 Pos, DiveOrigin;
        public int Slot, Kind, Hp, Flash, DiveTime;
        public float DiveAim;
    }

    private void BuildFleet()
    {
        if (IsBoss)
        {
            fleet.Add(new Alien { Pos = new(32, 19), Hp = BossHealth, Kind = round == 13 ? 0 : round == 27 ? 1 : 2 });
            return;
        }

        formationIndex = (round - 1 + round / 4) % Callsigns.Length;
        int count = 8 + round % 3 + round / 7;
        for (int i = 0; i < count; i++)
        {
            int kind = (i / 3 + round - 1) % 3;
            var alien = new Alien { Slot = i, Kind = kind, Hp = round >= 9 && kind == 2 ? 2 : 1 };
            alien.Pos = FormationPoint(i);
            fleet.Add(alien);
        }
    }

    private Vector2 FormationPoint(int slot)
    {
        int col = slot % 5, row = slot / 5;
        float x = 10 + col * 10.5f, y = 15 + row * 7;
        float wave = MathF.Sin(orbit + slot * 0.57f);
        return (Formation)formationIndex switch
        {
            Formation.Wedge => new(x + 5 * MathF.Sin(orbit), y + 5 - 2 * Math.Abs(col - 2)),
            Formation.Helix => new(x + 5 * wave, y + 4 * MathF.Cos(orbit + col)),
            Formation.Pincer => new(x + (col < 2 ? 1 : -1) * 5 * MathF.Cos(orbit), y + 4 * wave),
            Formation.Crown => new(x + 4 * wave, y + 4 * MathF.Abs(col - 2) + 2 * MathF.Cos(orbit)),
            Formation.Crosswind => new(x + 6 * MathF.Sin(orbit + row * 2), y + 2 * wave),
            _ => new(32 + (20 - row * 3) * MathF.Cos(orbit + slot * 2.4f),
                     24 + (10 + row) * MathF.Sin(orbit + slot * 2.4f))
        };
    }

    private void FlyFleet()
    {
        if (IsBoss)
        {
            FlyBoss(fleet[0]);
            return;
        }
        orbit += (0.024f + round * 0.0007f) * (fleet.Count == 1 ? 2.8f : 1);
        int diveInterval = Math.Max(43, 115 - round * 2);
        if (age % diveInterval == 0)
        {
            var diver = fleet[(age / diveInterval * 7) % fleet.Count];
            if (diver.DiveTime == 0)
            {
                diver.DiveTime = 1;
                diver.DiveOrigin = diver.Pos;
                diver.DiveAim = ship.X;
            }
        }
        foreach (var a in fleet)
        {
            if (a.Flash > 0) a.Flash--;
            var home = FormationPoint(a.Slot);
            if (a.DiveTime > 0)
            {
                float t = a.DiveTime / 66f;
                float arc = MathF.Sin(MathF.PI * t);
                a.Pos = Vector2.Lerp(a.DiveOrigin, home, t);
                a.Pos.X += (a.DiveAim - a.Pos.X) * arc;
                a.Pos.Y += (53 - a.Pos.Y) * arc;
                if (++a.DiveTime > 66) a.DiveTime = 0;
            }
            else a.Pos = home;
            if (Vector2.DistanceSquared(a.Pos, ship) < 13) HitShip();
            if (phase == Phase.Lost) return;
        }
        int interval = Math.Max(20, 47 - round * 2 / 3);
        if (age % interval == interval - 8)
            gunner = fleet[(age / interval * 3 + age / 90) % fleet.Count];
        if (age % interval == 0 && gunner != null)
        {
            var aim = ship - gunner.Pos;
            if (aim.LengthSquared() < 1) aim = Vector2.UnitY;
            shots.Add(new Shot(gunner.Pos, Vector2.Normalize(aim) * (0.68f + round * 0.011f)));
            Sfx.PlayVaried(Sfx.EnemyShot, 0.35f);
            gunner = null;
        }
    }

    private int BossHealth => round == 13 ? 22 : round == 27 ? 32 : 42;
    private int laserX = -1;
    private int LaserTick => (age - 1) % 112;
    private bool LaserFiring => laserX >= 0 && LaserTick is >= 78 and < 88;

    private void FlyBoss(Alien boss)
    {
        if (boss.Flash > 0) boss.Flash--;
        bool enraged = boss.Hp * 2 <= BossHealth;
        orbit += enraged ? 0.056f : 0.035f;
        boss.Pos = new(32 + 19 * MathF.Sin(orbit), 21 + 4 * MathF.Sin(orbit * 2));
        if (LaserTick == 54) laserX = (int)MathF.Round(ship.X);
        if (LaserTick == 88) laserX = -1;
        if (LaserTick == 78 && laserX >= 0) LaserFireFx();
        if (LaserFiring) LaserBurnFx();
        if (LaserFiring && ship.Y >= boss.Pos.Y && MathF.Abs(ship.X - laserX) <= 2) HitShip();
        if (MathF.Abs(ship.X - boss.Pos.X) < 8 && MathF.Abs(ship.Y - boss.Pos.Y) < 5) HitShip();
        int interval = enraged ? 24 : 35;
        if (age % interval != 0) return;
        int width = round == LastRound ? 2 : 1;
        Sfx.PlayVaried(Sfx.HeavyShot, 0.4f);
        for (int lane = -width; lane <= width; lane++)
        {
            float drift = round == 27 ? 0.45f * MathF.Sin(orbit) : 0;
            shots.Add(new Shot(boss.Pos + new Vector2(lane * 2, 4), new(lane * 0.37f + drift, enraged ? 1.14f : 0.92f)));
        }
    }

    private sealed class Gate
    {
        public float Y = 8;
        public int Center, HalfWidth;
        public bool Passed, Exit;
    }

    private readonly List<Gate> gates = new();
    private int exitRetryAt;
    private int GateCount => 3 + round / 12;

    private void FlyWarp()
    {
        const int spacing = 36;
        var gateIndex = (age - 1) / spacing;
        bool retry = exitRetryAt == age;
        if (retry || ((age - 1) % spacing == 0 && gateIndex < GateCount))
        {
            gates.Add(new Gate
            {
                Center = 12 + (round * 3 + gateIndex * 21) % 40,
                HalfWidth = 10 - round / 12,
                Exit = retry || gateIndex == GateCount - 1
            });
        }
        foreach (var gate in gates)
        {
            gate.Y += 0.82f + round * 0.006f;
            if (gate.Passed || gate.Y < ship.Y - 1) continue;
            gate.Passed = true;
            if (Math.Abs(ship.X - gate.Center) <= gate.HalfWidth - 2)
            {
                Award(gate.Exit ? 300 : 65);
                GatePassFx(gate);
                Sfx.Play(Sfx.Coin, 0.5f);
                if (gate.Exit) ClearRound();
            }
            else
            {
                HitShip();
                if (phase == Phase.Lost) return;
                if (gate.Exit) exitRetryAt = age + 15;
            }
        }
        gates.RemoveAll(g => g.Y >= 57);
    }
}
