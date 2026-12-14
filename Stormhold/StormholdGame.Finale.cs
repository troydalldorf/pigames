using System.Drawing;
using Core.Effects;
using Core.Pinball;
using Core.Sounds;

namespace Stormhold;

/// <summary>
/// The table's newer parts and its finale: the upper flipper's sky shot, the Vault behind the ward stones,
/// Stormbreak (the wizard mode) and the magnet in the storm eye.
/// </summary>
public sealed partial class StormholdGame
{
    internal const int VaultOpenTicks = 20 * TicksPerSecond, VaultHoldTicks = 50, SkyWindowTicks = 90;
    internal const int StormbreakStrikes = 10, StormbreakFinal = 1000000, MagnetHoldTicks = 50;

    private bool vaultOpen;
    private int vaultTicks, vaultHold, vaultCool, upperHitTick = -10000;
    private PinBall? vaultBall, skyBall;
    private bool stormbreak;
    private int strikes;
    private PinBall? magnetBall;
    private int magnetHold, magnetCool;

    internal bool VaultOpen => vaultOpen;
    internal bool Stormbreak => stormbreak;
    internal int Strikes => strikes;
    internal bool Magnetised => magnetBall != null;
    /// <summary>Stormbreak is lit at the tower once the player has been Storm Master and played an Eye of the Storm.</summary>
    internal bool StormbreakLit => Up.StormMasters > 0 && Up.EyesDone > 0 && !stormbreak && !Tempest;

    // ----- the upper flipper's sky shot -----

    /// <summary>
    /// Remembers when the upper flipper last struck a ball. A ball it sends over the top arch (an orbit round the
    /// top of the table) within a second and a half is the sky shot.
    /// </summary>
    private void WatchUpper(PinBall b)
    {
        var f = Table.Upper;
        if (f.Held && MathF.Abs(f.Omega) > 1 && f.Distance(b.X, b.Y, out _, out _, out _) < PinBall.Radius + 3)
        {
            upperHitTick = tick;
            skyBall = b;
        }
        else if (b == skyBall && b.Rail == null && b.Y < SkyLine && tick - upperHitTick < SkyWindowTicks) SkyShot();
    }

    private const float SkyLine = 90;

    private void SkyShot()
    {
        upperHitTick = -10000;
        skyBall = null;
        Show("SKY SHOT", BoltColor, 60);
        if (stormbreak) { StormbreakShot(Shot.Sky); return; }
        LadderShot(Shot.Sky);
    }

    // ----- the Vault -----

    private void OpenVault()
    {
        vaultOpen = true;
        vaultTicks = VaultOpenTicks;
        dropReset = 0;
        Sfx.Play(Sfx.PowerUp, 0.6f, 0.8f);
        Show("VAULT OPEN", Gold, 70);
    }

    private void CloseVault()
    {
        vaultOpen = false;
        vaultTicks = 0;
        // The stones rise again a moment later.
        dropReset = TicksPerSecond;
    }

    /// <summary>The scoop faces the flippers: only a ball travelling up the table goes in.</summary>
    private bool InVault(PinBall b) =>
        vaultOpen && vaultBall == null && vaultCool <= 0 && b.Rail == null && !b.Frozen && b.Vy < -300 &&
        (b.X - Table.Vault.X) * (b.X - Table.Vault.X) + (b.Y - Table.Vault.Y) * (b.Y - Table.Vault.Y) < Table.VaultRadius * Table.VaultRadius;

    private void CatchVault(PinBall b)
    {
        vaultBall = b;
        b.Frozen = true;
        (b.X, b.Y) = Table.Vault;
        b.Vx = b.Vy = b.RollX = b.RollY = 0;
        vaultHold = VaultHoldTicks;
        Sfx.Play(StormholdSounds.Toll, 0.8f, 1.3f);
        VaultFx();
        fromFlippers = false;
        CloseVault();
        if (stormbreak) { StormbreakShot(Shot.Wards); return; }
        if (ModeShot(Shot.Wards)) return;
        if (Tempest) { TempestShot(Shot.Wards); return; }
        // The Vault pays out half of what every ladder's current rung is worth: climb the ladders, then come here.
        // (It never locks: straight up from the flippers is too easy a shot to start Tempest with.)
        var payout = 0;
        for (var i = 0; i < Ladders; i++) payout += (int)(LadderValues[ladder[i]] * LadderWeight[i]);
        // Half of it, rounded to the thousand.
        payout = payout / 2 / 1000 * 1000;
        Score(payout, "Vault");
        Show($"VAULT {payout / 1000}K", Gold, 90);
    }

    private void ReleaseVault()
    {
        var b = vaultBall!;
        vaultBall = null;
        vaultCool = 30;
        b.Frozen = false;
        // Kicked straight up into the right-hand storm cell, so it comes back down through the cells rather than
        // down the left wall into the outlane.
        b.Vx = b.RollX = 100 + (float)(random.NextDouble() - 0.5) * 200;
        b.Vy = b.RollY = -1900;
        Sfx.Play(Sfx.HeavyShot, 0.7f);
    }

    /// <summary>Per tick: the Vault's timer and its kick-out, the magnet's hold.</summary>
    private void StepTable()
    {
        if (vaultCool > 0) vaultCool--;
        if (vaultBall != null && --vaultHold <= 0) ReleaseVault();
        if (vaultOpen && --vaultTicks <= 0)
        {
            CloseVault();
            Show("VAULT SHUT", Color.Gray, 50);
        }
        if (magnetCool > 0) magnetCool--;
        if (magnetBall != null && --magnetHold <= 0) Fling();
    }

    // ----- Stormbreak -----

    private void StartStormbreak()
    {
        if (Running != Mission.None) FailMission();
        stormbreak = true;
        strikes = 0;
        autoLaunch = 3;
        autoLaunchTimer = 20;
        saver = 20 * TicksPerSecond;
        saveAvailable = true;
        sweepTicks = 120;
        Sfx.Play(Sfx.Warning);
        Sfx.Play(StormholdSounds.Thunder);
        Show("STORMBREAK", Color.White, 150);
        TempestFx();
        SuperFx();
    }

    /// <summary>In Stormbreak every major shot is lit: each strike is worth more, and the tenth breaks the storm.</summary>
    private void StormbreakShot(Shot s)
    {
        strikes++;
        var award = 50000 + 25000 * Math.Min(strikes, StormbreakStrikes);
        Score(award, "Stormbreak");
        ShotMadeFx(s);
        StrikeFx(s);
        if (strikes == StormbreakStrikes)
        {
            Score(StormbreakFinal, "Stormbreak");
            Show("STORM BROKEN", Color.White, 200);
            Sfx.Play(Sfx.BigClear);
            SuperFx();
            sweepTicks = 150;
        }
        else Show($"STRIKE {strikes}", Color.White, 50);
    }

    private void EndStormbreak()
    {
        stormbreak = false;
        autoLaunch = 0;
        Up.StormMasters = 0;
        Up.EyesDone = 0;
        Sfx.Play(Sfx.PowerDown);
        Show(strikes >= StormbreakStrikes ? "LEGEND" : "STORM HOLDS", RuneColor, 120);
    }

    // ----- the Eye magnet -----

    /// <summary>In Eye of the Storm, a ball crossing the eye is caught, spun and flung back up the table.</summary>
    private bool MagnetCatches(PinBall b) =>
        Eye && magnetBall == null && magnetCool <= 0 && b.Rail == null && !b.Frozen &&
        (b.X - Table.EyeCentre.X) * (b.X - Table.EyeCentre.X) + (b.Y - Table.EyeCentre.Y) * (b.Y - Table.EyeCentre.Y) < 26 * 26;

    private void Grab(PinBall b)
    {
        magnetBall = b;
        b.Frozen = true;
        (b.X, b.Y) = Table.EyeCentre;
        b.Vx = b.Vy = b.RollX = b.RollY = 0;
        magnetHold = MagnetHoldTicks;
        Score(10000, "Magnet");
        Sfx.Play(Sfx.Zap, 0.8f);
        Show("MAGNET", RuneColor, 50);
    }

    private void Fling()
    {
        var b = magnetBall!;
        magnetBall = null;
        magnetCool = 90;
        b.Frozen = false;
        // Up the table, somewhere between the top-left and the top-right.
        var a = (-120 + random.Next(60)) * MathF.PI / 180;
        b.Vx = b.RollX = MathF.Cos(a) * 2600;
        b.Vy = b.RollY = MathF.Sin(a) * 2600;
        Sfx.Play(Sfx.Launch, 0.8f);
        MagnetFx(b);
    }

    private void ResetTable()
    {
        // A Vault left open when the ball ends shuts, and its stones stand up for the next ball.
        if (vaultOpen) ResetDrops();
        vaultOpen = false;
        vaultTicks = vaultHold = vaultCool = magnetHold = magnetCool = 0;
        vaultBall = magnetBall = skyBall = null;
        stormbreak = false;
        upperHitTick = -10000;
    }
}
