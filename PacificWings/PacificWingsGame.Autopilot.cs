using Core;
using PacificWings.Bits;

namespace PacificWings;

public sealed partial class PacificWingsGame
{
    private int pilotStep;

    /// <summary>For sims: where the game is and what's left in the wave.</summary>
    public string Status => $"{string.Join(",", Friendly.Log.Select(k => k.Key + "=" + k.Value))} sector {sector.Number} sortie {sortie} wave {waveIndex} {phase} lives {player.Lives} torps {player.Torpedoes} " +
        string.Join(",", wave.Enemies.Select(e => $"{e.Kind}@{e.X},{e.Y}{(e.Shielded ? "S" : "")}"));

    /// <summary>For sims: the player and nearby enemy bullets.</summary>
    public string Near => $"P{player.X},{player.Y} hi={player.High} " + string.Join(" ", hostileFire
        .Where(b => Math.Abs(b.X - player.X) < 10 && Math.Abs(b.Y - player.Y) < 14).Select(b => $"b{b.Fx:0.0},{b.Fy:0.0}v{b.Dx:0.00},{b.Dy:0.00}"));

    /// <summary>For sims: what has downed the plane, by cause.</summary>
    public Dictionary<string, int> Deaths { get; } = new();

    /// <summary>For sims: start straight at a sector (1 to 7), as the picker would.</summary>
    public void StartAtSector(int number)
    {
        if (number <= 1) return;
        StartSector(number, false);
    }

    /// <summary>
    /// A competent but imperfect pilot, for sims. It dives for ground, deep and hull targets and
    /// fires torpedoes when one is lined up, stays high for aircraft, dodges shots and hazards
    /// a few pixels ahead, follows the carrier's deck, and always takes a continue.
    /// <paramref name="jitter"/> varies its aim between runs.
    /// </summary>
    public (JoystickDirection Stick, Buttons Buttons) Autopilot(Random jitter)
    {
        pilotStep++;
        switch (phase)
        {
            case Phase.Picker or Phase.Continue:
                return (JoystickDirection.None, pilotStep % 2 == 0 ? Buttons.Green : Buttons.None);
            case Phase.Landing when landing != null:
                return (Toward(landing.CarrierX - player.X, 0), Buttons.None);
            case not Phase.Flying:
                return (JoystickDirection.None, Buttons.None);
        }

        var homeY = player.Reversed ? 12f : 57f;
        float tx = 32 + 14 * MathF.Sin(pilotStep / 50f), ty = homeY;
        var dive = false;
        bool Before(Enemy e) => player.Reversed ? e.Y > player.Y + 2 : e.Y < player.Y - 2;

        var visible = wave.Enemies.Where(e => !e.Gone && e.Y > 8 && e.Y < 62 && e.X > 0 && e.X < 64).ToList();
        var low = visible.Where(e => Before(e) &&
            (e.Layer == Layer.Ground && !e.Shielded || e.Layer == Layer.Deep && player.Torpedoes > 0 ||
             e.Layer == Layer.Hull && !e.Shielded && player.Torpedoes > 0)).ToList();
        var air = visible.Where(e => e.Airborne).ToList();
        var surface = visible.Where(e => e.Layer == Layer.Surface && Before(e)).ToList();
        if (low.Count > 0 && (air.Count == 0 || air.All(a => MathF.Abs(a.Y - player.Y) > 18)))
        {
            var t = low.OrderBy(e => MathF.Abs(e.X - player.X)).First();
            tx = t.X;
            dive = true;
        }
        else if (air.Count > 0)
        {
            var t = air.OrderBy(e => MathF.Abs(e.X - player.X) + MathF.Abs(e.Y - player.Y) * 0.3f).First();
            tx = t.X + (float)(jitter.NextDouble() - 0.5) * 3;
        }
        else if (surface.Count > 0) tx = surface.OrderBy(e => MathF.Abs(e.X - player.X)).First().X;
        if (sector.Convoy)
        {
            var bomber = air.Where(e => e.Kind == EnemyKind.DiveBomber).OrderByDescending(e => e.Y).FirstOrDefault();
            if (bomber != null)
            {
                tx = bomber.X;
                dive = false;
            }
            else
            {
                var boat = visible.FirstOrDefault(e => e.Kind == EnemyKind.TorpedoBoat);
                if (boat != null)
                {
                    tx = boat.X + (boat.X < 32 ? 4 : -4);
                    ty = boat.Y + 10;
                }
            }
        }

        // Hazards: flak and beams send it low, spouts keep it high, lava gets a wide berth.
        foreach (var h in hazards)
        {
            if (h.Kind == HazardKind.Flak) dive = true;
            if (h.Kind == HazardKind.Spout && MathF.Abs(h.Y - player.Y) < 12 && MathF.Abs(h.X - player.X) < 8) dive = false;
            if (h.Kind == HazardKind.Lava)
            {
                var (bx, by) = h.LavaBall;
                if (h.Progress > 0.35f && h.Progress < 0.7f && MathF.Abs(bx - player.X) < 7 && MathF.Abs(by - player.Y) < 7) dive = true;
                if (h.Progress > 0.7f && MathF.Abs(h.ToX - player.X) < 7 && MathF.Abs(h.ToY - player.Y) < 7)
                {
                    tx = player.X + (player.X < h.ToX ? -10 : 10);
                    dive = false;
                }
            }
        }
        if (wave.Enemies.Any(e => e.Kind == EnemyKind.Searchlight && e.Lock > 0)) dive = true;

        // Pick the nearby column with the least danger: predicted bullet paths and planes about to ram.
        var bestX = tx;
        var best = float.MaxValue;
        for (int dx = -10; dx <= 10; dx += 2)
        {
            var px = Math.Clamp(player.X + dx, 5, 58);
            float danger = 0;
            var speed = player.High ? 1.7f : 1.2f;
            foreach (var b in hostileFire)
                for (int t = 1; t <= 16; t++)
                {
                    // Where the plane will be at step t on its way to this column, and where the bullet will be.
                    var at = player.X + Math.Sign(px - player.X) * MathF.Min(MathF.Abs(px - player.X), speed * t);
                    float bx = b.Fx + b.Dx * t, by = b.Fy + b.Dy * t;
                    if (MathF.Abs(bx - at) < 2.5f && MathF.Abs(by - player.Y) < 3.5f) danger += 40 - t;
                }
            if (!dive)
                foreach (var e in air)
                    if (MathF.Abs(e.X - px) < e.Width / 2 + 3 && MathF.Abs(e.Y - player.Y) < 14) danger += 30;
            foreach (var h in hazards)
                if (h.Kind == HazardKind.Lava && MathF.Abs(h.ToX - px) < 6 && MathF.Abs(h.ToY - player.Y) < 6) danger += 25;
            danger += MathF.Abs(px - tx) * 0.6f;
            if (danger < best)
            {
                best = danger;
                bestX = px;
            }
        }
        tx = bestX;

        var fire = dive && player.OnDeck && LinedUp() && pilotStep % 2 == 0;
        var stick = Toward(tx - player.X, ty - player.Y);
        return (stick, (dive ? Buttons.Green : Buttons.None) | (fire ? Buttons.Red : Buttons.None));
    }

    private static JoystickDirection Toward(float dx, float dy)
    {
        var d = JoystickDirection.None;
        if (dx > 1.5f) d |= JoystickDirection.Right;
        if (dx < -1.5f) d |= JoystickDirection.Left;
        if (dy > 1.5f) d |= JoystickDirection.Down;
        if (dy < -1.5f) d |= JoystickDirection.Up;
        return d;
    }
}
