using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace LaserLab;

/// <summary>Lit rendering: a dark bench drawn into a <see cref="LitCanvas"/>, a light map that lets every beam tint the
/// floor around it, then emissive beams, optics and HUD on top. Bloom makes the beams glow; mixes add up visibly
/// (red and green beams on one line draw yellow). The bench stays dark so bright frames don't sag the supply.</summary>
public sealed partial class LaserLabGame
{
    public const int BenchX = 0, BenchY = 6, CellSize = 7, TrayY = 56;
    private readonly LitCanvas lit = new() { BloomThreshold = .6f, BloomStrength = .8f, Exposure = 1f };
    private Pen? setPen, addPen;
    private Pen SetPen => setPen ??= new Pen(lit, false);
    private Pen AddPen => addPen ??= new Pen(lit, true);

    private static readonly Color Ink = Color.FromArgb(6, 9, 14);
    private static readonly Color Pale = Color.FromArgb(190, 205, 220);
    private static readonly Color Gold = Color.FromArgb(255, 196, 80);
    private static readonly Color Good = Color.FromArgb(110, 250, 150);
    private static readonly Color Alarm = Color.FromArgb(255, 50, 40);

    public static (int X, int Y) Centre(Cell c) => (BenchX + c.X * CellSize + 3, BenchY + c.Y * CellSize + 3);

    /// <summary>The colour a mix of bands reads as on the panel.</summary>
    public static Color MixColor(int bands) => bands switch
    {
        Bands.R => Color.FromArgb(255, 45, 35),
        Bands.G => Color.FromArgb(45, 255, 70),
        Bands.B => Color.FromArgb(60, 110, 255),
        Bands.R | Bands.G => Color.FromArgb(255, 225, 40),
        Bands.R | Bands.B => Color.FromArgb(255, 60, 235),
        Bands.G | Bands.B => Color.FromArgb(40, 235, 255),
        Bands.All => Color.FromArgb(240, 240, 255),
        _ => Color.FromArgb(40, 40, 50)
    };

    private static (float R, float G, float B) BeamRgb(int bands)
    {
        float r = 0, g = 0, b = 0;
        if ((bands & Bands.R) != 0) { r += 1f; g += .10f; b += .06f; }
        if ((bands & Bands.G) != 0) { r += .08f; g += .95f; b += .12f; }
        if ((bands & Bands.B) != 0) { r += .10f; g += .28f; b += 1.05f; }
        return (r, g, b);
    }

    private Color Theme => LabCampaign.Labs[LabCampaign.LabOf(levelIndex) - 1].Theme;

    public void Draw(IDisplay display)
    {
        if (Phase == LabPhase.Briefing) DrawBriefing();
        else
        {
            DrawBench();
            DrawHud();
            DrawTray();
            if (Phase == LabPhase.Play && step < introUntil) DrawIntro();
            if (Phase == LabPhase.Powered && PhaseSteps > 18) DrawPowered();
            if (Phase == LabPhase.Finished) DrawFinish();
        }
        lit.Present(display);
    }

    // ---------- Bench ----------

    private void DrawBench()
    {
        lit.Clear(.012f, .016f, .022f);
        // Dark anodised plate: each cell a slightly raised tile with a machined corner dot.
        for (var i = 0; i < LabLevel.Cells; i++)
        {
            var c = Cell.At(i);
            var x0 = BenchX + c.X * CellSize; var y0 = BenchY + c.Y * CellSize;
            var k = (c.X + c.Y) % 2 == 0 ? .040f : .032f;
            for (var y = 0; y < CellSize; y++)
            for (var x = 0; x < CellSize; x++)
                lit.Set(x0 + x, y0 + y, k * .85f, k, k * 1.25f);
            lit.Set(x0, y0, .10f, .12f, .15f);
            if (bench[i].Kind == Kind.Wall) DrawWall(x0, y0);
        }
        // The light map: a dim ambient, and every beam lights the plate around it in its own colour.
        lit.BeginLight(.8f, .8f, .85f);
        foreach (var ray in trace.Rays)
        {
            var (ax, ay) = Centre(Cell.At(ray.From));
            var (r, g, b) = BeamRgb(ray.Bands);
            var n = Cell.At(ray.From).Ahead(ray.Dir);
            if (!n.Inside) continue;
            var (bx, by) = Centre(n);
            lit.Light((ax + bx) / 2f, (ay + by) / 2f, 7, r * .9f, g * .9f, b * .9f);
        }
        foreach (var t in Level.Targets)
            if (trace.Satisfied(Level, t))
            {
                var (x, y) = Centre(Cell.At(t));
                var (r, g, b) = BeamRgb(Level.Fixture(t).Bands);
                lit.Light(x, y, 6, r * .6f, g * .6f, b * .6f);
            }
        lit.ApplyLight(2.4f);

        var age = step - changedAt;
        if (age < 6)
            foreach (var ray in previousRays) DrawRay(ray, .3f * (1 - age / 6f), false);
        foreach (var ray in trace.Rays) DrawRay(ray, 1, true);

        for (var i = 0; i < LabLevel.Cells; i++)
            if (bench[i].Kind is not (Kind.Empty or Kind.Wall)) DrawPiece(Cell.At(i), bench[i], 1);

        if (Phase == LabPhase.Play)
        {
            for (var p = 0; p < (coop ? 2 : 1); p++)
            {
                var seat = seats[p];
                if (bench[seat.Cursor.Index].Kind == Kind.Empty && slots.Length > 0 && tray[(int)slots[seat.Slot]] > 0)
                    DrawPiece(seat.Cursor, Piece.Of(slots[seat.Slot], seat.Back), .28f + .1f * Pulse(step * .2f));
            }
        }
        if (hintCell >= 0 && step - hintAt < 30)
        {
            var (hx, hy) = Centre(Cell.At(hintCell));
            var k = (.5f + .5f * Pulse(step * .5f)) * (1 - (step - hintAt) / 30f);
            Box(hx - 4, hy - 4, 9, 9, Gold, k, true);
        }
        foreach (var r in rings) r.Draw(AddPen.With(.55f));
        particles.Draw(AddPen.With(.7f));
        if (sweep.Active)
            for (var y = BenchY; y < BenchY + LabLevel.Height * CellSize; y++)
            {
                var v = sweep.Intensity(y);
                if (v <= 0) continue;
                for (var x = 0; x < 63; x += 2) AddC(x + (y & 1), y, Theme, .10f * v);
            }
        if (Phase == LabPhase.Play)
        {
            if (coop) DrawCursor(seats[1].Cursor, seats[1].Color, true);
            DrawCursor(seats[0].Cursor, seats[0].Color, false);
        }
    }

    private void DrawWall(int x0, int y0)
    {
        for (var y = 0; y < CellSize; y++)
        for (var x = 0; x < CellSize; x++)
        {
            var edge = x == 0 || y == 0 ? .30f : x == 6 || y == 6 ? .07f : (x + y) % 3 == 0 ? .19f : .13f;
            lit.Set(x0 + x, y0 + y, edge * .9f, edge * .95f, edge * 1.1f);
        }
    }

    private void DrawRay(Ray ray, float strength, bool live)
    {
        var from = Cell.At(ray.From);
        var (ax, ay) = Centre(from);
        var next = from.Ahead(ray.Dir);
        int dx = ray.Dir == Direction.East ? 1 : ray.Dir == Direction.West ? -1 : 0;
        int dy = ray.Dir == Direction.South ? 1 : ray.Dir == Direction.North ? -1 : 0;
        // Emitters fire from their nozzle; beams stop at the edge of whatever absorbs them, or the bench edge.
        var start = bench[ray.From].Kind == Kind.Emitter ? 3 : 0;
        int length;
        if (!next.Inside) length = 3;
        else length = bench[next.Index].Kind switch
        {
            Kind.Empty or Kind.Mirror or Kind.Splitter or Kind.Filter => CellSize,
            Kind.Target or Kind.Sensor or Kind.Emitter => CellSize - 2,
            _ => CellSize - 3
        };
        var (r, g, b) = BeamRgb(ray.Bands);
        for (var i = start; i <= length; i++)
        {
            var x = ax + i * dx; var y = ay + i * dy;
            var flick = .88f + .12f * Pulse(step * .23f + (x + y) * .4f);
            var k = .82f * strength * flick;
            lit.Add(x, y, r * k, g * k, b * k);
            lit.Add(x - dy, y - dx, r * k * .14f, g * k * .14f, b * k * .14f);
            lit.Add(x + dy, y + dx, r * k * .14f, g * k * .14f, b * k * .14f);
            if (live)
            {
                // Packets of energy travelling along the beam, continuous from cell to cell.
                var phase = ((x * dx + y * dy - step) % 11 + 11) % 11;
                if (phase == 0) lit.Add(x, y, .35f * strength, .35f * strength, .35f * strength);
            }
        }
    }

    private void DrawPiece(Cell cell, Piece p, float k)
    {
        var (x, y) = Centre(cell);
        switch (p.Kind)
        {
            case Kind.Emitter:
            {
                var col = MixColor(p.Bands);
                int dx = p.Facing == Direction.East ? 1 : p.Facing == Direction.West ? -1 : 0;
                int dy = p.Facing == Direction.South ? 1 : p.Facing == Direction.North ? -1 : 0;
                // A solid steel housing with a coloured mouth on the side it fires from.
                for (var j = -3; j <= 3; j++)
                for (var i = -3; i <= 3; i++)
                {
                    var along = i * dx + j * dy; // -3 back .. +3 front
                    var across = Math.Abs(i * dy + j * dx);
                    if (along == 3 || across == 3 || along < -2) continue;
                    var edge = across == 2 || along == -2;
                    SetC(x + i, y + j, Color.FromArgb(120, 135, 155), (edge ? .55f : .3f) * k);
                }
                for (var q = -1; q <= 1; q++) SetC(x + 2 * dx + q * dy, y + 2 * dy + q * dx, col, .9f * k);
                SetC(x + dx, y + dy, col, .45f * k);
                SetC(x + 3 * dx, y + 3 * dy, col, .8f * k);
                break;
            }
            case Kind.Target: DrawTarget(cell, p); break;
            case Kind.Sensor:
            {
                var hot = trace.TrippedSensors.Contains(cell.Index);
                var blink = hot && (step / 4) % 2 == 0;
                for (var j = -3; j <= 3; j++)
                for (var i = -3; i <= 3; i++)
                {
                    var d = Math.Abs(i) + Math.Abs(j);
                    if (d == 3) SetC(x + i, y + j, hot ? Alarm : Color.FromArgb(150, 150, 170), (hot ? (blink ? 1f : .5f) : .42f) * k);
                    else if (d < 3) SetC(x + i, y + j, Color.FromArgb(18, 12, 16), k);
                }
                SetC(x, y, hot ? Color.White : Alarm, hot ? (blink ? .9f : .3f) : .45f);
                break;
            }
            case Kind.Mirror:
            {
                var s = p.Back ? 1 : -1;
                var hot = changedCell == cell.Index && step - changedAt < 6 ? 1.25f : 1;
                for (var i = -3; i <= 3; i++)
                {
                    var edge = Math.Abs(i) == 3;
                    SetC(x + i, y + i * s, edge ? Color.FromArgb(90, 105, 120) : Color.FromArgb(215, 228, 240), (edge ? .8f : .82f) * k * hot);
                }
                // A dark backing line on one side gives the mirror body at 7 pixels.
                for (var i = -2; i <= 2; i++) SetC(x + i + 1, y + i * s, Color.FromArgb(25, 30, 38), .9f * k, true);
                if (p.Fixed) Rivets(x, y, p.Back);
                break;
            }
            case Kind.Splitter:
            {
                var s = p.Back ? 1 : -1;
                var hot = changedCell == cell.Index && step - changedAt < 6 ? 1.25f : 1;
                for (var i = -3; i <= 3; i++)
                {
                    var on = (i & 1) == 0;
                    var edge = Math.Abs(i) == 3;
                    SetC(x + i, y + i * s, edge ? Color.FromArgb(110, 90, 40) : Gold, (edge ? .7f : on ? .85f : .4f) * k * hot);
                }
                // Dark glass edges either side so the half-silvered line reads even under bright beams.
                for (var i = -2; i <= 2; i++)
                {
                    SetC(x + i + 1, y + i * s, Color.FromArgb(30, 26, 12), .9f * k, true);
                    SetC(x + i - 1, y + i * s, Color.FromArgb(30, 26, 12), .9f * k, true);
                }
                if (p.Fixed) Rivets(x, y, p.Back);
                break;
            }
            case Kind.Filter:
            {
                var col = MixColor(p.Bands);
                for (var j = -2; j <= 2; j++)
                for (var i = -2; i <= 2; i++)
                {
                    var ring = Math.Abs(i) == 2 || Math.Abs(j) == 2;
                    if (ring && Math.Abs(i) == 2 && Math.Abs(j) == 2) continue;
                    SetC(x + i, y + j, col, (ring ? .62f : .3f) * k);
                }
                SetC(x, y, col, .75f * k);
                if (p.Fixed)
                {
                    SetC(x - 3, y - 3, Color.FromArgb(110, 120, 135), .8f); SetC(x + 3, y - 3, Color.FromArgb(110, 120, 135), .8f);
                    SetC(x - 3, y + 3, Color.FromArgb(110, 120, 135), .8f); SetC(x + 3, y + 3, Color.FromArgb(110, 120, 135), .8f);
                }
                break;
            }
        }
    }

    private void Rivets(int x, int y, bool back)
    {
        var steel = Color.FromArgb(120, 130, 145);
        var s = back ? -1 : 1;
        SetC(x - 3, y - 3 * s, steel, .85f); SetC(x + 3, y + 3 * s, steel, .85f);
        SetC(x - 2, y - 3 * s, steel, .35f); SetC(x + 2, y + 3 * s, steel, .35f);
    }

    private void DrawTarget(Cell cell, Piece p)
    {
        var (x, y) = Centre(cell);
        var want = MixColor(p.Bands);
        var got = trace.Received[cell.Index];
        var done = got == p.Bands;
        var spoiled = (got & ~p.Bands) != 0;
        int wx = p.Facing == Direction.East ? 1 : p.Facing == Direction.West ? -1 : 0;
        int wy = p.Facing == Direction.South ? 1 : p.Facing == Direction.North ? -1 : 0;
        // Housing ring in the wanted colour, open on the window side, with bright jaws at the window.
        for (var j = -2; j <= 2; j++)
        for (var i = -2; i <= 2; i++)
        {
            var ring = Math.Abs(i) == 2 || Math.Abs(j) == 2;
            var window = (wx != 0 && i == 2 * wx) || (wy != 0 && j == 2 * wy);
            if (ring && window && (wx != 0 ? Math.Abs(j) < 2 : Math.Abs(i) < 2)) continue;
            if (ring) SetC(x + i, y + j, want, done ? .75f : .55f);
            else SetC(x + i, y + j, want, done ? .5f : .14f);
        }
        SetC(x + 3 * wx - wy, y + 3 * wy - wx, want, .5f);
        SetC(x + 3 * wx + wy, y + 3 * wy + wx, want, .5f);
        if (done)
        {
            SetC(x, y, Color.White, .8f);
            var (r, g, b) = BeamRgb(p.Bands);
            lit.Glow(x, y, 3, r, g, b, .12f + .06f * Pulse(step * .15f));
        }
        else if (got != 0)
        {
            // What's arriving shows in the core: a missing band reads as the wrong colour, extra light flashes.
            var flash = spoiled && (step / 5) % 2 == 0;
            SetC(x, y, flash ? Alarm : MixColor(got), .8f);
        }
    }

    private void DrawCursor(Cell c, Color color, bool second)
    {
        var (x, y) = Centre(c);
        var k = .75f + .25f * Pulse(step * .22f);
        if (!second)
            foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            {
                SetC(x + 3 * sx, y + 3 * sy, color, k);
                SetC(x + 2 * sx, y + 3 * sy, color, k * .8f);
                SetC(x + 3 * sx, y + 2 * sy, color, k * .8f);
            }
        else
            for (var i = -1; i <= 1; i++)
            {
                SetC(x + i, y - 3, color, k); SetC(x + i, y + 3, color, k);
                SetC(x - 3, y + i, color, k); SetC(x + 3, y + i, color, k);
            }
    }

    // ---------- HUD, tray and cards ----------

    private void DrawHud()
    {
        for (var y = 0; y < BenchY; y++)
        for (var x = 0; x < 64; x++) lit.Set(x, y, .012f, .018f, .028f);
        var info = Phase == LabPhase.Play ? Describe() : null;
        if (info != null) { TinyFont.DrawCentered(SetPen.With(.75f), 32, 0, info.Value.Color, info.Value.Text); return; }
        var lab = LabCampaign.LabOf(levelIndex);
        var code = $"{lab}-{levelIndex - LabCampaign.FirstOf(lab) + 1}";
        TinyFont.Draw(SetPen.With(.8f), 1, 0, Theme, code);
        var scoreText = score.ToString();
        TinyFont.Draw(SetPen.With(.7f), 64 - TinyFont.Width(scoreText), 0, Gold, scoreText);
        // A lamp per target, lit once it has exactly its colour.
        var targets = Level.Targets;
        var w = targets.Count * 4 - 1;
        var x0 = 34 - w / 2 - 2;
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            var col = MixColor(Level.Fixture(t).Bands);
            var on = trace.Satisfied(Level, t);
            for (var j = 0; j < 3; j++)
            for (var q = 0; q < 3; q++)
                if (on || j == 0 || j == 2 || q == 0 || q == 2) SetC(x0 + i * 4 + q, 1 + j, col, on ? .9f : .35f);
        }
        if (trace.TrippedSensors.Count > 0 && (step / 5) % 2 == 0)
            SetC(x0 + targets.Count * 4 + 1, 2, Alarm, .9f);
    }

    /// <summary>What the cursor is over, shown in the HUD for a moment after it moves onto a fixture.</summary>
    private (string Text, Color Color)? Describe()
    {
        var seat = coop && seats[1].MovedAt > seats[0].MovedAt ? seats[1] : seats[0];
        if (step - seat.MovedAt > 75 || step < introUntil) return null;
        var p = bench[seat.Cursor.Index];
        return p.Kind switch
        {
            Kind.Target => ($"WANTS {Bands.Name(p.Bands)}", MixColor(p.Bands)),
            Kind.Sensor => ("KEEP DARK", Alarm),
            Kind.Emitter => ($"{Bands.Name(p.Bands)} LASER", MixColor(p.Bands)),
            Kind.Wall => ("WALL", Pale),
            Kind.Mirror or Kind.Splitter or Kind.Filter when p.Fixed => ("BOLTED DOWN", Pale),
            Kind.Filter => ($"PASSES {Bands.Name(p.Bands)}", MixColor(p.Bands)),
            Kind.Splitter => ("SPLITTER", Gold),
            Kind.Mirror => ("MIRROR", Pale),
            _ => null
        };
    }

    private void DrawTray()
    {
        for (var y = TrayY - 1; y < 64; y++)
        for (var x = 0; x < 64; x++) lit.Set(x, y, .010f, .014f, .022f);
        for (var x = 0; x < 63; x++) lit.Set(x, TrayY - 1, .05f, .06f, .075f);
        for (var s = 0; s < slots.Length; s++)
        {
            var x0 = 1 + s * 13;
            var part = slots[s];
            var left = tray[(int)part];
            var piece = Piece.Of(part, seats[0].Slot == s && seats[0].Back);
            DrawTrayIcon(x0 + 3, TrayY + 4, piece, left > 0 ? 1 : .3f);
            TinyFont.Draw(SetPen.With(left > 0 ? .8f : .3f), x0 + 8, TrayY + 2, Pale, left.ToString());
            var sel0 = Phase == LabPhase.Play && seats[0].Slot == s;
            var sel1 = Phase == LabPhase.Play && coop && seats[1].Slot == s;
            if (sel0) for (var x = x0; x < x0 + 12; x++) SetC(x, 63, seats[0].Color, .85f);
            if (sel1) for (var x = x0; x < x0 + 12; x++) SetC(x, TrayY, seats[1].Color, .85f);
        }
        if (slots.Length == 0) TinyFont.DrawCentered(SetPen.With(.5f), 32, TrayY + 2, Pale, "NO PARTS");
    }

    private void DrawTrayIcon(int x, int y, Piece p, float k)
    {
        switch (p.Kind)
        {
            case Kind.Mirror:
                for (var i = -3; i <= 3; i++) SetC(x + i, y + (p.Back ? i : -i), Color.FromArgb(215, 228, 240), (Math.Abs(i) == 3 ? .4f : .8f) * k);
                break;
            case Kind.Splitter:
                for (var i = -3; i <= 3; i++) SetC(x + i, y + (p.Back ? i : -i), Gold, ((i & 1) == 0 ? .85f : .4f) * k);
                break;
            case Kind.Filter:
                var col = MixColor(p.Bands);
                for (var j = -2; j <= 2; j++)
                for (var i = -2; i <= 2; i++)
                {
                    var ring = Math.Abs(i) == 2 || Math.Abs(j) == 2;
                    if (ring && Math.Abs(i) == 2 && Math.Abs(j) == 2) continue;
                    SetC(x + i, y + j, col, (ring ? .62f : .3f) * k);
                }
                SetC(x, y, col, .75f * k);
                break;
        }
    }

    private void DrawIntro()
    {
        Dim(.3f, 0, BenchY, 64, TrayY - BenchY);
        var lab = LabCampaign.LabOf(levelIndex);
        Panel(2, 17, 60, 27, Theme);
        TinyFont.DrawCentered(SetPen.With(.7f), 32, 20, Theme, $"LAB {lab}  {levelIndex - LabCampaign.FirstOf(lab) + 1}/{LabCampaign.LastOf(lab) - LabCampaign.FirstOf(lab) + 1}");
        TinyFont.DrawCentered(SetPen.With(.85f), 32, 28, Pale, Level.Name);
        TinyFont.DrawCentered(SetPen.With(.8f), 32, 36, Gold, Level.Lesson);
    }

    private void DrawPowered()
    {
        Panel(5, 18, 54, 26, Good);
        TinyFont.DrawCentered(SetPen.With(.8f), 32, 21, Good, "CHARGED");
        TinyFont.DrawCentered(SetPen.With(.85f), 32, 28, Gold, $"+{lastAward}");
        var parts = PartsPlaced;
        var line = hints > 0 ? $"HINTS {hints}" : parts <= Level.Solution.Count ? $"{parts} PARTS  PAR" : $"{parts} PARTS";
        TinyFont.DrawCentered(SetPen.With(.6f), 32, 36, Pale, line);
    }

    private void DrawFinish()
    {
        Dim(.25f, 0, 0, 64, 64);
        Panel(3, 10, 58, 44, Gold);
        TinyFont.DrawCentered(SetPen.With(.75f), 32, 14, Pale, "LAB ONLINE");
        TinyFont.DrawCentered(SetPen.With(.8f), 32, 22, Good, "ALL LIT", 2);
        TinyFont.DrawCentered(SetPen.With(.85f), 32, 36, Gold, score.ToString());
        var played = LabCampaign.Levels.Count - LabCampaign.FirstOf(startLab);
        TinyFont.DrawCentered(SetPen.With(.6f), 32, 45, Pale, $"{played} CHAMBERS");
    }

    private void DrawBriefing()
    {
        lit.Clear(.010f, .014f, .020f);
        TinyFont.DrawCentered(SetPen.With(.85f), 32, 0, Pale, "LASER LAB");
        // The rule of the game in one picture: red and green meet in a splitter and leave as yellow.
        var t = step % 120;
        for (var x = 4; x <= 31; x++) lit.Add(x, 14, .8f, .08f, .05f);
        for (var y = 23; y >= 14; y--) lit.Add(31, y, .07f, .78f, .1f);
        for (var x = 32; x <= 52; x++) lit.Add(x, 14, .85f, .8f, .12f);
        for (var y = 13; y >= 8; y--) lit.Add(31, y, .85f, .8f, .12f);
        for (var i = -3; i <= 3; i++) SetC(31 + i, 14 - i, (i & 1) == 0 ? Gold : ColorFx.Dim(Gold, .5f), .85f);
        for (var j = -2; j <= 2; j++) { SetC(2, 14 + j, MixColor(Bands.R), .35f); SetC(31 + j, 25, MixColor(Bands.G), .35f); }
        var yellow = MixColor(Bands.R | Bands.G);
        for (var j = -2; j <= 2; j++) { SetC(55, 14 + j, yellow, .6f); SetC(57, 14 + j, yellow, .6f); }
        SetC(56, 12, yellow, .6f); SetC(56, 16, yellow, .6f);
        SetC(56, 14, t > 40 ? Color.White : yellow, t > 40 ? .9f : .2f);
        for (var j = -1; j <= 1; j++) SetC(31 + j, 7, Alarm, .4f);
        lit.Add(4 + t % 28, 14, .5f, .5f, .5f);

        var name = LabCampaign.Labs[labChoice - 1].Name;
        var arrows = unlockedLab > 1;
        TinyFont.DrawCentered(SetPen.With(.8f), 32, 29, LabCampaign.Labs[labChoice - 1].Theme, $"LAB {labChoice}");
        if (arrows)
        {
            if (labChoice > 1) TinyFont.Draw(SetPen.With(.5f + .3f * Pulse(step * .2f)), 14, 29, Pale, "<");
            if (labChoice < unlockedLab) TinyFont.Draw(SetPen.With(.5f + .3f * Pulse(step * .2f)), 47, 29, Pale, ">");
        }
        TinyFont.DrawCentered(SetPen.With(.75f), 32, 35, Pale, name);
        TinyFont.DrawCentered(SetPen.With(.65f), 32, 43, MixColor(Bands.G), "GRN PLACE/TURN");
        TinyFont.DrawCentered(SetPen.With(.65f), 32, 49, MixColor(Bands.R), "RED LIFT");
        var page = (step / 60) % 3;
        TinyFont.DrawCentered(SetPen.With(.65f), 32, 55, page == 2 ? Gold : MixColor(Bands.B),
            page == 0 ? "BLU NEXT PART" : page == 1 ? "HOLD BLU: HINT" : "GREEN TO START");
    }

    // ---------- Pixel helpers ----------

    private void SetC(int x, int y, Color c, float k, bool mixOnly = false)
    {
        if (mixOnly) { lit.Mix(x, y, c.R / 255f, c.G / 255f, c.B / 255f, .7f); return; }
        lit.Set(x, y, c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);
    }

    private void AddC(int x, int y, Color c, float k) => lit.Add(x, y, c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);

    private void Box(int x, int y, int w, int h, Color c, float k, bool add)
    {
        for (var i = 0; i < w; i++)
        {
            Plot(x + i, y); Plot(x + i, y + h - 1);
        }
        for (var j = 1; j < h - 1; j++) { Plot(x, y + j); Plot(x + w - 1, y + j); }
        void Plot(int px, int py) { if (add) AddC(px, py, c, k); else SetC(px, py, c, k); }
    }

    private void Panel(int x, int y, int w, int h, Color edge)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) lit.Set(x + i, y + j, .012f, .016f, .024f);
        Box(x, y, w, h, edge, .55f, false);
    }

    private void Dim(float f, int x, int y, int w, int h)
    {
        for (var j = y; j < y + h; j++)
        for (var i = x; i < x + w; i++) lit.Shade(i, j, f);
    }

    private static float Pulse(float phase) => .5f + .5f * MathF.Sin(phase);

    /// <summary>Lets the font and Core effects draw into the lit canvas, setting or adding light at a gain.</summary>
    private sealed class Pen(LitCanvas lit, bool add) : IDisplay
    {
        private float gain = 1;
        public Pen With(float k) { gain = k; return this; }
        public int Width => 64;
        public int Height => 64;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color c)
        {
            if (add) lit.Add(x, y, c.R / 255f * gain, c.G / 255f * gain, c.B / 255f * gain);
            else lit.Set(x, y, c.R / 255f * gain, c.G / 255f * gain, c.B / 255f * gain);
        }
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
        {
            for (var j = 0; j < height; j++)
            for (var i = 0; i < width; i++)
                if (fillColor != null || i == 0 || j == 0 || i == width - 1 || j == height - 1)
                    SetPixel(x + i, y + j, fillColor != null && i > 0 && j > 0 && i < width - 1 && j < height - 1 ? fillColor.Value : color);
        }
    }
}
