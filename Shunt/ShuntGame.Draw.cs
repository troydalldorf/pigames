using System.Drawing;
using Core.Display;
using Core.Fonts;
using Shunt.Bits;

namespace Shunt;

public sealed partial class ShuntGame
{
    // ---------- Palette ----------

    private static Color C(int r, int g, int b) => Color.FromArgb(r, g, b);

    internal static readonly Color Gold = C(255, 200, 60);
    internal static readonly Color Lamp = C(255, 214, 80);
    internal static readonly Color LampHot = C(255, 250, 200);
    internal static readonly Color Socket = C(150, 112, 20);
    internal static readonly Color CrateBody = C(178, 94, 26);
    internal static readonly Color CrateEdge = C(120, 58, 14);
    internal static readonly Color CrateBrace = C(250, 160, 60);
    internal static readonly Color OrangeLit = C(255, 130, 20);
    internal static readonly Color BlueLit = C(40, 130, 255);
    internal static readonly Color Wall = C(30, 32, 58);
    internal static readonly Color WallTop = C(66, 72, 116);
    internal static readonly Color WallSeam = C(22, 23, 42);
    internal static readonly Color Floor = C(13, 13, 18);
    internal static readonly Color FloorDot = C(26, 26, 32);
    internal static readonly Color Ice = C(10, 38, 60);
    internal static readonly Color IceGlint = C(150, 215, 245);
    internal static readonly Color PitRim = C(110, 30, 18);
    internal static readonly Color Ember = C(255, 110, 30);
    internal static readonly Color Dirt = C(150, 105, 70);
    internal static readonly Color DustColor = C(110, 100, 90);
    internal static readonly Color Patch = C(48, 34, 26);
    internal static readonly Color Bot1 = C(60, 220, 255);
    internal static readonly Color Bot2 = C(255, 90, 200);
    internal static readonly Color HintBlue = C(60, 140, 255);
    internal static readonly Color Warning = C(255, 60, 40);
    internal static readonly Color Dull = C(90, 90, 104);
    internal static readonly Color CardBack = C(8, 8, 12);
    internal static readonly Color PalletWood = C(150, 92, 44);
    internal static readonly Color PalletSlat = C(200, 140, 70);
    internal static readonly Color Rail = C(55, 55, 66);
    internal static readonly Color Sleeper = C(34, 24, 16);
    internal static readonly Color Engine = C(70, 30, 26);
    internal static readonly Color EngineTop = C(110, 50, 40);
    internal static readonly Color Wagon = C(30, 34, 44);
    internal static readonly Color WagonTop = C(50, 56, 70);
    internal static readonly Color Sodium = C(255, 150, 40);
    internal static readonly Color CrackGlow = C(200, 60, 10);
    internal static readonly Color Tiles = C(10, 18, 28);
    internal static readonly Color Grout = C(14, 24, 36);
    internal static readonly Color Frost = C(36, 56, 78);
    internal static readonly Color FanBlade = C(50, 80, 110);
    internal static readonly Color Snow = C(170, 200, 230);
    internal static readonly Color Beam = C(255, 235, 170);
    internal static readonly Color Rain = C(90, 110, 150);
    internal static readonly Color[] Rainbow = { C(255, 60, 60), C(255, 170, 30), C(255, 240, 60), C(60, 230, 90), C(60, 160, 255), C(200, 80, 255) };

    private static readonly string[] StarGlyph = { "00100", "01110", "11111", "01110", "01010" };

    private readonly Canvas canvas = new();

    private static Color Scale(Color c, float f) =>
        Color.FromArgb(Math.Clamp((int)(c.R * f), 0, 255), Math.Clamp((int)(c.G * f), 0, 255), Math.Clamp((int)(c.B * f), 0, 255));

    private static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private Color BotColor(int bot) => mode == ShuntMode.Duel ? (bot == 0 ? OrangeLit : BlueLit) : bot == 0 ? Bot1 : Bot2;

    // ---------- Layout ----------

    private int Pitch => Layout().S;

    /// <summary>The room's left, top and cell size on the panel.</summary>
    private (int Ox, int Oy, int S) Layout()
    {
        var y = yard;
        var top = 6;
        var room = mode == ShuntMode.Duel ? 52 : 58;
        var s = Math.Min(8, Math.Min(64 / y.Width, room / y.Height));
        return ((64 - y.Width * s) / 2, top + (room - y.Height * s) / 2, s);
    }

    private (int X, int Y) CellPos(int cell)
    {
        var (ox, oy, s) = Layout();
        return (ox + yard.X(cell) * s, oy + yard.Y(cell) * s);
    }

    private (float X, float Y) CellCentre(int cell)
    {
        var (x, y) = CellPos(cell);
        var s = Pitch;
        return (x + (s - 1) / 2f, y + (s - 1) / 2f);
    }

    // ---------- Light (dark rooms) ----------

    private float[] lightMap = Array.Empty<float>();

    private void BuildLight()
    {
        if (lightMap.Length != yard.Cells) lightMap = new float[yard.Cells];
        if (!yard.Dark || Phase is ShuntPhase.Pick)
        {
            Array.Fill(lightMap, 1f);
            return;
        }
        var lightsOn = Phase is ShuntPhase.Clear ? Math.Min(1, PhaseSteps / 20f) : Phase is ShuntPhase.Bonus or ShuntPhase.Jackpot ? 1 : 0;
        for (var i = 0; i < yard.Cells; i++)
        {
            float x = yard.X(i), y = yard.Y(i);
            var l = 0.08f;
            for (var b = 0; b < room.Bots.Length; b++)
            {
                var (bx, by) = BotCellF(b);
                // The headlamp reaches further in front.
                var fx = bx + Bits.Yard.Dx[faces[b]] * 0.8f;
                var fy = by + Bits.Yard.Dy[faces[b]] * 0.8f;
                var d = MathF.Min(MathF.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by)) * 1.1f, MathF.Sqrt((x - fx) * (x - fx) + (y - fy) * (y - fy)));
                l = MathF.Max(l, 1.1f * (1 - d / 3.1f));
            }
            foreach (var c in room.Crates)
            {
                if (!Rules.Seated(yard, c)) continue;
                var d = MathF.Sqrt((x - yard.X(c.Cell)) * (x - yard.X(c.Cell)) + (y - yard.Y(c.Cell)) * (y - yard.Y(c.Cell)));
                l = MathF.Max(l, 1 - d / 2.6f);
            }
            lightMap[i] = Math.Clamp(MathF.Max(l, lightsOn), 0, 1);
        }
    }

    private (float X, float Y) BotCellF(int b)
    {
        var cell = room.Bots[b];
        var a = botAnims[b];
        float x = yard.X(cell), y = yard.Y(cell);
        if (step < a.Start + a.Dur && a.To == cell)
        {
            var f = (step - a.Start) / (float)a.Dur;
            x = yard.X(a.From) + (x - yard.X(a.From)) * f;
            y = yard.Y(a.From) + (y - yard.Y(a.From)) * f;
        }
        return (x, y);
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        canvas.Clear();
        switch (Phase)
        {
            case ShuntPhase.Pick:
                DrawPick();
                break;
            default:
                DrawGame();
                break;
        }
        int dx = 0, dy = 0;
        if (step < shakeUntil)
        {
            dx = random.Next(3) - 1;
            dy = random.Next(3) - 1;
        }
        canvas.Blit(display, dx, dy);
    }

    /// <summary>Average brightness of the last frame, 0-255 (for tests: the panel browns out on bright frames).</summary>
    public double LastBrightness => canvas.LastBrightness;

    private void DrawGame()
    {
        DrawScene(canvas, theme, Phase == ShuntPhase.Jackpot ? 1 : power);
        BuildLight();
        if (Phase == ShuntPhase.Card)
        {
            DrawCard();
            return;
        }
        DrawRoom(canvas);
        DrawHud();
        foreach (var r in rings) r.Draw(canvas);
        dust.Draw(canvas);
        sparks.Draw(canvas);
        DrawCallouts();
        if (Rewinding)
            for (var y = 6; y < 64; y += 3)
            for (var x = 0; x < 64; x++)
                canvas.Add(x, y, C(20, 70, 90), 1);

        switch (Phase)
        {
            case ShuntPhase.Intro when mode == ShuntMode.Duel:
                DrawCountdown();
                break;
            case ShuntPhase.Bonus:
                DrawBonus();
                break;
            case ShuntPhase.Jackpot:
                DrawJackpot();
                break;
            case ShuntPhase.RoundOver:
                DrawRoundOver();
                break;
            case ShuntPhase.Over:
                DrawOver();
                break;
        }
        fireworks.Draw(canvas);
    }

    private void DrawRoom(Canvas c)
    {
        var (ox, oy, s) = Layout();
        var y = yard;
        var intro = Phase == ShuntPhase.Intro && mode != ShuntMode.Duel ? PhaseSteps : 999;
        var t = step / (float)StepsPerSecond;
        var clearing = Phase == ShuntPhase.Clear ? PhaseSteps : -1;

        // The room's shadow on the scene below it.
        for (var i = 0; i < y.Cells; i++)
        {
            if (y.Tiles[i] == Tile.Out || intro < y.X(i) + y.Y(i)) continue;
            var (x0, y0) = CellPos(i);
            c.Fill(x0 + 1, y0 + 1, s, s, Color.Black);
        }

        for (var i = 0; i < y.Cells; i++)
        {
            var tile = y.Tiles[i];
            if (tile == Tile.Out) continue;
            var age = intro - (y.X(i) + y.Y(i));
            if (age < 0) continue;
            var (x0, y0) = CellPos(i);
            var k = lightMap[i];
            if (tile == Tile.Wall)
            {
                var (ck, cc) = ChaseLight(i);
                var kk = MathF.Max(k, 0.35f);
                if (clearing is >= 0 and < 8) kk = clearing % 4 < 2 ? 1.4f : 0.6f;
                c.Fill(x0, y0, s, s, Wall, kk);
                c.Fill(x0, y0, s, 1, WallTop, kk);
                c.Fill(x0, y0 + s / 2, s, 1, WallSeam, kk);
                if (ck > 0)
                {
                    // A lamp set in the wall, lit by the chase.
                    c.Fill(x0 + s / 2 - 1, y0 + s / 2 - 1, 2, 2, cc, ck);
                    c.AddRect(x0, y0, s, s, cc, ck * 0.25f);
                }
            }
            else
            {
                c.Fill(x0, y0, s, s, Floor, MathF.Max(k, 0.25f));
                if (tile == Tile.Ice)
                {
                    c.Fill(x0, y0, s, s, Ice, k);
                    for (var j = 0; j < s; j++)
                    {
                        var g = (y.X(i) * s + j + y.Y(i) * s + j - (int)(t * 14)) % 24;
                        if (g is 0 or 1 or -23 or -22) c.Set(x0 + j, y0 + j, IceGlint, k);
                    }
                }
                else c.Set(x0 + s / 2, y0 + s / 2, FloorDot, k);
                if (tile == Tile.Pit)
                {
                    if (room.PitOpen(y, i))
                    {
                        c.Fill(x0, y0, s, s, Color.Black);
                        c.Frame(x0, y0, s, s, PitRim, MathF.Max(k, 0.3f));
                        for (var e = 0; e < 2; e++)
                        {
                            var h = (int)(t * 6) + i * 7 + e * 13;
                            c.Set(x0 + 1 + h * 37 % (s - 2), y0 + 1 + h * 53 % (s - 2), Ember, MathF.Max(k, 0.3f) * (0.3f + 0.4f * MathF.Abs(MathF.Sin(t * 5 + e + i))));
                        }
                    }
                    else
                    {
                        c.Fill(x0 + 1, y0 + 1, s - 2, s - 2, Patch, k);
                        c.Fill(x0 + 1, y0 + s / 2, s - 2, 1, Scale(Patch, 1.5f), k);
                    }
                }
                var sock = y.Sockets[i];
                if (sock != Bits.Socket.None)
                {
                    var sc = sock switch { Bits.Socket.Orange => C(170, 70, 10), Bits.Socket.Blue => C(20, 60, 170), _ => Socket };
                    var pk = MathF.Max(k, 0.4f) * (0.75f + 0.25f * MathF.Sin(t * 3 + i));
                    c.Frame(x0 + 1, y0 + 1, s - 2, s - 2, sc, pk);
                }
            }
            if (age < 6) c.AddRect(x0, y0, s, 1, C(210, 220, 255), (1 - age / 6f) * 0.7f);
            if (age < 6) c.AddRect(x0, y0, 1, s, C(210, 220, 255), (1 - age / 6f) * 0.7f);
        }
        var built = intro > y.Width + y.Height;

        // Tread marks.
        foreach (var (cell, dir, at) in treads)
        {
            var a = (step - at) / 80f;
            var (x0, y0) = CellPos(cell);
            var k = (1 - a) * 0.6f * lightMap[cell];
            if (dir % 2 == 1)
            {
                c.Add(x0 + 1, y0 + s - 2, C(70, 60, 50), k);
                c.Add(x0 + s - 2, y0 + s - 2, C(70, 60, 50), k);
            }
            else
            {
                c.Add(x0 + 1, y0 + s / 2, C(70, 60, 50), k);
                c.Add(x0 + s - 2, y0 + s / 2 + 1, C(70, 60, 50), k);
            }
        }

        // Glow around lit crates.
        foreach (var cr in room.Crates)
        {
            if (!Rules.Seated(y, cr)) continue;
            var (x0, y0) = CellPos(cr.Cell);
            var col = cr.Kind switch { CrateKind.Orange => OrangeLit, CrateKind.Blue => BlueLit, _ => Lamp };
            for (var j = -1; j <= s; j++)
            for (var i = -1; i <= s; i++)
                if (i < 0 || j < 0 || i >= s || j >= s) c.Add(x0 + i, y0 + j, col, 0.3f);
        }

        // The hint: the walk to the next push, marching.
        if (hintPath.Length > 0)
        {
            var on = (step - hintAt) / 3;
            for (var n = 0; n < hintPath.Length; n++)
            {
                if ((n + on) % 3 != 0 && n != hintPath.Length - 1) continue;
                var (x0, y0) = CellPos(hintPath[n]);
                c.Fill(x0 + s / 2 - 1, y0 + s / 2 - 1, 2, 2, HintBlue, n == hintPath.Length - 1 ? 0.6f + 0.4f * MathF.Sin(step * 0.4f) : 1);
            }
        }

        if (!built) return;

        // Pallets.
        for (var pi = 0; pi < room.Pallets.Count; pi++)
        {
            var p = room.Pallets[pi];
            var (x0, y0) = CellPos(p.A);
            if (palletAnims.TryGetValue(pi, out var pa) && pa.To == p && step < pa.Start + WalkSteps + 1)
            {
                var f = (step - pa.Start) / (float)(WalkSteps + 1);
                var (fx, fy) = CellPos(pa.From.A);
                x0 = (int)MathF.Round(fx + (x0 - fx) * f);
                y0 = (int)MathF.Round(fy + (y0 - fy) * f);
            }
            var seated = Rules.PalletSeated(y, p);
            int w = p.Horizontal ? 2 * s : s, h = p.Horizontal ? s : 2 * s;
            var k = MathF.Max(lightMap[p.A], seated ? 0.9f : 0);
            var body = seated ? Lamp : PalletWood;
            c.Fill(x0, y0, w, h, seated ? LampHot : CrateEdge, k);
            c.Fill(x0 + 1, y0 + 1, w - 2, h - 2, body, k);
            for (var q = 2; q < (p.Horizontal ? w : h) - 1; q += 3)
                if (p.Horizontal) c.Fill(x0 + q, y0 + 1, 1, h - 2, seated ? LampHot : PalletSlat, k);
                else c.Fill(x0 + 1, y0 + q, w - 2, 1, seated ? LampHot : PalletSlat, k);
            if (seatFlash.TryGetValue(-1 - p.A, out var fl) && step - fl < 5) c.Fill(x0, y0, w, h, Color.White, 1);
        }

        // Crates.
        var jammedRed = stuck && (step - stuckAt) % 16 < 8;
        foreach (var cr in room.Crates)
        {
            var (x0, y0) = CellPos(cr.Cell);
            if (crateAnims.TryGetValue(cr.Id, out var an) && an.Path[^1] == cr.Cell && !an.Fell)
                (x0, y0) = CrateAt(an.Path, an.Start, s, ref x0, ref y0);
            var seated = Rules.Seated(y, cr);
            var k = MathF.Max(lightMap[cr.Cell], seated ? 0.9f : 0);
            var red = jammedRed && Rules.Cornered(y, cr) || mode == ShuntMode.Duel && jammedSince.TryGetValue(cr.Id, out var js) && (step - js) % 8 < 4;
            if (red) x0 += step % 4 < 2 ? 1 : -1;
            DrawCrate(c, x0, y0, s, cr.Kind, seated, k, red);
            if (seatFlash.TryGetValue(cr.Id, out var fl) && step - fl < 5) c.Fill(x0, y0, s, s, Color.White, 1);
            else if (seated && (step / 9 + cr.Id * 5) % 17 == 0)
                c.Set(x0 + 1 + (step / 9 * 3 + cr.Id) % (s - 2), y0 + 1 + (step / 9 * 5) % (s - 2), Color.White, 0.9f);
        }
        // Crates falling into pits: shrink into the dark.
        foreach (var (id, an) in crateAnims)
        {
            if (!an.Fell) continue;
            var dur = WalkSteps + (an.Path.Length - 2) * SlideStepsPerCell;
            if (step >= an.Start + dur + 4) continue;
            int x0 = 0, y0 = 0;
            (x0, y0) = CrateAt(an.Path, an.Start, s, ref x0, ref y0);
            var shrink = Math.Clamp((step - an.Start - dur) / 4f, 0, 1);
            var inset = (int)(shrink * s / 2);
            if (inset * 2 < s) DrawCrate(c, x0 + inset, y0 + inset, s - inset * 2, an.Kind, false, 1 - shrink * 0.6f, false);
        }

        // Ghosts of where the robot was, while rewinding.
        if (Rewinding)
            for (var g = 0; g < ghosts.Count; g++)
            {
                var (gx, gy) = CellPos(ghosts[g]);
                c.AddRect(gx + 1, gy + 1, s - 2, s - 3, Bot1, 0.1f + g * 0.05f);
            }

        // Robots.
        for (var b = 0; b < room.Bots.Length; b++) DrawBot(c, b, s);

        // Restart ring: fills as Green is held.
        for (var p = 1; p <= Players; p++)
        {
            var held = seats[p].GreenHeld;
            if (held < 4) continue;
            var (bx, by) = CellCentre(room.Bots[p - 1]);
            var frac = held / (float)RestartHold;
            var pts = 20;
            for (var i = 0; i < pts * frac; i++)
            {
                var a = -MathF.PI / 2 + i * MathF.Tau / pts;
                c.Set((int)MathF.Round(bx + MathF.Cos(a) * (s * 0.9f)), (int)MathF.Round(by + MathF.Sin(a) * (s * 0.9f)), C(60, 230, 90), 1);
            }
        }
    }

    private (int X, int Y) CrateAt(int[] path, int start, int s, ref int x0, ref int y0)
    {
        var t = step - start;
        var seq = path;
        // First cell over a walk's length, then each slide cell over SlideStepsPerCell.
        float pos = t < WalkSteps ? t / (float)WalkSteps : 1 + (t - WalkSteps) / (float)SlideStepsPerCell;
        pos = Math.Clamp(pos, 0, seq.Length - 1);
        var n = Math.Min(seq.Length - 2, (int)pos);
        var fr = pos - n;
        var (x1, y1) = CellPos(seq[n]);
        var (x2, y2) = CellPos(seq[n + 1]);
        var bumped = pos >= seq.Length - 1 && t - (WalkSteps + (seq.Length - 2) * SlideStepsPerCell) is >= 0 and < 3;
        var x = (int)MathF.Round(x1 + (x2 - x1) * fr);
        var y = (int)MathF.Round(y1 + (y2 - y1) * fr);
        if (bumped)
        {
            // A one-pixel jolt as it lands.
            x += Math.Sign(x2 - x1);
            y += Math.Sign(y2 - y1);
        }
        return (x, y);
    }

    private static void DrawCrate(Canvas c, int x, int y, int s, CrateKind kind, bool seated, float k, bool red)
    {
        Color body, edge, brace;
        if (red) (body, edge, brace) = (C(200, 40, 30), C(110, 20, 10), C(255, 90, 70));
        else if (kind == CrateKind.Orange)
            (body, edge, brace) = seated ? (C(255, 150, 40), C(255, 230, 180), C(255, 210, 140)) : (C(210, 90, 10), C(110, 40, 5), C(255, 140, 40));
        else if (kind == CrateKind.Blue)
            (body, edge, brace) = seated ? (C(70, 160, 255), C(200, 230, 255), C(150, 200, 255)) : (C(30, 80, 200), C(10, 30, 100), C(80, 140, 255));
        else (body, edge, brace) = seated ? (C(225, 180, 60), LampHot, C(255, 235, 150)) : (CrateBody, CrateEdge, CrateBrace);
        c.Fill(x, y, s, s, edge, k);
        c.Fill(x + 1, y + 1, s - 2, s - 2, body, k);
        for (var i = 1; i < s - 1; i++) c.Set(x + i, y + s - 1 - i, brace, k);
    }

    private void DrawBot(Canvas c, int b, int s)
    {
        var (fx, fy) = BotCellF(b);
        var (ox, oy, _) = Layout();
        var x = (int)MathF.Round(ox + fx * s);
        var y = (int)MathF.Round(oy + fy * s);
        var (bd, bs) = bumps[b];
        if (step - bs < 4)
        {
            x += Bits.Yard.Dx[bd];
            y += Bits.Yard.Dy[bd];
        }
        if (step - strains[b].Step < 10) x += step % 2 == 0 ? 1 : -1;
        var body = BotColor(b);
        var face = faces[b];
        c.Fill(x + 1, y + 1, s - 2, s - 3, body, 1);
        c.Fill(x + 1, y + s - 2, s - 2, 1, C(70, 70, 80), 1);
        c.Set(x, y + s - 2, C(90, 90, 100), 1);
        c.Set(x + s - 1, y + s - 2, C(90, 90, 100), 1);
        var blink = (step + b * 37) % 87 < 4;
        var eye = blink ? body : C(10, 20, 40);
        var ex = face == 1 ? s - 3 : face == 3 ? 1 : s / 2 - 1;
        var ey = face == 0 ? 1 : face == 2 ? 2 : 1;
        c.Set(x + ex, y + 1 + ey, eye, 1);
        if (face is 0 or 2) c.Set(x + ex + 1, y + 1 + ey, eye, 1);
        var on = step % 24 < 12;
        c.Set(x + s / 2, y, on ? C(255, 60, 40) : C(90, 20, 15), 1);
    }

    private void DrawCallouts()
    {
        foreach (var co in callouts)
        {
            var age = step - co.Start;
            var fade = age > co.Life - 8 ? (co.Life - age) / 8f : 1;
            if (co.Big)
            {
                // A banner across the middle, flashing in, like a pinball's display.
                var w = TinyFont.Width(co.Text) + 4;
                var x0 = 32 - w / 2;
                var y0 = (int)co.Y - 1;
                canvas.Dim(0.35f, x0, y0, w, 7);
                var col = age < 10 && age % 4 < 2 ? Color.White : co.Color;
                TinyFont.DrawCentered(new Tinted(canvas, fade), 32, (int)co.Y, col, co.Text);
            }
            else
            {
                var y = co.Y - age * 0.25f;
                var w = TinyFont.Width(co.Text);
                var x = Math.Clamp((int)co.X - w / 2, 0, 64 - w);
                TinyFont.Draw(new Tinted(canvas, fade * 0.35f, Color.Black), x + 1, (int)y + 1, Color.Black, co.Text);
                TinyFont.Draw(new Tinted(canvas, fade), x, (int)y, co.Color, co.Text);
            }
        }
    }

    // ---------- HUD ----------

    private void DrawHud()
    {
        canvas.Fill(0, 0, 64, 6, Color.Black);
        if (mode == ShuntMode.Duel)
        {
            DrawDuelHud();
            return;
        }
        TinyFont.Draw(canvas, 1, 0, Gold, shownScore.ToString());
        // Socket lamps: one per socket, lit as they fill. Pinball inserts.
        var sockets = yard.PlainSockets;
        var lit = Rules.SeatedCount(yard, room);
        var w = sockets * 3 - 1;
        var lx = 34 - w / 2;
        for (var i = 0; i < sockets; i++)
        {
            var on = i < lit;
            var flick = Phase == ShuntPhase.Clear && (step / 3 + i) % 2 == 0;
            canvas.Fill(lx + i * 3, 1, 2, 3, on ? (flick ? Color.White : Lamp) : C(60, 48, 20), 1);
        }
        string right;
        Color rc;
        if (mode == ShuntMode.Solo && run == ShuntRun.NightRun)
        {
            var secs = NightSecondsLeft;
            right = $"{secs / 60}:{secs % 60:00}";
            rc = secs <= 10 && step % 20 < 10 ? Warning : secs <= 30 ? C(255, 170, 40) : Color.White;
        }
        else
        {
            right = stats.Moves.ToString();
            var par = yard.Par;
            rc = mode == ShuntMode.Coop || par == 0 ? Color.White
                : stats.Moves <= par ? C(90, 230, 110) : stats.Moves * 2 <= par * 3 ? C(255, 200, 60) : C(255, 90, 60);
        }
        TinyFont.Draw(canvas, 64 - TinyFont.Width(right), 0, rc, right);
    }

    private void DrawDuelHud()
    {
        canvas.Fill(0, 58, 64, 6, Color.Black);
        var rotated = new RotatedDisplay(canvas);
        for (var p = 1; p <= 2; p++)
        {
            IDisplay d = p == 1 ? canvas : rotated;
            var kind = p == 1 ? CrateKind.Orange : CrateKind.Blue;
            var col = p == 1 ? OrangeLit : BlueLit;
            var n = Rules.DuelSockets(yard, kind);
            var lit = Rules.DuelSeated(yard, room, kind);
            for (var i = 0; i < n; i++)
            for (var j = 0; j < 3; j++)
            for (var q = 0; q < 2; q++)
                d.SetPixel(1 + i * 3 + q, 59 + j, i < lit ? col : Scale(col, 0.25f));
            for (var i = 0; i < wins[p]; i++) d.SetPixel(1 + n * 3 + 2 + i * 3, 61, Gold);
            var secs = DuelSecondsLeft;
            var text = $"{secs / 60}:{secs % 60:00}";
            TinyFont.Draw(d, 63 - TinyFont.Width(text), 59, secs <= 10 && step % 20 < 10 ? Warning : Color.White, text);
        }
    }

    // ---------- Cards ----------

    /// <summary>Lamps round the panel's edge chasing, like a pinball's marquee.</summary>
    private void Marquee(Color col, float k = 1, int speed = 1)
    {
        var n = 0;
        void Lamp(int x, int y)
        {
            var on = (n / 2 + step * speed / 2) % 4 == 0;
            canvas.Set(x, y, on ? col : Scale(col, 0.18f), k);
            n++;
        }
        for (var x = 0; x < 64; x += 2) Lamp(x, 0);
        for (var y = 2; y < 64; y += 2) Lamp(63, y);
        for (var x = 61; x >= 0; x -= 2) Lamp(x, 63);
        for (var y = 61; y > 0; y -= 2) Lamp(0, y);
    }

    private void DrawCard()
    {
        canvas.Dim(0.6f);
        Marquee(Gold);
        var since = PhaseSteps;
        var flash = since < 12 && since % 4 < 2;
        string top, big, sub;
        switch (mode)
        {
            case ShuntMode.Duel:
                (top, big, sub) = ($"ROUND {duelRound}", Rooms.Duel[roomIndex].Name, $"{wins[1]} - {wins[2]}");
                break;
            case ShuntMode.Coop:
                (top, big, sub) = ("CO-OP", $"ROOM {roomIndex + 1}", yard.Name);
                break;
            default:
                if (run == ShuntRun.NightRun) (top, big, sub) = ("NIGHT RUN", $"ROOM {nightCleared + 1}", $"{NightSecondsLeft / 60}:{NightSecondsLeft % 60:00}");
                else (top, big, sub) = ($"YARD {roomIndex / Rooms.RoomsPerYard + 1}", Rooms.YardNames[roomIndex / Rooms.RoomsPerYard], $"ROOM {roomIndex + 1}");
                break;
        }
        canvas.Dim(0.4f, 4, 18, 56, 28);
        TinyFont.DrawCentered(canvas, 32, 20, Dull, top);
        TinyFont.DrawCentered(canvas, 32, 28, flash ? Color.White : Gold, big);
        TinyFont.DrawCentered(canvas, 32, 37, Color.White, sub);
        if (mode == ShuntMode.Duel)
        {
            var rotated = new RotatedDisplay(canvas);
            TinyFont.DrawCentered(rotated, 32, 52, BlueLit, "BLUE");
            TinyFont.DrawCentered(canvas, 32, 52, OrangeLit, "ORANGE");
        }
    }

    private void DrawCountdown()
    {
        var left = 3 - PhaseSteps / StepsPerSecond;
        if (left <= 0) return;
        var text = left.ToString();
        canvas.Dim(0.5f, 24, 22, 16, 18);
        TinyFont.DrawCentered(canvas, 32, 24, Gold, text, 3);
        TinyFont.DrawCentered(new RotatedDisplay(canvas), 32, 24, Gold, text, 3);
    }

    private void DrawBonus()
    {
        var since = PhaseSteps;
        canvas.Dim(0.25f, 0, 6, 64, 58);
        Marquee(Lamp, 0.8f);
        canvas.Fill(4, 8, 56, 50, CardBack);
        canvas.Frame(4, 8, 56, 50, C(120, 90, 30));
        TinyFont.DrawCentered(canvas, 32, 10, Gold, mode == ShuntMode.Coop ? "TEAM BONUS" : "BONUS");
        var lines = Math.Min(tally.Count, 6);
        for (var i = 0; i < lines; i++)
        {
            var shownAt = i * BonusLineSteps;
            if (since < shownAt) break;
            var (label, value) = tally[i];
            var f = Math.Clamp((since - shownAt) / (float)(BonusLineSteps - 4), 0, 1);
            var y = 17 + i * 6;
            TinyFont.Draw(canvas, 7, y, Color.White, label.Length > 9 ? label[..9] : label);
            var v = ((int)(value * f)).ToString();
            TinyFont.Draw(canvas, 57 - TinyFont.Width(v), y, f < 1 ? Gold : C(255, 230, 150), v);
        }
        if (since >= tally.Count * BonusLineSteps)
        {
            var y = 17 + lines * 6 + 1;
            canvas.Fill(7, y - 2, 50, 1, C(90, 70, 25));
            var flash = since < tally.Count * BonusLineSteps + 12 && since % 4 < 2;
            TinyFont.Draw(canvas, 7, y, flash ? Color.White : Gold, "TOTAL");
            var tv = tallyTotal.ToString();
            TinyFont.Draw(canvas, 57 - TinyFont.Width(tv), y, flash ? Color.White : Gold, tv);
            var starStep = tally.Count * BonusLineSteps + 6;
            if (lastStars > 0)
                for (var i = 0; i < 3; i++)
                    DrawStar(canvas, 21 + i * 8, 51, i < lastStars && since >= starStep + i * 5 ? Gold : C(50, 40, 20));
            else if (lastBonusSeconds > 0)
                TinyFont.DrawCentered(canvas, 32, 51, C(120, 230, 140), $"+{lastBonusSeconds}S");
        }
    }

    private static void DrawStar(Canvas c, int x, int y, Color col)
    {
        for (var j = 0; j < 5; j++)
        for (var i = 0; i < 5; i++)
            if (StarGlyph[j][i] == '1') c.Set(x + i, y + j, col, 1);
    }

    private void DrawJackpot()
    {
        var since = PhaseSteps;
        canvas.Dim(0.45f, 0, 6, 64, 58);
        Marquee(Rainbow[since / 6 % Rainbow.Length], 1, 2);
        var col = Rainbow[since / 3 % Rainbow.Length];
        canvas.Dim(0.3f, 4, 18, 56, 30);
        TinyFont.DrawCentered(canvas, 32, 20, col, "JACKPOT", 1);
        var what = mode == ShuntMode.Coop ? "ALL CLEAR" : $"{Rooms.YardNames[roomIndex / Rooms.RoomsPerYard]} LIT";
        TinyFont.DrawCentered(canvas, 32, 29, Color.White, what);
        if (mode == ShuntMode.Solo)
        {
            var yardNo = roomIndex / Rooms.RoomsPerYard;
            var got = Enumerable.Range(yardNo * Rooms.RoomsPerYard, Rooms.RoomsPerYard).Sum(i => stars[i]);
            DrawStar(canvas, 20, 38, Gold);
            TinyFont.Draw(canvas, 27, 38, Gold, $"{got}/30");
        }
        else TinyFont.DrawCentered(canvas, 32, 38, Gold, "+5000");
    }

    private void DrawRoundOver()
    {
        canvas.Dim(0.4f, 0, 6, 64, 52);
        var rotated = new RotatedDisplay(canvas);
        for (var p = 1; p <= 2; p++)
        {
            IDisplay d = p == 1 ? canvas : rotated;
            var text = roundWinner == 0 ? "DRAW" : roundWinner == p ? "ROUND WON" : "ROUND LOST";
            var col = roundWinner == 0 ? Color.White : roundWinner == p ? Gold : Warning;
            TinyFont.DrawCentered(d, 32, 40, col, text);
            TinyFont.DrawCentered(d, 32, 47, Color.White, $"{wins[p]} - {wins[3 - p]}");
        }
    }

    private void DrawOver()
    {
        if (PhaseSteps < 10) return;
        canvas.Dim(0.3f, 0, 6, 64, 58);
        if (mode == ShuntMode.Duel)
        {
            var rotated = new RotatedDisplay(canvas);
            for (var p = 1; p <= 2; p++)
            {
                IDisplay d = p == 1 ? canvas : rotated;
                var won = wins[p] > wins[3 - p];
                TinyFont.DrawCentered(d, 32, 40, won ? Gold : Warning, won ? "YOU WIN" : "YOU LOSE");
                TinyFont.DrawCentered(d, 32, 47, Color.White, $"{wins[p]} - {wins[3 - p]}");
            }
            return;
        }
        canvas.Fill(6, 18, 52, 28, CardBack);
        canvas.Frame(6, 18, 52, 28, Gold);
        var title = mode == ShuntMode.Coop ? "SHIFT ENDS" : run == ShuntRun.NightRun ? "TIME UP" : "SHIFT ENDS";
        TinyFont.DrawCentered(canvas, 32, 21, run == ShuntRun.NightRun && mode == ShuntMode.Solo ? Warning : Gold, title);
        var sub = run == ShuntRun.NightRun && mode == ShuntMode.Solo ? $"{nightCleared} ROOMS" : "WELL DONE";
        TinyFont.DrawCentered(canvas, 32, 29, Color.White, sub);
        TinyFont.DrawCentered(canvas, 32, 37, Gold, score.ToString());
    }

    // ---------- The picker ----------

    private void DrawPick()
    {
        DrawScene(canvas, theme, power);
        canvas.Dim(0.7f);
        Marquee(Gold);
        TinyFont.DrawCentered(canvas, 32, 2, step % 90 < 6 ? Color.White : Gold, "SHUNT", 2);
        var shift = mode == ShuntMode.Coop || pickRow == 0;
        var label = mode == ShuntMode.Coop ? "CO-OP" : pickRow == 0 ? Rooms.YardNames[pickRoom / Rooms.RoomsPerYard] : "NIGHT RUN";
        TinyFont.DrawCentered(canvas, 32, 14, Color.White, label);
        if (shift) DrawPreview();
        else
        {
            var best = Core.Scores.HighScoreTable.Load("shunt-night").Entries.Select(e => e.Score).DefaultIfEmpty(0).Max();
            TinyFont.DrawCentered(canvas, 32, 28, Gold, "3:00");
            TinyFont.DrawCentered(canvas, 32, 36, Dull, best > 0 ? $"BEST {best}" : "BEAT THE");
            if (best == 0) TinyFont.DrawCentered(canvas, 32, 42, Dull, "CLOCK");
        }

        // The room row.
        var roomOn = mode == ShuntMode.Coop || pickRow == 0;
        var text = $"ROOM {pickRoom + 1}";
        var tw = TinyFont.Width(text);
        var hasStars = mode == ShuntMode.Solo && stars[pickRoom] > 0;
        var total = tw + (hasStars ? 1 + stars[pickRoom] * 6 : 0);
        var x0 = 32 - total / 2;
        TinyFont.Draw(canvas, x0, 50, roomOn ? Gold : Dull, text);
        if (hasStars)
            for (var i = 0; i < stars[pickRoom]; i++) DrawStar(canvas, x0 + tw + 2 + i * 6, 50, roomOn ? Gold : Dull);
        if (roomOn)
        {
            TinyFont.Draw(canvas, 3, 50, step % 20 < 10 ? Gold : Dull, "<");
            TinyFont.Draw(canvas, 58, 50, step % 20 < 10 ? Gold : Dull, ">");
        }
        if (mode == ShuntMode.Solo) TinyFont.DrawCentered(canvas, 32, 57, pickRow == 1 ? Gold : Dull, "NIGHT RUN");
    }

    /// <summary>The picked room in miniature: 3 pixels a cell (2 if it's big).</summary>
    private void DrawPreview()
    {
        var y = yard;
        var s = y.Width > 10 || y.Height > 9 ? 2 : 3;
        int ox = 32 - y.Width * s / 2, oy = 34 - y.Height * s / 2;
        canvas.Fill(ox - 1, oy - 1, y.Width * s + 2, y.Height * s + 2, Color.Black, 1);
        for (var i = 0; i < y.Cells; i++)
        {
            var t = y.Tiles[i];
            if (t == Tile.Out) continue;
            int x0 = ox + y.X(i) * s, y0 = oy + y.Y(i) * s;
            var col = t switch
            {
                Tile.Wall => Wall,
                Tile.Ice => Ice,
                Tile.Pit => PitRim,
                _ => Floor,
            };
            if (y.Sockets[i] != Bits.Socket.None) col = Socket;
            var ci = room.CrateAt(i);
            if (ci >= 0) col = Rules.Seated(y, room.Crates[ci]) ? Lamp : CrateBody;
            if (room.PalletAt(i) >= 0) col = PalletWood;
            if (room.BotAt(i) >= 0) col = BotColor(room.BotAt(i));
            canvas.Fill(x0, y0, s, s, col, 1);
        }
    }

    /// <summary>Draws through to the canvas, scaled (for fading text).</summary>
    private sealed class Tinted : IDisplay
    {
        private readonly Canvas inner;
        private readonly float k;
        private readonly Color? force;

        public Tinted(Canvas inner, float k, Color? force = null)
        {
            this.inner = inner;
            this.k = k;
            this.force = force;
        }

        public int Width => 64;
        public int Height => 64;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color)
        {
            if (force != null) inner.Set(x, y, force.Value, 1);
            else inner.Set(x, y, color, Math.Clamp(k, 0, 1));
        }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    }
}
