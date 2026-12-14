using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Pinball;
using Core.Sounds;

namespace Stormhold;

public sealed partial class StormholdGame
{
    // The top six rows hold the score; the table scrolls in the 58 rows below.
    internal const int HudHeight = 6, ViewHeight = 64 - HudHeight;
    internal static readonly Color Gold = Color.FromArgb(255, 205, 100);
    internal static readonly Color BoltColor = Color.FromArgb(150, 232, 255);
    internal static readonly Color RuneColor = Color.FromArgb(185, 168, 255);
    private static readonly Color P1Color = Color.FromArgb(120, 220, 255);
    private static readonly Color P2Color = Color.FromArgb(255, 140, 210);
    private static readonly Rgb LampGold = Rgb.Hex("#ffd36a"), LampGoldOff = Rgb.Hex("#3a321d");
    private static readonly Rgb Ice = Rgb.Hex("#3fc6ee"), White = Rgb.Hex("#f2fdff"), Violet = Rgb.Hex("#b9a8ff"), VioletOff = Rgb.Hex("#3a3170");
    private static readonly Rgb Steel = Rgb.Hex("#c9d3da"), Green = Rgb.Hex("#6cf08c"), GreenOff = Rgb.Hex("#173a22");
    private static readonly Rgb CellBody = Rgb.Hex("#22324a"), CellRing = Rgb.Hex("#3d6fd6"), CellCap = Rgb.Hex("#5f8ef0");
    private static readonly Rgb FlipperRubber = Rgb.Hex("#2fd2ff"), FlipperBody = Rgb.Hex("#eef6fa"), RainColor = Rgb.Hex("#8fb4d8");

    /// <summary>Camera: the table row (in LED pixels) at the top of the view.</summary>
    private float camera = Table.HeightPx - ViewHeight;
    private readonly SampleCanvas view = new(64, ViewHeight);
    private readonly List<Lightning> bolts = new();
    private readonly List<RadialLightning> bursts = new();
    private readonly List<Ring> rings = new();
    private readonly Particles particles = new(gravity: 0.015f, maxParticles: 120);
    private readonly ScreenShake shake = new();
    private readonly List<(float X, float Y, float V)> rain = new();
    private readonly int[] slingFlash = new int[2], runeFlash = new int[3], cellFlash = new int[3], dropFlash = new int[3];
    private float flash;
    private Color flashColor = Color.White;

    private static float Px(float mm) => mm * Table.PxPerMm;

    // ----- effects, called by the rules -----

    private void StepEffects()
    {
        foreach (var b in bolts) b.Update();
        bolts.RemoveAll(b => !b.Active);
        foreach (var b in bursts) b.Update();
        bursts.RemoveAll(b => !b.Active);
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        particles.Update();
        shake.Update();
        flash = MathF.Max(0, flash - 0.04f);
        for (var i = 0; i < 2; i++) if (slingFlash[i] > 0) slingFlash[i]--;
        for (var i = 0; i < 3; i++) { if (runeFlash[i] > 0) runeFlash[i]--; if (cellFlash[i] > 0) cellFlash[i]--; if (dropFlash[i] > 0) dropFlash[i]--; }
        StepRain();
        // The light show throws a strike somewhere on screen every second and a half.
        if (Attract && (tick - lastInputTick) % 90 == 0)
        {
            var strike = Lightning.FromSky(8 + random.Next(48), (int)camera + 20 + random.Next(30));
            strike.Life = 14;
            bolts.Add(strike);
            Flash(0.3f, BoltColor);
        }
    }

    private void StepRain()
    {
        var want = Eye ? 0 : Tempest ? 70 : 34;
        var top = camera / Table.PxPerMm;
        var bottom = top + ViewHeight / Table.PxPerMm;
        while (rain.Count < want) rain.Add(((float)random.NextDouble() * 560, top + (float)random.NextDouble() * (bottom - top), 9 + (float)random.NextDouble() * 5));
        if (rain.Count > want) rain.RemoveRange(want, rain.Count - want);
        for (var i = 0; i < rain.Count; i++)
        {
            var (x, y, v) = rain[i];
            y += v * (Tempest ? 1.4f : 1);
            x -= v * 0.2f;
            if (y > bottom + 20 || y < top - 80 || x < -10) (x, y) = ((float)random.NextDouble() * 560, top - (float)random.NextDouble() * 40);
            rain[i] = (x, y, v);
        }
    }

    private void Flash(float amount, Color color)
    {
        flash = MathF.Max(flash, amount);
        flashColor = color;
    }

    private void SlingFx(PinBall b, Capsule c)
    {
        slingFlash[c.Tag] = 8;
        particles.Burst(Px(b.X) - 1, Px(b.Y) - 1, 2, 2, BoltColor, 5);
    }

    private void RuneFx(Capsule c)
    {
        runeFlash[c.Tag] = 10;
        particles.Burst(Px(c.X0) - 2, Px((c.Y0 + c.Y1) / 2) - 1, 2, 3, RuneColor, 4);
    }

    private void BumperFx(Bumper p)
    {
        cellFlash[p.Tag] = 8;
        // Each hit arcs to another storm cell.
        var other = Table.World.Bumpers[(p.Tag + 1 + random.Next(2)) % 3];
        cellFlash[other.Tag] = Math.Max(cellFlash[other.Tag], 5);
        bolts.Add(new Lightning(Px(p.X), Px(p.Y), Px(other.X), Px(other.Y)) { Life = 9, Forks = 1, Roughness = 0.3f });
    }

    private void ThunderclapFx(Bumper p)
    {
        bursts.Add(RadialLightning.Burst(Px(p.X), Px(p.Y), 16, 7));
        shake.Start(10, 1);
        Flash(0.6f, BoltColor);
    }

    private void SkybridgeFx()
    {
        var r = Table.Skybridge;
        var points = new List<PointF>();
        for (var s = 0f; s <= r.Length; s += 60)
        {
            var (x, y) = r.At(s);
            points.Add(new PointF(Px(x), Px(y)));
        }
        bolts.Add(new Lightning(points) { Life = 22, Forks = 2, Roughness = 0.12f, GlowColor = Color.FromArgb(120, 100, 255) });
        Flash(0.45f, BoltColor);
    }

    private void DropFx(Capsule c) =>
        particles.Burst(Px((c.X0 + c.X1) / 2) - 1, Px(c.Y0) - 1, 3, 2, RuneColor, 6);

    private void LoopFx()
    {
        var r = Table.Gale;
        var points = new List<PointF>();
        for (var s = 0f; s <= r.Length; s += 70)
        {
            var (x, y) = r.At(s);
            points.Add(new PointF(Px(x), Px(y)));
        }
        bolts.Add(new Lightning(points) { Life = 16, Forks = 1, Roughness = 0.1f, GlowColor = Color.FromArgb(60, 160, 255) });
    }

    private void MissionFx()
    {
        rings.Add(new Ring(Px(Table.Saucer.X), Px(Table.Saucer.Y), 0.9f, 30) { Color = Gold, AltColor = Color.White });
        Flash(0.4f, Gold);
    }

    private void MissionWonFx()
    {
        bursts.Add(RadialLightning.Burst(Px(Table.EyeCentre.X), Px(Table.EyeCentre.Y), 22, 9));
        rings.Add(new Ring(Px(Table.EyeCentre.X), Px(Table.EyeCentre.Y), 0.8f, 36) { Color = Gold, AltColor = BoltColor });
        shake.Start(10, 1);
        Flash(0.6f, Gold);
    }

    private void LanesFx() => rings.Add(new Ring(Px(240), Px(Table.RolloverY), 0.8f, 18) { Color = Gold, AltColor = Color.White });

    private void KickbackFx()
    {
        shake.Start(6, 1, sidewaysOnly: true);
        particles.Burst(Px(28) - 2, Px(800), 4, 2, Color.LightGreen, 10);
    }

    private void TollFx() => rings.Add(new Ring(Px(Table.Saucer.X), Px(Table.Saucer.Y), 0.6f, 12) { Color = Gold, AltColor = Color.FromArgb(120, 80, 20) });

    private void SaucerKickFx(PinBall b) =>
        bolts.Add(new Lightning(Px(b.X), Px(b.Y), Px(b.X + 50), Px(b.Y + 40)) { Life = 8, Forks = 1 });

    private void TempestFx()
    {
        for (var i = 0; i < 3; i++)
        {
            var x = 8 + random.Next(48);
            var y = (int)camera + 30 + random.Next(20);
            var strike = Lightning.FromSky(x, y);
            strike.Life = 18;
            bolts.Add(strike);
        }
        shake.Start(14, 1);
        Flash(0.8f, BoltColor);
    }

    private void EyeFx()
    {
        rings.Add(new Ring(Px(Table.EyeCentre.X), Px(Table.EyeCentre.Y), 0.7f, 40) { Color = RuneColor, AltColor = Color.White });
        Flash(0.8f, Color.White);
    }

    private void EyeEndFx()
    {
        bursts.Add(RadialLightning.Burst(Px(Table.EyeCentre.X), Px(Table.EyeCentre.Y), 28, 10));
        rings.Add(new Ring(Px(Table.EyeCentre.X), Px(Table.EyeCentre.Y), 1, 40) { Color = Gold, AltColor = RuneColor });
        shake.Start(16, 1);
        Flash(0.8f, RuneColor);
    }

    private void VaultFx()
    {
        rings.Add(new Ring(Px(Table.Vault.X), Px(Table.Vault.Y), 0.7f, 18) { Color = Gold, AltColor = Color.White });
        shake.Start(6, 1);
    }

    private void StrikeFx(Shot s)
    {
        var (x, y) = ArrowAnchor(s);
        var strike = Lightning.FromSky((int)Px(x), (int)Px(y));
        strike.Life = 18;
        bolts.Add(strike);
        Flash(0.5f, Color.White);
    }

    private void MagnetFx(PinBall b)
    {
        bursts.Add(RadialLightning.Burst(Px(Table.EyeCentre.X), Px(Table.EyeCentre.Y), 14, 6));
        Flash(0.4f, RuneColor);
    }

    private void NudgeFx(int dir) => shake.Start(4, 1, sidewaysOnly: dir != 0);

    /// <summary>A mode's shot made: a burst at its mouth and a flash in the mode colour.</summary>
    private void ShotMadeFx(Shot s)
    {
        var (x, y) = ArrowAnchor(s);
        rings.Add(new Ring(Px(x), Px(y), 0.7f, 16) { Color = RuneColor, AltColor = Color.White });
        Flash(0.35f, RuneColor);
        Sfx.Play(Sfx.Score, 0.8f);
    }

    private void SuperFx()
    {
        for (var i = 0; i < 4; i++)
        {
            var strike = Lightning.FromSky(8 + random.Next(48), (int)camera + 20 + random.Next(30));
            strike.Life = 20;
            bolts.Add(strike);
        }
        bursts.Add(RadialLightning.Burst(Px(Table.Saucer.X), Px(Table.Saucer.Y), 24, 9));
        shake.Start(18, 1);
        Flash(0.9f, Color.White);
    }

    // ----- drawing -----

    public void Draw(IDisplay display)
    {
        // The table turns to face whoever is shooting.
        var screen = Current == 1 ? new RotatedDisplay(display) : display;
        var shaken = new OffsetDisplay(screen);
        shake.Apply(shaken);
        var cam = camera;
        Compose(cam);
        for (var y = 0; y < ViewHeight; y++)
        for (var x = 0; x < 64; x++)
        {
            var c = view.Pixel(x, y);
            if (flash > 0) c = c.Mix(new Rgb(flashColor.R, flashColor.G, flashColor.B), MathF.Min(0.25f, flash * 0.35f));
            shaken.SetPixel(x, y + HudHeight, Color.FromArgb(Byte(c.R), Byte(c.G), Byte(c.B)));
        }
        var field = new OffsetDisplay(shaken, 0, HudHeight - (int)MathF.Round(cam));
        foreach (var r in rings) r.Draw(field);
        // A fading bolt draws dark pixels, which read as cracks over the lit table: show only bright ones.
        foreach (var b in bursts) if (b.Brightness > 0.45f) b.Draw(field);
        foreach (var b in bolts) if (b.Brightness > 0.45f) b.Draw(field);
        particles.Draw(field);
        DrawHud(screen);
        if (gambleOffer > 0) DrawGamble(screen);
        else if (selecting >= 0) DrawSelect(screen);
        else if (bannerTicks > 0) DrawBanner(screen);
        else if (Attract && (tick - lastInputTick) / 240 % 2 == 1) DrawTitle(screen);
    }

    private static int Byte(float v) => (int)Math.Clamp(v, 0, 255);

    private void Compose(float cam)
    {
        var v = view;
        v.OriginY = cam / Table.PxPerMm;
        v.CopyFrom(Art.Base);
        if (Eye)
        {
            // Eye of the Storm: the table goes dark and still; only the ball, the ramp and the cells glow.
            for (var k = 0; k < v.R.Length; k++) { v.R[k] *= 0.3f; v.G[k] *= 0.3f; v.B[k] *= 0.35f; }
        }
        var up = Up;
        var blink = tick % 30 < 18;

        foreach (var side in new[] { 0, 1 })
        {
            var s = Table.Slings[side];
            v.Capsule(s.X0, s.Y0, s.X1, s.Y1, 5.5f, slingFlash[side] > 0 ? White : Ice, 1, dome: true);
        }
        // The storm eye's twelve lamps chase round, faster with each storm level; in Tempest they all flash.
        {
            var (ex, ey) = Table.EyeCentre;
            var head = tick * up.StormLevel / 5 % 12;
            for (var i = 0; i < 12; i++)
            {
                var a = i * MathF.PI / 6 + 0.13f;
                var behind = (head - i + 12) % 12;
                var lamp = Tempest ? (tick % 10 < 5 ? White : Violet) : Eye ? (tick % 20 < 10 ? Violet : VioletOff)
                    : behind == 0 ? White : behind == 1 ? Violet : behind == 2 ? Violet * 0.6f : VioletOff;
                if (Frenzy) lamp = (tick / 2 - i + 120) % 6 < 2 ? White : Violet;
                Lamp(v, ex + MathF.Cos(a) * 104, ey + MathF.Sin(a) * 104, 6, true, Attract ? White : lamp, VioletOff, keep: Frenzy);
            }
            // Storm level: four lamps under the lowest cell.
            for (var i = 0; i < 4; i++)
                Lamp(v, ex - 27 + i * 18, 418, 5, i < up.StormLevel, i == up.StormLevel - 1 && blink ? White : Ice, Rgb.Hex("#14303a"));
        }
        // The ward stones: raised and lit, or sunk into the playfield. An arrow under them flashes while any stand.
        foreach (var d in Table.Drops)
        {
            if (d.Active) v.Capsule(d.X0, d.Y0, d.X1, d.Y1, 6, dropFlash[d.Tag - Table.DropTag] > 0 ? White : Violet, 1, dome: true);
            else v.Capsule(d.X0, d.Y0, d.X1, d.Y1, 2, VioletOff);
        }
        // The Vault behind the sunk ward stones: a dark scoop ringed in gold while it's open.
        if (vaultOpen || vaultBall != null)
        {
            v.Disc(Table.Vault.X, Table.Vault.Y, Table.VaultRadius + 1, Rgb.Hex("#030506"));
            var hurry = vaultTicks < 3 * TicksPerSecond;
            v.Ring(Table.Vault.X, Table.Vault.Y, Table.VaultRadius + 4, 4, tick % (hurry ? 6 : 16) < (hurry ? 3 : 10) ? LampGold : LampGoldOff);
        }
        // The magnet holding a ball in the eye: rings closing in.
        if (magnetBall != null)
        {
            var rr = 18 + (magnetHold % 12) * 2;
            v.Ring(Table.EyeCentre.X, Table.EyeCentre.Y, rr, 3, tick % 4 < 2 ? White : Violet);
        }
        // Arrow stacks in front of the shots, and the trail that leads up the left lane to the tower.
        foreach (var shot in new[] { Shot.Skybridge, Shot.Gale, Shot.Wards }) ShotArrows(v, shot);
        TowerTrail(v);
        // The spinner: a blade across the left lane that flickers while it spins.
        var spinning = SpinTicks > 0;
        var bladeWide = spinning && tick % 4 < 2;
        v.Capsule(Table.SpinnerX0 + 10, Table.SpinnerY, Table.SpinnerX1 - 14, Table.SpinnerY, bladeWide ? 5 : 2.5f, spinning ? White : Rgb.Hex("#8a9daa"));
        // Inlane lamps: lit while the bolt shot doubles the Skybridge.
        foreach (var x in new[] { 70f, 408f })
            Lamp(v, x, Table.InlaneY - 22, 6, BoltLit, tick % 8 < 4 ? White : Ice, Rgb.Hex("#14303a"));
        // Bonus multiplier lamps above the flippers: x2 to x5.
        RunningLights(v);
        for (var m = 2; m <= 5; m++)
            Lamp(v, 212 + (m - 2) * 18, 700, 5, m <= Multiplier && !(Stage == Phase.Drained && phaseTick % 12 < 5), LampGold, LampGoldOff);
        // Extra ball is lit for the next Skybridge.
        Lamp(v, 160, 500, 6, up.Ramps == 5 && !up.ExtraGiven && blink, Green, GreenOff);
        // The Gale loop: five arrow lamps up its lane that chase toward the top, fast while Gale Run is on.
        for (var i = 0; i < 5; i++)
        {
            var (gx, gy) = Table.Gale.At(20 + i * 60);
            var (galeLit, galeColor, galeSpeed) = ArrowFor(Shot.Gale);
            var hot = galeLit && galeSpeed <= 3;
            var speed = hot ? 2 : 6;
            var on = (tick / speed - i + 100) % 5 == 0 || (hot && (tick / speed - i + 100) % 5 == 1);
            Lamp(v, gx, gy, 5, on, hot ? galeColor : Ice, Rgb.Hex("#14303a"), keep: hot);
        }
        // Mission lamps across the top of the eye: won, running (flashing), and the one being chosen.
        for (var i = 0; i < Missions.Length; i++)
        {
            var won = up.ModesWon[i];
            var running = Running != Mission.None && i == missionIndex;
            var chosen = i == selecting;
            var on = won || (running && tick % 8 < 4) || (chosen && tick % 10 < 6) || (up.MissionLit && !won && blink);
            Lamp(v, 195 + i * 18, 205, 5, on, won ? Ice : running ? White : chosen ? White : LampGold, LampGoldOff, keep: running || chosen);
        }

        foreach (var r in Table.Runes)
            v.Capsule(r.X0, r.Y0, r.X1, r.Y1, 5, runeFlash[r.Tag] > 0 || (ModeLit(Shot.Rune0 + r.Tag) && tick % 6 < 3) ? White
                : ModeLit(Shot.Rune0 + r.Tag) ? Violet : up.Runes[r.Tag] ? Violet * (Running != Mission.None ? 0.4f : 1) : VioletOff, 1, dome: true);
        for (var lane = 0; lane < 3; lane++)
        {
            var skill = (Stage == Phase.Plunge || skillArmed) && lane == skillLane && blink;
            Lamp(v, Table.Lanes[lane], 138, 8, skill || up.Lanes[lane], skill ? White : LampGold, LampGoldOff);
        }
        // The bell tower ring: gold when a lock is lit, violet when it will start Eye of the Storm.
        var (towerLit, towerColor, towerSpeed) = ArrowFor(Shot.Tower);
        var tower = selecting >= 0 ? (tick % 6 < 3 ? White : LampGold)
            : towerLit ? (tick / Math.Max(2, towerSpeed) % 2 == 0 ? towerColor : towerColor * 0.35f) : Rgb.Hex("#5d6d79");
        v.Ring(Table.Saucer.X, Table.Saucer.Y, 15, 5, tower);
        for (var i = 0; i < up.Locks; i++) v.Disc(Table.Saucer.X - 12 + i * 12, Table.Saucer.Y + 30, 4, LampGold);
        // Kickback arrow at the foot of the left outlane, and the lightning rod between the flippers.
        v.Triangle((28, 812), (20, 828), (36, 828), up.KickbackLit ? Green : GreenOff);
        var rod = Saving && blink ? Ice : Rgb.Hex("#14303a");
        v.Capsule(243, 828, 234, 845, 2.5f, rod);
        v.Capsule(234, 845, 244, 845, 2.5f, rod);
        v.Capsule(244, 845, 235, 864, 2.5f, rod);

        foreach (var p in Table.World.Bumpers)
        {
            var hot = cellFlash[p.Tag] > 0;
            v.Disc(p.X, p.Y, p.Radius, CellBody, 1, dome: true);
            v.Ring(p.X, p.Y, p.Radius - 3, 4, hot || (Frenzy && (tick + p.Tag * 3) % 9 < 3) ? White : Eye || Frenzy ? Violet : CellRing);
            v.Disc(p.X, p.Y, 14, hot ? White : CellCap, 1, dome: true);
        }

        var pull = Stage == Phase.Plunge ? Pull : 0;
        var plunger = Table.PlungerTop(pull) + PinBall.Radius + 2;
        v.Capsule(483, plunger, 503, plunger, 3, Pull > 0.97f && blink ? White : LampGold);

        // Steady hand: the flippers glow green while it's armed, and pulse while the shot window is open.
        var rubber = steadyArmed ? Green : Steady && tick % 8 < 4 ? Green : Surge && tick % 16 < 8 ? LampGold : FlipperRubber;
        foreach (var f in Table.World.Flippers) DrawFlipper(v, f, rubber);
        // Balls on the playfield and in the Gale loop pass under the Skybridge; balls on it ride over.
        foreach (var b in Balls) if (b.Rail != Table.Skybridge) DrawBall(v, b);
        v.Over(Art.Ramp);
        SkybridgeRunner(v);
        foreach (var b in Balls) if (b.Rail == Table.Skybridge) DrawBall(v, b);

        foreach (var (x, y, _) in rain) v.Capsule(x, y, x - 4, y + 18, 1.4f, RainColor, 0.35f);
    }

    /// <summary>
    /// A round insert lamp. In the light show the lamps ignore the rules and run patterns instead:
    /// a band sweeping up the table, a checkerboard blink, and rings spreading from the storm eye.
    /// </summary>
    private void Lamp(SampleCanvas v, float x, float y, float r, bool on, Rgb onColor, Rgb offColor, bool keep = false)
    {
        // In a mode, every lamp that isn't part of it dims, so the shots that count stand out.
        if (Running != Mission.None && !keep && !Attract)
        {
            onColor *= 0.3f;
            offColor *= 0.6f;
        }
        if (Sweeping)
        {
            // Multiball and Storm Surge: a band of light sweeps up the table.
            on = ((int)(Table.Length - y) / 4 + (90 - sweepTicks) * 5) % 160 < 40;
            onColor = White;
        }
        else if (Attract)
        {
            var t = tick - lastInputTick - AttractTicks;
            var (ex, ey) = Table.EyeCentre;
            on = (t / (4 * TicksPerSecond) % 3) switch
            {
                0 => ((int)(Table.Length - y) / 4 + t * 3) % 160 < 40,
                1 => (((int)(x / 40) + (int)(y / 40)) % 2 == 0) == (t / 12 % 2 == 0),
                _ => ((int)MathF.Sqrt((x - ex) * (x - ex) + (y - ey) * (y - ey)) / 3 + 1000 - t * 4) % 60 < 14,
            };
        }
        v.Disc(x, y, r, on ? onColor : offColor, 1, dome: true);
    }

    /// <summary>Where each shot's arrow stack points from: the top arrow's tip, just below the shot's mouth.</summary>
    private static (float X, float Y) ArrowAnchor(Shot s) => s switch
    {
        Shot.Skybridge => (136, 486),
        Shot.Gale => (392, 490),
        Shot.Wards => (281, 522),
        Shot.Tower => Table.Saucer,
        Shot.Sky => (60, 380),
        _ => (461, 380 + ((int)s - (int)Shot.Rune0) * 45 + 15),
    };

    /// <summary>
    /// What a shot's arrows say right now. Colour is what it gives: violet a mode's shot, gold a jackpot,
    /// the lock or a tower award, white the Eye or the super jackpot, blue value (a combo, the bolt shot, lighting
    /// something). Speed is urgency: ticks per step of the chase, smaller is faster.
    /// </summary>
    private (bool Lit, Rgb Color, int Speed) ArrowFor(Shot s)
    {
        var up = Up;
        if (gambleTicks > 0 && s == Shot.Skybridge) return (true, tick % 8 < 4 ? White : LampGold, 2);
        if (superSkillTicks > 0 && s == Shot.Skybridge) return (true, White, 2);
        if (stormbreak) return (true, tick % 6 < 3 ? White : Violet, 2);
        if (hurryTicks > 0 && s == hurryShot) return (true, LampGold, 2);
        if (Running != Mission.None) return modeLit[(int)s] ? (true, tick % 12 < 6 ? Violet : White, 3) : (false, VioletOff, 8);
        if (Eye) return s == Shot.Skybridge ? (true, White, 4) : (false, VioletOff, 8);
        if (Tempest)
        {
            if (s == Shot.Tower && superLit) return (true, White, 2);
            return s == jackpotShot ? (true, LampGold, 3) : (false, LampGoldOff, 8);
        }
        return s switch
        {
            Shot.Skybridge when ComboOpen || BoltLit => (true, Ice, 3),
            Shot.Skybridge when !up.LockLit && !up.EyeLit => (true, LampGold, 8),
            Shot.Skybridge => (true, Ice, 10),
            Shot.Gale when ComboOpen => (true, Ice, 3),
            Shot.Gale when !up.MissionLit => (true, Ice, 8),
            Shot.Wards when vaultOpen => (true, LampGold, 3),
            Shot.Wards when Table.Drops.Any(d => d.Active) => (true, Violet, 10),
            Shot.Tower when TowerLit => (true, StormbreakLit ? White : up.EyeLit ? Violet : up.MissionLit ? White : up.LockLit ? LampGold : Ice, StormbreakLit ? 2 : 6),
            _ => (false, Rgb.Hex("#14303a"), 8),
        };
    }

    /// <summary>Three arrows in a column below a shot's mouth, the light running up them toward the shot.</summary>
    private void ShotArrows(SampleCanvas v, Shot s)
    {
        var (x, y) = ArrowAnchor(s);
        var (lit, color, speed) = Attract || Sweeping ? (true, Ice, 6) : ArrowFor(s);
        if (s == Shot.Wards && vaultOpen) y += 10;
        var off = color * 0.18f;
        var head = tick / speed % 4;
        // The shot's ladder shows as a steady glow under the chase: one arrow per level, all gold at the top.
        var level = s == Shot.Tower ? 0 : ladder[LadderOf(s)];
        for (var i = 0; i < 3; i++)
        {
            // i = 0 is the top arrow; the chase climbs from the bottom one.
            var on = lit && (2 - i == head || (speed <= 3 && 2 - i == head - 1));
            var rung = level >= LadderTop ? LampGold * 0.55f : 2 - i < level ? Ice * 0.45f : (Rgb?)null;
            var ay = y + i * 28;
            v.Triangle((x, ay), (x - 11, ay + 18), (x + 11, ay + 18), on ? color : rung ?? (lit ? off * 1.6f : off));
        }
    }

    /// <summary>
    /// Chases that say something. The combo timer between the flippers drains over the combo window; the bolt
    /// run climbs from the right flipper (the Skybridge's flipper) to the ramp while the bolt shot is lit; the
    /// ball-save drip runs down both outlanes while the save is on, fast in its last two seconds.
    /// </summary>
    private void RunningLights(SampleCanvas v)
    {
        var dark = Rgb.Hex("#10202a");
        if (ComboOpen && combo >= 0 && tick - lastRampTick < ComboTicks)
        {
            var left = (ComboTicks - (tick - lastRampTick) + ComboTicks / 5 - 1) / (ComboTicks / 5);
            for (var i = 0; i < 5; i++) Lamp(v, 204 + i * 18, 735, 5, i < left, i < left && left <= 1 && tick % 8 < 4 ? White : Gold3, dark, keep: true);
        }
        if (BoltLit)
        {
            for (var i = 0; i < 4; i++)
            {
                var t = 0.25f + i * 0.2f;
                var on = (tick / 4 - i + 100) % 5 == 0;
                v.Disc(300 - 150 * t, 740 - 240 * t, 5, on ? White : Ice * 0.25f, 1, dome: true);
            }
        }
        if (Saving)
        {
            var fast = saver < 2 * TicksPerSecond;
            var head = tick / (fast ? 2 : 6) % 5;
            for (var i = 0; i < 4; i++)
            {
                var c = i == head ? (fast ? White : Ice) : Ice * 0.15f;
                v.Disc(27, 620 + i * 50, 5, c, 1, dome: true);
                v.Disc(451, 620 + i * 50, 5, c, 1, dome: true);
            }
        }
    }

    private static readonly Rgb Gold3 = Rgb.Hex("#ffd36a");
    private int streakTicks;

    /// <summary>Lamps along the Skybridge run just ahead of a ball on it; in Tempest, the Eye or Surge the whole rail streaks.</summary>
    private void SkybridgeRunner(SampleCanvas v)
    {
        var r = Table.Skybridge;
        if (streakTicks > 0) streakTicks--;
        foreach (var b in Balls)
        {
            if (b.Rail != r) continue;
            if (Tempest || Eye || Surge) streakTicks = 30;
            for (var k = 1; k <= 3; k++)
            {
                var sAt = b.RailS + k * 45;
                if (sAt > r.Length) break;
                var (x, y) = r.At(sAt);
                v.Disc(x, y, 4.5f, k == 1 ? White : Ice * (1.1f - 0.3f * k), 1);
            }
        }
        if (streakTicks <= 0) return;
        for (var sAt = 20f; sAt < r.Length; sAt += 55)
        {
            var (x, y) = r.At(sAt);
            var on = ((int)(sAt / 55) + tick / 2) % 3 == 0;
            v.Disc(x, y, 4, on ? LampGold : LampGold * 0.35f, 1);
        }
    }

    /// <summary>The bell tower is off-screen while the player aims, so when it holds something a trail runs up to it.</summary>
    private static readonly (float X, float Y)[] Trail = { (66, 600), (64, 548), (62, 496), (60, 444), (58, 392), (58, 300) };

    private void TowerTrail(SampleCanvas v)
    {
        var (lit, color, speed) = ArrowFor(Shot.Tower);
        lit &= selecting < 0 && saucerBall == null;
        var head = tick / Math.Max(2, speed / 2) % (Trail.Length + 3);
        for (var i = 0; i < Trail.Length; i++)
        {
            // A bright head with a fading tail, climbing toward the tower.
            var behind = head - i;
            var c = !lit ? Rgb.Hex("#10202a") : behind == 0 ? color : behind is 1 or 2 ? color * (0.75f - 0.25f * behind) : color * 0.22f;
            var (x, y) = Trail[i];
            v.Disc(x, y, 7, c, 1, dome: true);
        }
    }

    private static void DrawFlipper(SampleCanvas v, Flipper f, Rgb rubber)
    {
        var (tx, ty) = f.Tip;
        var x0 = MathF.Min(f.HingeX, tx) - 20;
        var x1 = MathF.Max(f.HingeX, tx) + 20;
        var y0 = MathF.Min(f.HingeY, ty) - 20;
        var y1 = MathF.Max(f.HingeY, ty) + 20;
        v.Each(x0, y0, x1, y1, (k, x, y) =>
        {
            if (f.Distance(x - Art.ShadowX, y - Art.ShadowY, out _, out _, out _) < 0) v.Put(k, Art.Shadow, 0.55f);
        });
        v.Each(x0, y0, x1, y1, (k, x, y) =>
        {
            var d = f.Distance(x, y, out var nx, out var ny, out _);
            if (d >= 1) return;
            // Rubber round the edge, the lit white body inside it; a little shading from the light.
            var lit = 0.75f + 0.35f * MathF.Max(0, -0.6f * nx - 0.7f * ny);
            v.Put(k, (d > -3.5f ? rubber : FlipperBody) * lit, 1);
        });
    }

    private static void DrawBall(SampleCanvas v, PinBall b)
    {
        var scale = 1 + b.Height / 320;
        var r = PinBall.Radius * scale;
        // The shadow drops away down and right as the ball climbs.
        var sx = b.X + Art.ShadowX + b.Height * 0.45f;
        var sy = b.Y + Art.ShadowY + b.Height * 0.65f;
        v.Each(sx - r, sy - r, sx + r, sy + r, (k, x, y) =>
        {
            if ((x - sx) * (x - sx) / (r * r * 0.9f) + (y - sy) * (y - sy) / (r * r * 0.64f) < 1) v.Put(k, Art.Shadow, 0.55f);
        });
        v.Each(b.X - r, b.Y - r, b.X + r, b.Y + r, (k, x, y) =>
        {
            var nx = (x - b.X) / r;
            var ny = (y - b.Y) / r;
            var d2 = nx * nx + ny * ny;
            if (d2 > 1) return;
            var nz = MathF.Sqrt(1 - d2);
            var lambert = MathF.Max(0, -0.5f * nx - 0.6f * ny + 0.63f * nz);
            // Specular: half-way between the light and the viewer.
            var spec = MathF.Pow(MathF.Max(0, (-0.5f * nx - 0.6f * ny + 1.63f * nz) / 1.85f), 18);
            var c = Steel * (0.22f + 0.85f * lambert) + new Rgb(255, 255, 255) * (0.9f * spec);
            foreach (var m in b.Marks)
                if (m[2] > 0.15f && (nx - m[0]) * (nx - m[0]) + (ny - m[1]) * (ny - m[1]) < 0.045f) c = c * 0.45f;
            v.Put(k, c, 1);
        });
    }

    private void DrawHud(IDisplay d)
    {
        d.DrawRectangle(0, 0, 64, HudHeight, Color.Black, Color.Black);
        var up = Up;
        var color = Current == 0 ? P1Color : P2Color;
        var x = 0;
        if (Players.Length == 2)
        {
            TinyFont.Draw(d, 0, 0, color, (Current + 1).ToString());
            x = 5;
        }
        TinyFont.Draw(d, x, 0, Color.White, up.Score.ToString());
        if (Eye) TinyFont.Draw(d, 44, 0, RuneColor, EyeSecondsLeft.ToString());
        else if (selecting >= 0) TinyFont.Draw(d, 44, 0, Color.White, SelectSecondsLeft.ToString());
        else if (gambleTicks > 0) TinyFont.Draw(d, 64 - TinyFont.Width("X2") - 10, 0, tick % 10 < 5 ? Color.White : Gold, "X2");
        else if (hurryTicks > 0) TinyFont.Draw(d, 64 - TinyFont.Width((HurryValue / 1000) + "K") - 10, 0, Gold, (HurryValue / 1000) + "K");
        else if (Surge) TinyFont.Draw(d, 64 - TinyFont.Width("2X") - 10, 0, tick % 16 < 8 ? Color.White : Gold, "2X");
        else if (Running == Mission.RampRush) TinyFont.Draw(d, 64 - TinyFont.Width((Hurry / 1000) + "K") - 10, 0, Gold, (Hurry / 1000) + "K");
        else if (Frenzy) TinyFont.Draw(d, 64 - TinyFont.Width((frenzyPot / 1000) + "K") - 10, 0, RuneColor, (frenzyPot / 1000) + "K");
        else if (Running != Mission.None) TinyFont.Draw(d, 44, 0, MissionSecondsLeft <= 5 && tick % 10 < 5 ? Color.White : Gold, MissionSecondsLeft.ToString());
        else if (Multiplier > 1) TinyFont.Draw(d, 44, 0, Gold, "X" + Multiplier);
        // Balls left, counting the one in play, as dots at the right.
        for (var i = 0; i < Math.Min(3, up.BallsLeft + up.ExtraBalls); i++)
        {
            var c = i >= up.BallsLeft ? Color.LightGreen : Gold;
            d.DrawRectangle(62 - i * 3, 1, 2, 2, c, c);
        }
        d.DrawLine(0, HudHeight - 1, 63, HudHeight - 1, Color.FromArgb(20, 28, 40));
    }

    private void DrawTitle(IDisplay d)
    {
        const string title = "STORMHOLD";
        var x = (64 - TinyFont.Width(title)) / 2;
        d.DrawRectangle(x - 3, 25, TinyFont.Width(title) + 6, 13, Color.FromArgb(60, 70, 120), Color.Black);
        TinyFont.Draw(d, x, 27, tick % 20 < 14 ? BoltColor : Color.White, title);
        TinyFont.Draw(d, (64 - TinyFont.Width("PULL")) / 2, 32, Gold, "PULL");
    }

    /// <summary>The mode menu while the ball waits in the tower: name, pattern and award, flippers to scroll.</summary>
    private void DrawSelect(IDisplay d)
    {
        var m = Missions[selecting];
        var award = m.Kind == Mission.CellSurge ? m.Award / 1000 + "K+" : m.Kind == Mission.RampRush ? "50K" : m.Award / 1000 + "K";
        d.DrawRectangle(1, 22, 62, 21, Color.FromArgb(120, 100, 40), Color.Black);
        TinyFont.DrawCentered(d, 32, 24, Gold, m.Name);
        TinyFont.Draw(d, 2, 24, tick % 20 < 10 ? Color.White : Gold, "<");
        TinyFont.Draw(d, 59, 24, tick % 20 < 10 ? Color.White : Gold, ">");
        TinyFont.DrawCentered(d, 32, 30, RuneColor, m.Hint + " " + award);
        TinyFont.DrawCentered(d, 32, 36, tick % 30 < 20 ? Color.White : Color.Gray, "BUTTON GO");
    }

    /// <summary>The tower gamble: take the award, or risk it on the Skybridge for double. Flippers switch, a button picks.</summary>
    private void DrawGamble(IDisplay d)
    {
        d.DrawRectangle(1, 22, 62, 21, Color.FromArgb(120, 100, 40), Color.Black);
        TinyFont.DrawCentered(d, 32, 24, Gold, (gambleOffer / 1000) + "K");
        var take = gambleChoice == 0;
        TinyFont.Draw(d, 4, 31, take ? (tick % 10 < 6 ? Color.White : Gold) : Color.Gray, (take ? ">" : " ") + "TAKE");
        TinyFont.Draw(d, 33, 31, !take ? (tick % 10 < 6 ? Color.White : Gold) : Color.Gray, (!take ? ">" : " ") + "RISK");
        TinyFont.DrawCentered(d, 32, 37, RuneColor, take ? "SAFE" : "RAMP X2");
    }

    private void DrawBanner(IDisplay d)
    {
        var text = bannerText;
        var width = TinyFont.Width(text);
        var x = (64 - width) / 2;
        d.DrawRectangle(x - 2, 27, width + 4, 9, Color.FromArgb(40, 44, 70), Color.Black);
        TinyFont.Draw(d, x, 29, bannerTicks % 16 < 12 ? bannerColor : Color.White, text);
    }
}
