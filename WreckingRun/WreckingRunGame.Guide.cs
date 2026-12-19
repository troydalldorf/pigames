using WreckingRun.Bits;

namespace WreckingRun;

/// <summary>
/// The first raid shows the way: what to hit next flashes, and each seat is told its own job, since
/// the cannon breaks things and the fast gun doesn't. The words come back if nothing changes for a while.
/// </summary>
public sealed partial class WreckingRunGame
{
    private const int HintTicks = 270, HintAgain = 900;

    public enum Step { None, Gate, Chimney, Radar }

    private Step step;
    private int stepTicks;

    /// <summary>What the first raid is pointing at now.</summary>
    public Step GuideStep => step;

    private Step NextStep()
    {
        if (Yard.Raid > 0 || phase != Phase.Play || Yard.Won) return Step.None;
        if (Yard.Falls.Any(f => f.Building.Kind is BuildingKind.Chimney or BuildingKind.Radar)) return Step.None;
        // The gate is open once a buggy fits through.
        var open = false;
        for (var y = 29; y <= 34; y++) open |= Yard.Fits(14, y, 2) && Yard.Fits(15, y, 2);
        if (!open && Yard.Drivers.All(d => d.X < 16)) return Step.Gate;
        return Yard[BuildingKind.Chimney].Dead ? Step.Radar : Step.Chimney;
    }

    private void StepGuide()
    {
        var next = NextStep();
        stepTicks = next == step ? stepTicks + 1 : 0;
        step = next;
    }

    /// <summary>Flashes whatever has to break next.</summary>
    private void DrawGuide()
    {
        if (step == Step.None || tick % 40 >= 22) return;
        if (step == Step.Gate)
        {
            for (var y = 28; y <= 35; y++) for (var x = 14; x <= 15; x++) if (Yard.SolidAt(x, y)) Put(x, y, Gold);
            return;
        }
        var b = Yard[step == Step.Chimney ? BuildingKind.Chimney : BuildingKind.Radar];
        // The chimney's far side drops it on the radar; the radar can go over whichever side is weakest.
        int Left(int k) => Math.Max(0, b.Posts[k]);
        var (p, q) = step == Step.Chimney ? (1, 3) : new[] { (0, 1), (2, 3), (0, 2), (1, 3) }.MinBy(s => Left(s.Item1) + Left(s.Item2));
        foreach (var k in new[] { p, q })
        {
            if (b.Posts[k] <= 0) continue;
            int px = b.X + (k % 2 == 1 ? b.W - 2 : 0), py = b.Y + (k >= 2 ? b.H - 2 : 0);
            for (var j = 0; j < 2; j++) for (var i = 0; i < 2; i++) Put(px + i, py + j, Gold);
        }
    }

    /// <summary>The two lines for a seat, or null while there's nothing to say.</summary>
    private (string Top, string Bottom)? HintFor(int seat)
    {
        if (step == Step.None || stepTicks % HintAgain >= HintTicks) return null;
        if (Yard.Drivers[seat].FastGun) return step == Step.Gate ? ("FOLLOW THE", "CANNON IN") : ("SHOOT TROOPS", "COVER CANNON");
        return step == Step.Gate ? ("RED: SHOOT", "THE GATE") : ("SHOOT THE", "FLASHING POSTS");
    }
}
