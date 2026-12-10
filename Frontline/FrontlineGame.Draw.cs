using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Frontline;

public partial class FrontlineGame
{
    // Player 1 is cyan, at the near end; player 2 is pink, at the far end (or the computer).
    private static readonly Color[] PlayerColors = { Color.FromArgb(150, 150, 165), Color.FromArgb(40, 224, 224), Color.FromArgb(255, 79, 166) };
    private static readonly Color Gold = Color.FromArgb(255, 196, 0);
    private static readonly Color Red = Color.FromArgb(255, 48, 40);
    private static readonly Color Grey = Color.FromArgb(110, 108, 124);
    private static readonly Color NeutralFill = Color.FromArgb(16, 16, 22);
    private static readonly Color NeutralEdge = Color.FromArgb(58, 58, 72);
    private static readonly string[] LevelNames = { "EASY", "NORMAL", "HARD" };

    private static Color PlayerColor(int p) => PlayerColors[p];
    private static Color OwnerColor(int o) => PlayerColors[o];
    private static Color Dim(Color c, float f) => ColorFx.Dim(c, f);
    private static Color Fill(int o) => o == 0 ? NeutralFill : Dim(PlayerColors[o], 0.17f);
    private static Color Edge(int o) => o == 0 ? NeutralEdge : Dim(PlayerColors[o], 0.55f);

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>A player's end of the screen, in their own coordinates: the strip is rows 58 to 63.</summary>
    private IDisplay End(IDisplay screen, int p) =>
        p == 1 ? screen : mode == FrontlineMode.VsComputer ? new OffsetDisplay(screen, 0, -58) : new RotatedDisplay(screen);

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        var edgeColors = EdgeOverrides();
        DrawMap(d, edgeColors);
        if (Phase is FrontPhase.Play or FrontPhase.Over)
        {
            DrawRoutes(d);
            DrawUnits(d);
        }
        if (Phase != FrontPhase.Pick) DrawLabels(d);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);

        for (var p = 1; p <= 2; p++) DrawStrip(End(display, p), p);
        if (Phase == FrontPhase.Pick) DrawPicker(display);
        if (Phase == FrontPhase.Intro) DrawIntro(display);
        if (Phase == FrontPhase.Over) DrawVerdict(display);
    }

    // The colour for each territory's outline this frame: cursors, picked-up territories, the
    // computer's orders, capitals; Color.Empty means its owner's usual outline.
    private Color[] EdgeOverrides()
    {
        var colors = new Color[FrontMap.Count];
        if (Phase is not (FrontPhase.Play or FrontPhase.Intro)) return colors;
        for (var t = 0; t < FrontMap.Count; t++)
            if (World.IsCapital(t) && World.Owner(t) != 0)
            {
                var pulse = 0.55f + 0.45f * MathF.Sin(step * 0.18f);
                colors[t] = Mix(Edge(World.Owner(t)), Gold, pulse);
            }
        if (step - aiFlashAt < 14 && aiFlashFrom >= 0)
            colors[aiFlashFrom] = (step - aiFlashAt) % 4 < 2 ? Color.White : PlayerColor(2);
        if (Phase != FrontPhase.Play) return colors;
        for (var p = 1; p <= 2; p++)
        {
            if (IsComputer(p)) continue;
            var seat = seats[p];
            var bump = step < seat.BumpUntil;
            if (seat.Source >= 0) colors[seat.Source] = PlayerColor(p);
            var on = step % 16 < 10;
            var c = bump ? (step % 4 < 2 ? Red : Dim(Red, 0.4f)) : on ? Color.White : PlayerColor(p);
            if (seat.Cursor != seat.Source || bump) colors[seat.Cursor] = c;
        }
        return colors;
    }

    private void DrawMap(IDisplay d, Color[] edgeColors)
    {
        var intro = Phase == FrontPhase.Intro ? (step - phaseAt) * 1.5f : float.MaxValue;
        var over = Phase == FrontPhase.Over && winner != 0 ? step - phaseAt - 20 : -1;
        int[]? hops = null;
        if (over >= 0)
        {
            var cap = World.CapitalOf(winner);
            hops = Enumerable.Range(0, FrontMap.Count).Select(k => Map.Hops(cap, k)).ToArray();
        }
        var dimAll = Phase == FrontPhase.Pick;
        var sourceAnts = new int[FrontMap.Count];
        for (var p = 1; p <= 2; p++) if (seats[p].Source >= 0) sourceAnts[seats[p].Source] = p;

        for (var y = FrontMap.Top; y <= FrontMap.Bottom; y++)
        for (var x = 0; x < FrontMap.Width; x++)
        {
            if (Map.IsBorder(x, y)) continue;
            var k = Map[x, y];
            var o = World.Owner(k);
            var edge = Map.IsEdge(x, y);
            Color c;

            // A fresh capture washes over the territory from where the soldier broke in.
            var since = step - captureAt[k];
            if (since < CaptureWipeSteps)
            {
                var (fx, fy) = captureFrom[k];
                var dist = MathF.Sqrt((x - fx) * (x - fx) + (y - fy) * (y - fy));
                var r = since * 2.4f;
                if (dist > r) o = capturedFrom[k];
                else if (r - dist < 1.6f) { d.SetPixel(x, y, Mix(PlayerColor(o), Color.White, 0.3f)); continue; }
            }
            if (hops != null && hops[k] >= 0 && over >= hops[k] * 10)
            {
                var fresh = over - hops[k] * 10;
                o = winner;
                if (fresh < 4) { d.SetPixel(x, y, Dim(PlayerColor(o), 0.8f)); continue; }
            }

            if (edge)
            {
                c = edgeColors[k] != Color.Empty ? edgeColors[k] : Edge(o);
                if (sourceAnts[k] != 0 && (x + y + step / 2) % 4 < 2) c = Color.White;
            }
            else c = Fill(o);
            if (dimAll) c = Dim(c, 0.45f);

            if (intro < float.MaxValue)
            {
                var dist = MathF.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f));
                if (dist > intro) continue;
                if (intro - dist < 1.5f) c = Dim(Color.White, 0.6f);
            }
            d.SetPixel(x, y, c);
        }
    }

    // Where a picked-up territory's troops would march: a dotted line that runs toward the target.
    private void DrawRoutes(IDisplay d)
    {
        if (Phase != FrontPhase.Play) return;
        for (var p = 1; p <= 2; p++)
        {
            var seat = seats[p];
            if (IsComputer(p) || seat.Source < 0 || seat.Cursor == seat.Source) continue;
            var route = World.Route(seat.Source, seat.Cursor);
            if (route == null) continue;
            var pts = new List<(float X, float Y)> { Map.Heart(route[0]) };
            for (var i = 1; i < route.Count; i++)
            {
                var (gx, gy) = Map.Gate(route[i - 1], route[i]);
                pts.Add((gx, gy));
                pts.Add(Map.Heart(route[i]));
            }
            var c = World.Owner(seat.Cursor) == p ? Dim(PlayerColor(p), 0.6f) : PlayerColor(p);
            var phase = step / 2 % 4;
            var walked = 0f;
            for (var i = 1; i < pts.Count; i++)
            {
                var (ax, ay) = pts[i - 1];
                var (bx, by) = pts[i];
                var len = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                for (var s = 0f; s < len; s += 1f)
                {
                    var n = (int)(walked + s);
                    if ((n - phase) % 4 != 0) continue;
                    var t = len == 0 ? 0 : s / len;
                    d.SetPixel((int)MathF.Round(ax + (bx - ax) * t), (int)MathF.Round(ay + (by - ay) * t), c);
                }
                walked += len;
            }
        }
    }

    private void DrawUnits(IDisplay d)
    {
        foreach (var u in World.Units)
        {
            var leg = Math.Clamp(u.Leg, 1, u.Path.Length - 1);
            var (ax, ay) = u.Path[leg - 1];
            var (bx, by) = u.Path[leg];
            var len = MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            float px = 0, py = 0, fx = 0, fy = 0;
            if (len > 0.01f)
            {
                fx = (bx - ax) / len;
                fy = (by - ay) / len;
                px = -fy * u.Offset;
                py = fx * u.Offset;
            }
            var x = (int)MathF.Round(u.X + px);
            var y = (int)MathF.Round(u.Y + py);
            var c = PlayerColor(u.Owner);
            d.SetPixel((int)MathF.Round(u.X + px - fx * 1.5f), (int)MathF.Round(u.Y + py - fy * 1.5f), Dim(c, 0.35f));
            d.SetPixel(x, y, (x + y + step) % 7 == 0 ? Color.White : c);
        }
    }

    private void DrawLabels(IDisplay d)
    {
        if (Phase == FrontPhase.Intro && step - phaseAt < 40) return;
        for (var t = 0; t < FrontMap.Count; t++)
        {
            var n = World.Troops(t);
            var text = n.ToString();
            var (lx, ly) = Map.Label[t];
            if (text.Length == 1) lx += 2;
            var o = World.Owner(t);
            var c = o == 0 ? Color.FromArgb(150, 150, 160) : PlayerColor(o);
            if (step - hitAt[t] < 3) c = Color.White;
            if (step - captureAt[t] < 8 && step % 4 < 2) c = Color.White;
            TinyFont.Draw(d, lx, ly, c, text);
        }
    }

    // A player's strip: land held, the clock, and news or their marching strength.
    private void DrawStrip(IDisplay h, int p)
    {
        var seat = seats[p];
        for (var y = 58; y < 64; y++)
        for (var x = 0; x < 64; x++)
            h.SetPixel(x, y, Color.Black);
        if (Phase == FrontPhase.Pick && p == 2) return;

        var c = PlayerColor(p);
        for (var j = 0; j < 3; j++)
        for (var i = 0; i < 3; i++)
            h.SetPixel(1 + i, 60 + j, c);
        TinyFont.Draw(h, 6, 59, c, World.Land(p).ToString());

        var note = step < seat.NoteUntil && seat.Note != "" ? seat.Note : "";
        if (Phase == FrontPhase.Intro) note = IsComputer(p) ? "" : "TAKE CAPITAL";
        if (Phase == FrontPhase.Over) note = "";
        if (note != "")
        {
            TinyFont.Draw(h, 63 - TinyFont.Width(note), 59, Phase == FrontPhase.Intro ? Gold : seat.NoteColor, note);
            return;
        }

        var left = TimeLeftSteps / StepsPerSecond;
        var clock = $"{left / 60}:{left % 60:00}";
        var cc = left <= 30 && Phase == FrontPhase.Play ? (step % 30 < 15 ? Red : Dim(Red, 0.5f)) : Color.FromArgb(100, 100, 120);
        TinyFont.DrawCentered(h, 32, 59, cc, clock);
        var right = IsComputer(p) && ai != null ? LevelNames[(int)ai.Level] : World.Strength(p).ToString();
        TinyFont.Draw(h, 63 - TinyFont.Width(right), 59, Dim(c, 0.6f), right);
    }

    private void DrawPicker(IDisplay screen)
    {
        for (var y = 10; y < 52; y++)
        for (var x = 8; x < 56; x++)
            screen.SetPixel(x, y, (x == 8 || x == 55 || y == 10 || y == 51) ? Dim(PlayerColor(1), 0.5f) : Color.Black);
        TinyFont.DrawCentered(screen, 32, 13, Gold, "FRONTLINE");
        for (var i = 0; i < 3; i++)
        {
            var y = 22 + i * 7;
            var sel = i == pick;
            TinyFont.DrawCentered(screen, 32, y, sel ? PlayerColor(1) : Grey, LevelNames[i]);
            if (sel && step % 20 < 14)
            {
                TinyFont.Draw(screen, 13, y, Color.White, ">");
                TinyFont.Draw(screen, 48, y, Color.White, "<");
            }
        }
        TinyFont.DrawCentered(screen, 32, 44, Dim(Color.White, 0.5f), "VS CPU");
    }

    private void DrawIntro(IDisplay screen)
    {
        var t = step - phaseAt;
        if (t < 40) return;
        for (var p = 1; p <= 2; p++)
        {
            if (IsComputer(p)) continue;
            var h = p == 1 || mode == FrontlineMode.VsComputer ? screen : new RotatedDisplay(screen);
            var y = 34;
            for (var j = y - 2; j < y + 7; j++)
            for (var x = 12; x < 52; x++)
                h.SetPixel(x, j, Color.Black);
            const string title = "FRONTLINE";
            var x0 = 32 - TinyFont.Width(title) / 2;
            for (var k = 0; k < title.Length; k++)
                TinyFont.Draw(h, x0 + k * TinyFont.Advance, y, (t - 40) / 2 % 16 == k ? Color.White : Gold, title[k].ToString());
        }
    }

    private void DrawVerdict(IDisplay screen)
    {
        var t = step - phaseAt;
        if (t < 30) return;
        for (var p = 1; p <= 2; p++)
        {
            if (IsComputer(p)) continue;
            var h = p == 1 ? screen : new RotatedDisplay(screen);
            var text = winner == 0 ? "DRAW" : winner == p ? "VICTORY" : "DEFEAT";
            var why = winner == 0 ? "EVEN LAND" : capitalFell ? "CAPITAL TAKEN" : "MOST LAND";
            var c = winner == p ? (step % 16 < 8 ? Color.White : PlayerColor(p)) : winner == 0 ? Color.White : Grey;
            for (var j = 38; j < 53; j++)
            for (var x = 6; x < 58; x++)
                h.SetPixel(x, j, j == 38 || j == 52 ? Dim(winner == p ? PlayerColor(p) : Grey, 0.5f) : Color.Black);
            TinyFont.DrawCentered(h, 32, 40, c, text);
            TinyFont.DrawCentered(h, 32, 46, Grey, why);
        }
    }
}
