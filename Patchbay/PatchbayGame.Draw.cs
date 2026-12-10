using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Patchbay;

public sealed partial class PatchbayGame
{
    internal static readonly Color[] WireColors =
    {
        Color.FromArgb(255, 40, 40),    // red
        Color.FromArgb(40, 100, 255),   // blue
        Color.FromArgb(30, 210, 70),    // green
        Color.FromArgb(255, 210, 0),    // yellow
        Color.FromArgb(255, 120, 0),    // orange
        Color.FromArgb(0, 220, 255),    // cyan
        Color.FromArgb(255, 50, 230),   // magenta
        Color.FromArgb(170, 90, 40),    // brown
        Color.FromArgb(170, 170, 255),  // lavender
        Color.FromArgb(0, 150, 110),    // teal
        Color.FromArgb(235, 235, 235),  // white
        Color.FromArgb(140, 40, 230),   // purple
    };

    // Claim keeps the players' own colours (cyan and orange) off the wires.
    private static readonly int[] ClaimPalette = { 0, 2, 3, 6, 7, 9, 10, 11 };

    public static readonly Color P1Color = Color.FromArgb(0, 190, 255);
    public static readonly Color P2Color = Color.FromArgb(255, 130, 0);
    private static readonly Color Copper = Color.FromArgb(217, 154, 78);
    private static readonly Color Gold = Color.FromArgb(255, 200, 60);
    private static readonly Color GridDot = Color.FromArgb(34, 34, 42);
    private static readonly Color Dull = Color.FromArgb(90, 90, 104);
    private static readonly Color DeadMark = Color.FromArgb(70, 22, 22);
    private static readonly Color Plate = Color.FromArgb(92, 92, 110);
    private static readonly Color Deck = Color.FromArgb(28, 28, 38);
    private static readonly Color CardBack = Color.FromArgb(8, 8, 12);
    private static readonly Color Warning = Color.FromArgb(255, 60, 40);

    private static readonly string[] StarGlyph = { "00100", "01110", "11111", "01110", "01010" };

    private readonly Canvas canvas = new();
    private readonly Particles[] particles = { null!, new(gravity: 0.05f, maxParticles: 300), new(gravity: 0.05f, maxParticles: 300) };
    private readonly List<Ring>[] rings = { null!, new(), new() };
    private readonly ScreenFlash flash = new();

    private static Color Scale(Color c, float f) =>
        Color.FromArgb(Math.Clamp((int)(c.R * f), 0, 255), Math.Clamp((int)(c.G * f), 0, 255), Math.Clamp((int)(c.B * f), 0, 255));

    private static Color Mix(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Color PlayerColor(int player) => player == 2 ? P2Color : P1Color;

    private Color WireColor(int wire) => mode == PatchbayMode.Claim ? WireColors[ClaimPalette[wire % ClaimPalette.Length]] : WireColors[wire % WireColors.Length];

    // ---------- Layout ----------

    /// <summary>Where a table's board sits, in its view's coordinates: left, top and cell size.</summary>
    private (int Ox, int Oy, int S) Layout(int table)
    {
        if (mode == PatchbayMode.Race) return (2, 33, 6);
        if (mode == PatchbayMode.Claim) return (4, 4, 7);
        var n = work[1]!.Board.Size;
        var hud = HudRows(n);
        var s = Math.Min(11, (Canvas.Size - hud) / n);
        return ((Canvas.Size - s * n) / 2, hud + (Canvas.Size - hud - s * n) / 2, s);
    }

    private static int HudRows(int size) => size >= 9 ? 3 : 7;

    private (float X, float Y) Centre(int table, int cell)
    {
        var (ox, oy, s) = Layout(table);
        var b = work[table]!.Board;
        return (ox + b.X(cell) * s + (s - 1) / 2f, oy + b.Y(cell) * s + (s - 1) / 2f);
    }

    // ---------- Effects ----------

    private void UpdateEffects()
    {
        flash.Update();
        for (var v = 1; v <= 2; v++)
        {
            particles[v].Update();
            foreach (var r in rings[v]) r.Update();
            rings[v].RemoveAll(r => !r.Active);
        }
    }

    private void ClearEffects(int table)
    {
        if (table is < 1 or > 2) return;
        particles[table].Clear();
        rings[table].Clear();
    }

    private void AddRing(int table, float x, float y, Color color, float max = 9)
    {
        rings[table].Add(new Ring(x, y, 0.9f, max) { Color = color, AltColor = Scale(color, 0.4f) });
    }

    private void PickedEffect(int p, int wire, int cell)
    {
        var t = Table(p);
        var (x, y) = Centre(t, cell);
        AddRing(t, x, y, Scale(WireColor(wire), 0.8f), 4);
    }

    private void ClosedEffect(int p, int wire, int cell)
    {
        var t = Table(p);
        var (x, y) = Centre(t, cell);
        var c = mode == PatchbayMode.Claim ? PlayerColor(p) : WireColor(wire);
        AddRing(t, x, y, c, 10);
        particles[t].Burst(x - 2, y - 2, 4, 4, c, 10);
        var start = work[t]!.Path(wire)[0];
        var (sx, sy) = Centre(t, start);
        AddRing(t, sx, sy, c, 6);
    }

    private void CutEffect(int p, int cut, int cell)
    {
        var t = Table(p);
        var (x, y) = Centre(t, cell);
        var c = WireColor(cut);
        for (var i = 0; i < 8; i++)
        {
            var a = i * MathF.Tau / 8;
            particles[t].Add(x, y, MathF.Cos(a) * 0.9f, MathF.Sin(a) * 0.9f - 0.3f, i % 2 == 0 ? c : Color.White, 12);
        }
    }

    private void PulledEffect(int p, int wire)
    {
        var t = Table(p);
        var w = work[t]!;
        var b = w.Board.Wires[wire];
        foreach (var jack in new[] { b.A, b.B })
        {
            var (x, y) = Centre(t, jack);
            particles[t].Burst(x - 1, y - 1, 2, 2, Scale(WireColor(wire), 0.7f), 4);
        }
    }

    private void HintEffect(int wire)
    {
        var w = work[1]!;
        foreach (var cell in w.Board.Wires[wire].Route)
        {
            var (x, y) = Centre(1, cell);
            particles[1].Add(x, y, 0, -0.3f, Color.White, 10);
        }
        flash.Start(2, Color.FromArgb(18, 18, 26));
    }

    private void FizzleEffect(int wire)
    {
        var b = work[1]!.Board.Wires[wire];
        foreach (var jack in new[] { b.A, b.B })
        {
            var (x, y) = Centre(1, jack);
            particles[1].Burst(x - 2, y - 2, 4, 4, Dull, 8);
        }
    }

    private void SolvedEffect(int p)
    {
        flash.Start(3, Color.FromArgb(22, 16, 6));
    }

    private void SolvedSparkle(int since)
    {
        if (since > 36 || since % 5 != 0) return;
        var t = mode == PatchbayMode.Race ? roundWinner : 1;
        var (ox, oy, s) = Layout(t);
        var n = work[t]!.Board.Size;
        var x = ox + random.Next(s * n);
        var y = oy + random.Next(s * n);
        var c = WireColor(random.Next(work[t]!.Board.Wires.Count));
        for (var i = 0; i < 12; i++)
        {
            var a = i * MathF.Tau / 12;
            particles[t].Add(x, y, MathF.Cos(a) * 1.1f, MathF.Sin(a) * 1.1f - 0.4f, i % 3 == 0 ? Color.White : c, 18);
        }
    }

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        canvas.Clear();
        flash.Draw(canvas);
        switch (mode)
        {
            case PatchbayMode.Solo:
                DrawSolo();
                break;
            case PatchbayMode.Race:
                DrawRace();
                break;
            case PatchbayMode.Claim:
                DrawClaim();
                break;
        }
        canvas.Blit(display);
    }

    private void DrawSolo()
    {
        if (Phase == PatchbayPhase.Pick)
        {
            DrawPick(canvas);
            return;
        }
        var w = work[1]!;
        DrawHud(canvas, w);
        DrawBoard(canvas, 1, Phase == PatchbayPhase.Solved ? step - phaseAt : -1);
        if (Phase == PatchbayPhase.Play) DrawCursor(canvas, 1, 1, Color.White);
        foreach (var r in rings[1]) r.Draw(canvas);
        particles[1].Draw(canvas);

        if (Phase == PatchbayPhase.Solved && step - phaseAt >= 22) DrawSolvedCard(canvas);
        if (Phase == PatchbayPhase.Over && step - phaseAt >= 8)
        {
            canvas.Dim(0.3f);
            Panel(canvas, 6, 18, 52, 28, Copper);
            if (run == PatchbayRun.Ladder)
            {
                TinyFont.DrawCentered(canvas, 32, 21, Gold, "LADDER");
                TinyFont.DrawCentered(canvas, 32, 28, Color.White, ladderDone ? "COMPLETE" : "OVER");
            }
            else
            {
                TinyFont.DrawCentered(canvas, 32, 21, Warning, "TIME UP");
                TinyFont.DrawCentered(canvas, 32, 28, Color.White, boardsSolved == 1 ? "1 BOARD" : $"{boardsSolved} BOARDS");
            }
            TinyFont.DrawCentered(canvas, 32, 36, Gold, score.ToString());
        }
    }

    private void DrawHud(IDisplay d, Patchwork w)
    {
        var n = w.Board.Size;
        if (run == PatchbayRun.Surge)
        {
            var left = SurgeSecondsLeft;
            var low = left <= 10 && Phase == PatchbayPhase.Play;
            var col = low ? (step / 8 % 2 == 0 ? Warning : Scale(Warning, 0.5f)) : Copper;
            TinyFont.Draw(d, 1, 1, col, $"{left / 60}:{left % 60:00}");
            var sc = score.ToString();
            TinyFont.Draw(d, Canvas.Size - 1 - TinyFont.Width(sc), 1, Color.White, sc);
            return;
        }
        if (HudRows(n) == 7)
        {
            TinyFont.Draw(d, 1, 1, Copper, $"{n}X{n}");
            for (var i = 0; i < BoardsPerRung; i++)
            {
                var c = i < boardInRung ? Gold : i == boardInRung ? (step / 10 % 2 == 0 ? Color.White : Dull) : Color.FromArgb(40, 40, 50);
                d.DrawRectangle(24 + i * 5, 2, 3, 3, c, c);
            }
            var sc = score.ToString();
            TinyFont.Draw(d, Canvas.Size - 1 - TinyFont.Width(sc), 1, Color.White, sc);
            return;
        }
        // Big boards get a slim strip: how full the board is, and where you are in the rung.
        var fill = (int)Math.Round(46.0 * w.Filled / w.Board.LiveCells);
        d.DrawRectangle(1, 0, 46, 2, Color.FromArgb(24, 24, 30), Color.FromArgb(24, 24, 30));
        if (fill > 0) d.DrawRectangle(1, 0, fill, 2, Scale(Copper, 0.8f), Scale(Copper, 0.8f));
        for (var i = 0; i < BoardsPerRung; i++)
        {
            var c = i < boardInRung ? Gold : i == boardInRung ? (step / 10 % 2 == 0 ? Color.White : Dull) : Color.FromArgb(40, 40, 50);
            d.DrawRectangle(52 + i * 4, 0, 3, 2, c, c);
        }
    }

    private void DrawSolvedCard(IDisplay d)
    {
        Panel(d, 8, 20, 48, 24, Copper);
        TinyFont.DrawCentered(d, 32, 22, Gold, "POWERED");
        if (run == PatchbayRun.Ladder)
        {
            for (var i = 0; i < 3; i++) DrawStar(d, 21 + i * 8, 29, i < lastStars ? Gold : Color.FromArgb(50, 44, 30));
        }
        else
        {
            TinyFont.DrawCentered(d, 32, 30, Color.FromArgb(120, 230, 140), $"+{lastBonusSeconds}S");
        }
        TinyFont.DrawCentered(d, 32, 37, Color.White, $"+{lastPoints}");
    }

    private static void DrawStar(IDisplay d, int x, int y, Color c)
    {
        for (var j = 0; j < 5; j++)
        for (var i = 0; i < 5; i++)
            if (StarGlyph[j][i] == '1') d.SetPixel(x + i, y + j, c);
    }

    private static void Panel(IDisplay d, int x, int y, int w, int h, Color border) => d.DrawRectangle(x, y, w, h, border, CardBack);

    private void DrawPick(IDisplay d)
    {
        TinyFont.DrawCentered(d, 32, 2, Copper, "PATCHBAY");
        // A trace under the title with current running along it.
        for (var x = 6; x <= 57; x++) d.SetPixel(x, 9, Scale(Copper, 0.35f));
        var spark = 6 + step % 70;
        for (var k = 0; k < 4; k++)
            if (spark - k is >= 6 and <= 57) d.SetPixel(spark - k, 9, Scale(Color.White, 1f - k * 0.22f));
        d.DrawRectangle(3, 8, 3, 3, WireColors[0], WireColors[0]);
        d.DrawRectangle(58, 8, 3, 3, WireColors[0], WireColors[0]);

        var ladderOn = pickRow == 0;
        Panel(d, 4, 15, 56, 21, ladderOn ? Copper : Color.FromArgb(40, 40, 48));
        TinyFont.DrawCentered(d, 32, 18, ladderOn ? Color.White : Dull, "LADDER");
        var size = FirstSize + pickRung;
        var label = $"{size}X{size}";
        TinyFont.DrawCentered(d, 32, 26, ladderOn ? Gold : Dull, label);
        if (ladderOn && step / 8 % 2 == 0)
        {
            var half = TinyFont.Width(label) / 2;
            if (pickRung > 0) TinyFont.Draw(d, 32 - half - 7, 26, Gold, "<");
            if (pickRung < unlocked) TinyFont.Draw(d, 32 + half + 4, 26, Gold, ">");
        }
        if (bestLadder > 0) TinyFont.DrawCentered(d, 32, 31, Scale(Dull, 0.8f), bestLadder.ToString());

        var surgeOn = pickRow == 1;
        Panel(d, 4, 39, 56, 21, surgeOn ? Copper : Color.FromArgb(40, 40, 48));
        TinyFont.DrawCentered(d, 32, 42, surgeOn ? Color.White : Dull, "SURGE");
        TinyFont.DrawCentered(d, 32, 50, surgeOn ? Gold : Dull, bestSurge > 0 ? $"BEST {bestSurge}" : "2:00");
    }

    private void DrawRace()
    {
        var rotated = new RotatedDisplay(canvas);
        for (var p = 1; p <= 2; p++)
        {
            IDisplay half = p == 1 ? canvas : rotated;
            for (var x = 0; x < Canvas.Size; x++) half.SetPixel(x, 32, Color.FromArgb(20, 20, 28));
            var hidden = Phase == PatchbayPhase.Intro;
            var wave = Phase == PatchbayPhase.Solved && roundWinner == p ? step - phaseAt : -1;
            if (hidden) DrawGridOnly(half, p);
            else DrawBoard(half, p, wave, dim: Phase == PatchbayPhase.Solved && roundWinner != p);
            if (Phase == PatchbayPhase.Play) DrawCursor(half, p, p, Color.White);
            foreach (var r in rings[p]) r.Draw(half);
            particles[p].Draw(half);

            if (hidden)
            {
                var left = 3 - (step - phaseAt) * 3 / CountdownSteps;
                TinyFont.DrawCentered(half, 17, 41, Color.White, Math.Max(1, left).ToString(), 3);
            }

            // Points: yours, then your rival's.
            TinyFont.Draw(half, 37, 34, PlayerColor(p), "YOU");
            Pips(half, 37, 40, wins[p], PlayerColor(p));
            TinyFont.Draw(half, 37, 46, Dull, p == 1 ? "P2" : "P1");
            Pips(half, 37, 52, wins[3 - p], Scale(PlayerColor(3 - p), 0.7f));
            string status;
            Color sc;
            if (Phase == PatchbayPhase.Solved)
            {
                (status, sc) = roundWinner == p ? ("POINT", Gold) : ("MISS", Warning);
                if (step / 6 % 2 == 1) sc = Scale(sc, 0.5f);
            }
            else if (Phase == PatchbayPhase.Intro) (status, sc) = ($"RND {round}", Dull);
            else
            {
                var w = work[p]!;
                (status, sc) = ($"{w.Filled * 100 / w.Board.LiveCells}%", Copper);
            }
            TinyFont.Draw(half, 37, 58, sc, status);
        }

        if (Phase != PatchbayPhase.Over) return;
        canvas.Dim(0.35f);
        for (var p = 1; p <= 2; p++)
        {
            IDisplay half = p == 1 ? canvas : rotated;
            var won = wins[p] > wins[3 - p];
            Panel(half, 6, 40, 52, 16, PlayerColor(p));
            TinyFont.DrawCentered(half, 32, 42, won ? Gold : Warning, won ? "YOU WIN" : "YOU LOSE");
            TinyFont.DrawCentered(half, 32, 49, Color.White, $"{wins[p]} - {wins[3 - p]}");
        }
    }

    private static void Pips(IDisplay d, int x, int y, int count, Color on)
    {
        for (var i = 0; i < RaceTarget; i++)
        {
            var c = i < count ? on : Color.FromArgb(34, 34, 42);
            d.DrawRectangle(x + i * 5, y, 4, 3, c, c);
        }
    }

    private void DrawClaim()
    {
        var w = work[1]!;
        var over = Phase == PatchbayPhase.Over;
        DrawBoard(canvas, 1, over ? step - phaseAt : -1);
        if (Phase == PatchbayPhase.Play)
        {
            DrawCursor(canvas, 1, 2, P2Color);
            DrawCursor(canvas, 1, 1, P1Color);
        }
        foreach (var r in rings[1]) r.Draw(canvas);
        particles[1].Draw(canvas);

        // Each player's strip, nearest them: their cells from the left, the rival's from the right.
        var rotated = new RotatedDisplay(canvas);
        var live = w.Board.LiveCells;
        for (var p = 1; p <= 2; p++)
        {
            IDisplay half = p == 1 ? canvas : rotated;
            var mine = w.Claimed(p) * 60 / live;
            var theirs = w.Claimed(3 - p) * 60 / live;
            for (var y = 61; y <= 62; y++)
            {
                for (var x = 0; x < mine; x++) half.SetPixel(2 + x, y, Scale(PlayerColor(p), 0.8f));
                for (var x = 0; x < theirs; x++) half.SetPixel(61 - x, y, Scale(PlayerColor(3 - p), 0.5f));
            }
            half.SetPixel(31, 63, Dull);
            half.SetPixel(32, 63, Dull);
        }

        if (over && step - phaseAt >= 30)
        {
            canvas.Dim(0.35f);
            for (var p = 1; p <= 2; p++)
            {
                IDisplay half = p == 1 ? canvas : rotated;
                int a = w.Claimed(p), b = w.Claimed(3 - p);
                var (text, c) = a > b ? ("YOU WIN", Gold) : a < b ? ("YOU LOSE", Warning) : ("DRAW", Color.White);
                Panel(half, 6, 40, 52, 16, PlayerColor(p));
                TinyFont.DrawCentered(half, 32, 42, c, text);
                TinyFont.DrawCentered(half, 32, 49, Color.White, $"{a} - {b}");
            }
        }
    }

    private void DrawGridOnly(IDisplay d, int table)
    {
        var (ox, oy, s) = Layout(table);
        var n = work[table]!.Board.Size;
        for (var y = 0; y <= n; y++)
        for (var x = 0; x <= n; x++)
            d.SetPixel(ox + x * s - (x == n ? 1 : 0), oy + y * s - (y == n ? 1 : 0), GridDot);
    }

    /// <param name="wave">Steps since the board was solved, for the power-up wave; -1 when it isn't.</param>
    private void DrawBoard(IDisplay d, int table, int wave, bool dim = false)
    {
        var w = work[table]!;
        var b = w.Board;
        var (ox, oy, s) = Layout(table);
        var n = b.Size;
        var lw = s >= 9 ? 3 : s >= 6 ? 2 : 1;
        var inset = (s - lw) / 2;
        var f = dim ? 0.35f : 1f;
        var claim = mode == PatchbayMode.Claim;

        DrawGridOnly(d, table);

        // Dead cells: a dim cross.
        for (var c = 0; c < b.Cells; c++)
        {
            if (!b.Dead[c]) continue;
            int x0 = ox + b.X(c) * s, y0 = oy + b.Y(c) * s;
            for (var i = 1; i < s - 1; i++)
            {
                d.SetPixel(x0 + i, y0 + i, DeadMark);
                d.SetPixel(x0 + s - 1 - i, y0 + i, DeadMark);
            }
        }

        // Bridges: a plate under the crossing, its corners brighter while a way across is unused.
        var fillHint = Phase == PatchbayPhase.Play && w.AllClosed && !w.Solved;
        for (var c = 0; c < b.Cells; c++)
        {
            if (!b.Bridge[c]) continue;
            int x0 = ox + b.X(c) * s, y0 = oy + b.Y(c) * s;
            var (ac, ud) = w.Crossing(c);
            var open = fillHint && (ac < 0 || ud < 0) && step / 8 % 2 == 0;
            d.DrawRectangle(x0, y0, s + 1, s + 1, Scale(Plate, f), Scale(Deck, f));
            var corner = open ? Color.FromArgb(190, 190, 205) : Scale(Plate, 1.3f * f);
            d.SetPixel(x0, y0, corner); d.SetPixel(x0 + s, y0, corner);
            d.SetPixel(x0, y0 + s, corner); d.SetPixel(x0 + s, y0 + s, corner);
        }

        // Wires and their glow.
        for (var wire = 0; wire < b.Wires.Count; wire++)
        {
            var path = w.Path(wire);
            if (path.Count == 0) continue;
            var closed = w.Closed(wire);
            var owner = w.Owner(wire);
            var col = claim && owner > 0 ? PlayerColor(owner) : WireColor(wire);
            for (var j = 0; j < path.Count; j++)
            {
                var cell = path[j];
                int x0 = ox + b.X(cell) * s, y0 = oy + b.Y(cell) * s;
                var lit = wave >= 0 && Math.Min(j, path.Count - 1 - j) * 2 <= wave;
                if (closed && !b.Bridge[cell])
                {
                    var tint = lit ? 0.15f : claim && owner > 0 ? 0.13f : 0.07f;
                    d.DrawRectangle(x0 + 1, y0 + 1, s - 1, s - 1, Scale(col, tint * f), Scale(col, tint * f));
                }
                if (j > 0)
                {
                    var prev = path[j - 1];
                    int px = ox + b.X(prev) * s, py = oy + b.Y(prev) * s;
                    int ax = Math.Min(x0, px) + inset, ay = Math.Min(y0, py) + inset;
                    int ww = Math.Abs(x0 - px) + lw, hh = Math.Abs(y0 - py) + lw;
                    var wc = Scale(col, (lit ? 0.9f : closed ? 0.72f : 0.5f) * f);
                    d.DrawRectangle(ax, ay, ww, hh, wc, wc);
                }
            }

            // Current running along a closed wire.
            var at = closedAt[table].Length > wire ? closedAt[table][wire] : -1;
            if (closed && wave < 0 && at >= 0 && !dim)
            {
                var pos = (step - at) / 2 % (path.Count + 10);
                if (pos < path.Count)
                {
                    var cell = path[pos];
                    int x0 = ox + b.X(cell) * s + inset, y0 = oy + b.Y(cell) * s + inset;
                    var sc = Mix(col, Color.White, 0.7f);
                    d.DrawRectangle(x0, y0, lw, lw, sc, sc);
                }
            }
        }

        // The up-and-down wire passes over the one going across, with a dark edge either side.
        for (var c = 0; c < b.Cells; c++)
        {
            if (!b.Bridge[c]) continue;
            var ud = w.Crossing(c).UpDown;
            if (ud < 0) continue;
            int x0 = ox + b.X(c) * s, y0 = oy + b.Y(c) * s;
            var owner = w.Owner(ud);
            var col = claim && owner > 0 ? PlayerColor(owner) : WireColor(ud);
            var path = w.Path(ud);
            var j = path.ToList().IndexOf(c);
            var lit = wave >= 0 && Math.Min(j, path.Count - 1 - j) * 2 <= wave;
            var wc = Scale(col, (lit ? 0.9f : w.Closed(ud) ? 0.72f : 0.5f) * f);
            var top = j > 0 && b.Y(path[j - 1]) < b.Y(c) || j + 1 < path.Count && b.Y(path[j + 1]) < b.Y(c) ? 0 : inset;
            var bottom = j > 0 && b.Y(path[j - 1]) > b.Y(c) || j + 1 < path.Count && b.Y(path[j + 1]) > b.Y(c) ? s : inset + lw;
            for (var y = y0 + top; y < y0 + bottom; y++)
            {
                if (inset > 0) d.SetPixel(x0 + inset - 1, y, Color.Black);
                d.SetPixel(x0 + inset + lw, y, Color.Black);
                for (var x = 0; x < lw; x++) d.SetPixel(x0 + inset + x, y, wc);
            }
        }

        // Jacks, popping in one wire at a time while the board appears.
        var shown = Phase == PatchbayPhase.Intro ? (step - phaseAt) / 2 + 1 : b.Wires.Count;
        var r = s >= 8 ? 2 : 1;
        for (var wire = 0; wire < Math.Min(shown, b.Wires.Count); wire++)
        {
            var col = Scale(WireColor(wire), (wave >= 0 ? 1f : 0.9f) * f);
            foreach (var jack in new[] { b.Wires[wire].A, b.Wires[wire].B })
            {
                int x0 = ox + b.X(jack) * s, y0 = oy + b.Y(jack) * s;
                int lo = r, hi = s - 1 - r;
                if (s <= 5) (lo, hi) = (1, s - 2);
                for (var j = lo; j <= hi; j++)
                for (var i = lo; i <= hi; i++)
                {
                    var corner = (i == lo || i == hi) && (j == lo || j == hi) && hi - lo >= 3;
                    if (!corner) d.SetPixel(x0 + i, y0 + j, col);
                }
                // Claim: a closed wire's jacks wear the owner's colour at their centre.
                var owner = w.Owner(wire);
                if (claim && owner > 0)
                {
                    var c0 = (s - 1) / 2;
                    d.SetPixel(x0 + c0, y0 + c0, PlayerColor(owner));
                }
            }
        }

        // Every wire joined but cells left empty: the empty ones blink.
        if (fillHint && step / 8 % 2 == 0)
        {
            for (var c = 0; c < b.Cells; c++)
            {
                if (b.Dead[c] || b.Bridge[c] || w.WireOn(c) >= 0) continue;
                int cx = ox + b.X(c) * s + (s - 1) / 2, cy = oy + b.Y(c) * s + (s - 1) / 2;
                d.SetPixel(cx, cy, Color.FromArgb(120, 120, 130));
                if (s >= 8) d.SetPixel(cx + 1, cy, Color.FromArgb(120, 120, 130));
            }
        }
    }

    private void DrawCursor(IDisplay d, int table, int player, Color idle)
    {
        var seat = seats[player];
        var (ox, oy, s) = Layout(table);
        int x0 = ox + seat.X * s, y0 = oy + seat.Y * s, x1 = x0 + s - 1, y1 = y0 + s - 1;
        Color c;
        if (seat.BumpUntil > step) c = Warning;
        else if (seat.Drawing >= 0) c = Mix(WireColor(seat.Drawing), Color.White, 0.35f);
        else c = step / 9 % 2 == 0 ? idle : Scale(idle, 0.55f);
        var arm = s >= 8 ? 3 : 2;
        for (var i = 0; i < arm; i++)
        {
            d.SetPixel(x0 + i, y0, c); d.SetPixel(x0, y0 + i, c);
            d.SetPixel(x1 - i, y0, c); d.SetPixel(x1, y0 + i, c);
            d.SetPixel(x0 + i, y1, c); d.SetPixel(x0, y1 - i, c);
            d.SetPixel(x1 - i, y1, c); d.SetPixel(x1, y1 - i, c);
        }
    }
}
