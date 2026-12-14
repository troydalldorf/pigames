using System.Drawing;
using Core.Pinball;
using Core.Sounds;

namespace Stormhold;

/// <summary>
/// The rules that reward aiming and control: shot ladders and Storm Surge, combos that pay for switching shots,
/// steady hand (a cradle before the shot), the super skill shot, the tower gamble and the hurry-up after a mode.
/// </summary>
public sealed partial class StormholdGame
{
    // ----- shot ladders -----

    /// <summary>Each major shot climbs a ladder: every time it's made in a ball, it's worth more.</summary>
    internal static readonly int[] LadderValues = { 5000, 10000, 20000, 35000, 50000 };
    internal const int LadderTop = 4, Ladders = 6;
    /// <summary>Ladders: Skybridge, Gale, tower, ward stones, runes, the upper flipper's sky shot. Harder shots climb to more.</summary>
    private static readonly float[] LadderWeight = { 1f, 0.5f, 1f, 0.6f, 0.2f, 0.6f };
    internal static readonly string[] LadderName = { "SKYBRIDGE", "GALE", "TOWER", "WARDS", "RUNE", "SKY" };
    internal const int SurgeTicks = 30 * TicksPerSecond, SteadyHoldTicks = TicksPerSecond, SteadyTicks = 4 * TicksPerSecond;
    internal const int SuperSkillTicks = 6 * TicksPerSecond, SuperSkillAward = 25000;
    internal const int HurryTicks = 10 * TicksPerSecond, GambleChoiceTicks = 4 * TicksPerSecond, GambleTicks = 8 * TicksPerSecond;
    internal const int CircuitAward = 25000, StormriderAward = 100000;

    private readonly int[] ladder = new int[Ladders];
    /// <summary>The last ladder shot made: the same shot again pays a little and doesn't climb.</summary>
    private int lastLadder = -1;
    /// <summary>
    /// Whether a ball has been down at the flippers since the last aimed shot. An aimed shot (Skybridge, Gale,
    /// tower) only climbs and counts for combos when it was shot from the flippers: the Gale loop feeds the
    /// tower by itself, and a fed shot is worth a flat 1000.
    /// </summary>
    private bool fromFlippers = true;
    private readonly List<int> comboShots = new();
    private int surgeTicks, steadyHeld, steadyTicks, superSkillTicks, hurryTicks, hurryStart, sweepTicks;
    private bool steadyArmed;
    private Shot hurryShot;
    /// <summary>The tower gamble: an award on offer, which choice is showing (0 take, 1 risk), and a risked award riding on the Skybridge.</summary>
    private int gambleOffer, gambleChoice, gambleChoiceTicks, gambleRisk, gambleTicks;

    internal static int LadderOf(Shot s) => s == Shot.Sky ? 5 : s >= Shot.Rune0 ? 4 : (int)s;
    internal int LadderLevel(int i) => ladder[i];
    internal int LastLadder => lastLadder;
    /// <summary>For the sim: the ladder levels, and whether a ball has come from the flippers.</summary>
    internal int[] LadderLevels => ladder;
    internal bool FromFlippers { get => fromFlippers; set => fromFlippers = value; }
    internal bool Surge => surgeTicks > 0;
    internal bool SteadyArmed => steadyArmed;
    internal bool Steady => steadyTicks > 0;
    internal bool SuperSkill => superSkillTicks > 0;
    internal bool HurryOn => hurryTicks > 0;
    internal Shot HurryShot => hurryShot;
    internal int HurryValue => Math.Max(5000, (25000 - (HurryTicks - hurryTicks) * 2000 / TicksPerSecond) / 1000 * 1000);
    internal bool GambleOffered => gambleOffer > 0;
    internal int GambleOffer => gambleOffer;
    internal int GambleChoice => gambleChoice;
    internal bool Gambling => gambleTicks > 0;
    internal int GambleRisk => gambleRisk;
    /// <summary>The ball is held while the player decides something: a mode at the tower, or the gamble.</summary>
    internal bool Choosing => selecting >= 0 || gambleOffer > 0;
    internal bool Sweeping => sweepTicks > 0;

    /// <summary>
    /// A major shot was made. It pays its ladder value (doubled by steady hand), climbs the ladder, counts for
    /// combos, collects a hurry-up or a gamble riding on it, and lights Storm Surge when every ladder is at the top.
    /// </summary>
    private void LadderShot(Shot s)
    {
        var i = LadderOf(s);
        // The aimed shots: Skybridge, Gale, tower and the sky shot. Targets are hit too easily in bursts to count.
        var aimed = i <= 2 || i == 5;
        var fed = aimed && !fromFlippers;
        if (aimed) fromFlippers = false;
        // A ladder climbs only when the player comes back to it from another shot: repeats pay a flat 1000.
        var repeat = i == lastLadder || fed;
        lastLadder = i;
        var value = repeat ? 1000 : (int)(LadderValues[ladder[i]] * LadderWeight[i]) / 100 * 100;
        if (Steady)
        {
            value *= 2;
            steadyTicks = 0;
            Show("STEADY X2", Color.LightGreen, 60);
            Sfx.Play(Sfx.Coin, 0.7f);
        }
        Score(value, "Ladder " + LadderName[i]);
        if (!repeat && ladder[i] < LadderTop && ++ladder[i] == LadderTop) Show(LadderName[i] + " MAX", Gold, 70);

        if (hurryTicks > 0 && hurryShot == s)
        {
            var h = HurryValue;
            hurryTicks = 0;
            Score(h, "Hurry");
            Sfx.Play(Sfx.Bonus);
            Show($"HURRY {h / 1000}K", Gold, 90);
        }
        if (gambleTicks > 0 && s == Shot.Skybridge)
        {
            gambleTicks = 0;
            Score(gambleRisk * 2, "Gamble");
            Sfx.Play(Sfx.BigClear, 0.8f);
            Show($"DOUBLED {gambleRisk * 2 / 1000}K", Color.White, 110);
            Flash(0.6f, Color.White);
            gambleRisk = 0;
        }
        if (superSkillTicks > 0 && s == Shot.Skybridge)
        {
            superSkillTicks = 0;
            Score(SuperSkillAward, "SuperSkill");
            ladder[0] = Math.Max(ladder[0], 2);
            Sfx.Play(Sfx.Bonus);
            Show("SUPER SKILL", Color.White, 100);
        }

        // Combos: another aimed shot (Skybridge, Gale, tower) within five seconds. A different shot pays double a
        // repeat. Targets climb their ladders but don't count toward combos: they're hit too easily in bursts.
        if (!aimed || fed) { CheckSurge(); return; }
        if (ComboOpen && comboShots.Count > 0 && comboShots[^1] == i)
        {
            // The same shot again keeps the combo alive but doesn't grow it.
            Score(5000, "Combo");
        }
        else if (ComboOpen)
        {
            combo = Math.Min(combo + 1, 6);
            Score(10000 * combo * (s == Shot.Skybridge && BoltLit ? 2 : 1), "Combo");
            Sfx.Play(Sfx.Combo, pitch: 0.9f + Math.Min(combo, 8) * 0.1f);
            comboShots.Add(i);
            if (comboShots.Count >= 3 && comboShots.TakeLast(3).Distinct().Count() == 3)
            {
                Score(StormriderAward, "Stormrider");
                Show("STORMRIDER", Color.White, 120);
                Sfx.Play(Sfx.BigClear);
                comboShots.Clear();
                comboShots.Add(i);
            }
            else if (comboShots.Count >= 3 && comboShots[^3] == 0 && comboShots[^2] == 1 && comboShots[^1] == 0)
            {
                Score(CircuitAward, "Circuit");
                Show("STORM CIRCUIT", Gold, 90);
                Sfx.Play(Sfx.Bonus, 0.8f);
            }
            else Show($"COMBO {combo + 1}", Gold, 60);
        }
        else
        {
            combo = 0;
            comboShots.Clear();
            comboShots.Add(i);
        }
        lastRampTick = tick;
        CheckSurge();
    }

    private void CheckSurge()
    {
        if (!Surge && ladder.All(l => l == LadderTop))
        {
            surgeTicks = SurgeTicks;
            Array.Clear(ladder);
            sweepTicks = 90;
            Sfx.Play(Sfx.LevelUp);
            Show("STORM SURGE", Color.White, 120);
            TempestFx();
        }
    }

    /// <summary>A mode was won on <paramref name="s"/>: that shot lights a short hurry-up, falling from 25000.</summary>
    private void StartHurry(Shot s)
    {
        hurryShot = s >= Shot.Rune0 ? Shot.Gale : s;
        hurryTicks = HurryTicks;
    }

    // ----- steady hand -----

    /// <summary>
    /// A ball held still on a raised flipper for a second arms steady hand (the flipper glows). When the ball
    /// is shot off, the next major shot within four seconds pays double.
    /// </summary>
    private void StepSteady()
    {
        var cradled = false;
        foreach (var b in Balls)
        {
            if (b.Frozen || b.Rail != null || b.Speed > 20) continue;
            foreach (var f in new[] { Table.Left, Table.Right })
                if (f.Held && f.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 3) cradled = true;
        }
        if (cradled)
        {
            if (++steadyHeld == SteadyHoldTicks && !steadyArmed)
            {
                steadyArmed = true;
                Sfx.Play(Sfx.Tick, 0.7f, 1.4f);
            }
            return;
        }
        steadyHeld = 0;
        if (!steadyArmed) return;
        // The cradled ball has been shot: open the window once it is on its way up the table.
        if (Balls.Any(b => !b.Frozen && b.Vy < -800))
        {
            steadyArmed = false;
            steadyTicks = SteadyTicks;
        }
        else if (Balls.All(b => b.Frozen || b.Y > 820)) steadyArmed = false;
    }

    // ----- the tower gamble -----

    /// <summary>The tower holds the ball and offers a points award: take it, or risk it on the Skybridge for double.</summary>
    private void OfferGamble(int amount)
    {
        gambleOffer = amount;
        gambleChoice = 0;
        gambleChoiceTicks = GambleChoiceTicks;
        saucerHold = int.MaxValue;
        Sfx.Play(Sfx.Select, 0.8f);
    }

    private void StepGambleChoice(Seat seat, bool leftPressed, bool rightPressed)
    {
        if (leftPressed || rightPressed)
        {
            gambleChoice = 1 - gambleChoice;
            Sfx.Play(Sfx.Tick, 0.7f, gambleChoice == 0 ? 0.9f : 1.2f);
        }
        if (!seat.ActionPressed && --gambleChoiceTicks > 0) return;
        if (gambleChoice == 0 || Tempest)
        {
            Score(gambleOffer);
            Show($"TAKE {gambleOffer / 1000}K", Gold, 70);
        }
        else
        {
            gambleRisk = gambleOffer;
            gambleTicks = GambleTicks;
            Sfx.Play(Sfx.Warning, 0.7f);
            Show("DOUBLE IT", Color.White, 90);
        }
        gambleOffer = 0;
        saucerHold = 30;
    }

    /// <summary>Per-tick timers for the skill rules, while the ball is in play.</summary>
    private void StepSkill()
    {
        if (surgeTicks > 0 && --surgeTicks == 0) Show("SURGE OVER", BoltColor, 60);
        if (steadyTicks > 0) steadyTicks--;
        if (superSkillTicks > 0) superSkillTicks--;
        if (sweepTicks > 0) sweepTicks--;
        if (hurryTicks > 0 && --hurryTicks == 0) Sfx.Play(Sfx.PowerDown, 0.5f);
        if (gambleTicks > 0 && --gambleTicks == 0)
        {
            gambleRisk = 0;
            Sfx.Play(Sfx.PowerDown);
            Show("LOST IT", Color.Orange, 90);
        }
        StepSteady();
        if (Balls.Any(b => !b.Frozen && b.Rail == null && b.Y > 690)) fromFlippers = true;
    }

    /// <summary>A fresh ball: ladders, combos and the skill timers start again.</summary>
    private void ResetSkill()
    {
        Array.Clear(ladder);
        lastLadder = -1;
        fromFlippers = true;
        comboShots.Clear();
        surgeTicks = steadyHeld = steadyTicks = superSkillTicks = hurryTicks = sweepTicks = 0;
        steadyArmed = false;
        gambleOffer = gambleRisk = gambleTicks = 0;
    }
}
