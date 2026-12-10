using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace SalvoRush;

public partial class SalvoRushGame
{
    // Each player's half, in their own coordinates (player 2's turned round): the sea is a grid of
    // 3-px cells, grid lines on the cells' top and left edges, from (17, 33) to (47, 63).
    // The left panel shows your guns and the enemy fleet; the right your rounds and your own fleet.
    private const int SeaX = 17;
    private const int SeaY = 33;
    private const int SeaPx = SalvoSea.Size * 3;

    private static readonly Color Ember = Color.FromArgb(255, 90, 0);
    private static readonly Color Hull = Color.FromArgb(55, 4, 4);
    private static readonly Color ShellRed = Color.FromArgb(255, 50, 40);
    private static readonly Color SonarCyan = Color.FromArgb(40, 230, 255);
    private static readonly Color Steel = Color.FromArgb(90, 100, 120);

    internal static (float X, float Y) CellCentre(float cx, float cy) => (SeaX + cx * 3 + 1.5f, SeaY + cy * 3 + 1.5f);

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        if (Phase == SalvoPhase.Pick)
        {
            DrawPicker(d);
        }
        else
        {
            var views = new IDisplay[] { null!, d, new RotatedDisplay(d) };
            for (var p = 1; p <= 2; p++) DrawHalf(views[p], p);
            foreach (var r in rings) r.Draw(d);
            particles.Draw(d);
            for (var p = 1; p <= 2; p++)
            {
                var v = p == 1 ? display : new RotatedDisplay(display);
                pops[p].Draw(v);
                if (!IsComputer(p)) DrawMessage(v, p);
            }
            return;
        }
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
    }

    // ---------- One player's half ----------

    private void DrawHalf(IDisplay v, int p)
    {
        var fade = Phase == SalvoPhase.Intro ? Math.Clamp((step - phaseAt) / 24f, 0, 1) : 1f;
        DrawTugLine(v, p);
        DrawSea(v, p, fade);
        DrawSoundings(v, p);
        DrawGuns(v, p);
        DrawFleetGauge(v, 1, Target(p), Steel, false);
        DrawFleetGauge(v, 49, seas[p], ColorFx.Dim(PlayerColors[p], 0.55f), true);
        DrawRounds(v, p);
        if (Phase == SalvoPhase.Play || Phase == SalvoPhase.Intro && fade >= 1) DrawCursor(v, p);
        DrawShells(v, p);
    }

    // The middle line: your hits on the enemy fleet fill it from your left, in your colour.
    private void DrawTugLine(IDisplay v, int p)
    {
        var lit = Target(p).HitsTaken * 64 / SalvoSea.FleetCells;
        var c = PlayerColors[p];
        for (var x = 0; x < 64; x++)
            v.SetPixel(x, 32, x < lit ? ColorFx.Dim(c, x == lit - 1 ? 1f : 0.55f) : ColorFx.Dim(c, 0.1f));
    }

    private void DrawSea(IDisplay v, int p, float fade)
    {
        var sea = Target(p);
        var t = step;
        var reveal = Phase is SalvoPhase.RoundOver or SalvoPhase.MatchOver && (Phase == SalvoPhase.MatchOver || step - phaseAt >= RevealAt);
        for (var y = SeaY; y <= SeaY + SeaPx; y++)
        for (var x = SeaX; x <= SeaX + SeaPx; x++)
        {
            int gx = x - SeaX, gy = y - SeaY;
            var w = MathF.Sin(x * 0.55f + t * 0.13f) + MathF.Sin(y * 0.8f - t * 0.09f) + 0.6f * MathF.Sin((x - y) * 0.35f + t * 0.21f);
            var water = Color.FromArgb(0, Clamp(22 + w * 6), Clamp(62 + w * 15));
            var line = gx % 3 == 0 || gy % 3 == 0;
            Color c;
            if (line || gx >= SeaPx || gy >= SeaPx)
            {
                c = Color.FromArgb(0, Clamp(8 + w * 2), Clamp(24 + w * 4));
                // Lines inside a sunk (or revealed) ship are part of its hull.
                if (gx < SeaPx && gy < SeaPx && gx % 3 != 0 && gy % 3 == 0 && gy > 0 && SameShip(sea, gx / 3, gy / 3, gx / 3, gy / 3 - 1, reveal))
                    c = HullColor(sea.ShipAt(gx / 3, gy / 3)!, x, y);
                else if (gx < SeaPx && gy < SeaPx && gy % 3 != 0 && gx % 3 == 0 && gx > 0 && SameShip(sea, gx / 3, gy / 3, gx / 3 - 1, gy / 3, reveal))
                    c = HullColor(sea.ShipAt(gx / 3, gy / 3)!, x, y);
            }
            else
            {
                c = CellColor(sea, p, gx / 3, gy / 3, gx % 3, gy % 3, water, x, y, reveal);
            }
            v.SetPixel(x, y, fade < 1 ? ColorFx.Dim(c, fade) : c);
        }

        // Sunk ships glow round their outline; at the end, the ships nobody found show in grey.
        foreach (var ship in sea.Ships)
        {
            Color? edge = null;
            if (sunkAt.TryGetValue(ship, out var at))
            {
                var age = step - at;
                edge = age < 24 ? (age / 3 % 2 == 0 ? Color.White : Color.FromArgb(255, 40, 20))
                    : ColorFx.Dim(Color.FromArgb(255, 40, 25), 0.85f + 0.15f * MathF.Sin(step * 0.15f));
            }
            else if (reveal)
                edge = (step / 8 % 2 == 0) ? Color.FromArgb(150, 150, 170) : Color.FromArgb(80, 80, 100);
            if (edge == null) continue;
            int x0 = SeaX + ship.X * 3, y0 = SeaY + ship.Y * 3, x1 = SeaX + (ship.X + ship.W) * 3, y1 = SeaY + (ship.Y + ship.H) * 3;
            for (var x = x0; x <= x1; x++) { v.SetPixel(x, y0, edge.Value); v.SetPixel(x, y1, edge.Value); }
            for (var y = y0; y <= y1; y++) { v.SetPixel(x0, y, edge.Value); v.SetPixel(x1, y, edge.Value); }
        }
    }

    private bool SameShip(SalvoSea sea, int ax, int ay, int bx, int by, bool reveal)
    {
        var a = sea.ShipAt(ax, ay);
        return a != null && a == sea.ShipAt(bx, by) && (a.Sunk || reveal);
    }

    private Color HullColor(Ship ship, int x, int y)
    {
        if (!sunkAt.TryGetValue(ship, out var at)) return Color.FromArgb(34, 34, 46);
        var age = step - at;
        if (age < 30) return Lerp(Color.FromArgb(255, 230, 180), Hull, age / 30f);
        return Hash(x, y, step / 5) % 23 == 0 ? Ember : Hull;
    }

    private Color CellColor(SalvoSea sea, int p, int cx, int cy, int i, int j, Color water, int x, int y, bool reveal)
    {
        var k = cy * SalvoSea.Size + cx;
        var state = sea[cx, cy];
        var ship = sea.ShipAt(cx, cy);
        if (state == Cell.Hit)
        {
            if (ship!.Sunk) return HullColor(ship, x, y);
            var age = step - hitAt[p][k];
            if (age < 5) return Color.White;
            return (Hash(x, y, step / 2) % 5) switch
            {
                0 => Color.FromArgb(255, 210, 60),
                1 or 2 => Color.FromArgb(255, 110, 0),
                3 => Color.FromArgb(230, 40, 0),
                _ => Color.FromArgb(150, 20, 0),
            };
        }
        if (reveal && ship != null) return Color.FromArgb(34, 34, 46);
        var markAge = step - markAt[p][k];
        if (state == Cell.Miss)
        {
            if (markAge < 8) return Lerp(Color.White, Color.FromArgb(20, 40, 70), markAge / 8f);
            return i == 1 && j == 1 ? Color.FromArgb(110, 130, 160) : Color.FromArgb(3, 6, 12);
        }
        if (state == Cell.Clear)
        {
            if (markAt[p][k] < 0 || markAge < 0) return water;     // The clearing ripples out.
            if (markAge < 6) return Color.FromArgb(30, 90, 120);
            return Color.FromArgb(2, 5, 10);
        }
        return water;
    }

    private void DrawSoundings(IDisplay v, int p)
    {
        var sea = Target(p);
        foreach (var (sx, sy, count, at) in seats[p].Soundings)
        {
            // An empty sweep shows as the water it cleared; a sweep stops mattering once all it heard is hit.
            if (count == 0 && step - at >= 20) continue;
            var found = 0;
            for (var yy = sy - 1; yy <= sy + 1; yy++)
            for (var xx = sx - 1; xx <= sx + 1; xx++)
                if (SalvoSea.OnSea(xx, yy) && sea[xx, yy] == Cell.Hit) found++;
            if (count > 0 && found >= count) continue;
            int x0 = SeaX + Math.Max(0, sx - 1) * 3, y0 = SeaY + Math.Max(0, sy - 1) * 3;
            int x1 = SeaX + Math.Min(SalvoSea.Size, sx + 2) * 3, y1 = SeaY + Math.Min(SalvoSea.Size, sy + 2) * 3;
            var fresh = step - at < 20;
            var c = count == 0 ? Color.FromArgb(40, 60, 80) : fresh && step / 3 % 2 == 0 ? Color.White : Color.FromArgb(0, 150, 180);
            foreach (var (cx, cy, dx, dy) in new[] { (x0, y0, 1, 1), (x1, y0, -1, 1), (x0, y1, 1, -1), (x1, y1, -1, -1) })
            {
                v.SetPixel(cx, cy, c);
                v.SetPixel(cx + dx, cy, c);
                v.SetPixel(cx, cy + dy, c);
            }
            // The count, as dots along the top edge of the sweep (and on along the bottom past four).
            for (var n = 0; n < count; n++)
            {
                var (dx, dy) = n < 4 ? (x0 + 2 + n * 2, y0) : (x0 + 2 + (n - 4) * 2, y1);
                if (dx < x1) v.SetPixel(dx, dy, SonarCyan);
            }
        }
    }

    private void DrawCursor(IDisplay v, int p)
    {
        var seat = seats[p];
        int x = SeaX + seat.X * 3 - 1, y = SeaY + seat.Y * 3 - 1;
        var c = PlayerColors[p];
        Color col;
        if (step < seat.BumpUntil) col = step % 2 == 0 ? Color.White : ShellRed;
        else if (!Target(p).CanFireAt(seat.X, seat.Y)) col = ColorFx.Dim(c, 0.35f);
        else if (seat.Reload == 0 && Phase == SalvoPhase.Play) col = step / 4 % 3 == 0 ? Color.White : c;
        else col = ColorFx.Dim(c, 0.5f);
        for (var i = 0; i < 5; i++)
        for (var j = 0; j < 5; j++)
        {
            var edge = i == 0 || j == 0 || i == 4 || j == 4;
            if (!edge || i == 2 || j == 2) continue;
            v.SetPixel(x + i, y + j, col);
        }
    }

    private void DrawShells(IDisplay v, int p)
    {
        foreach (var s in shells)
        {
            if (s.Player != p) continue;
            var (tx, ty) = CellCentre(s.X, s.Y);
            const float fromX = 32, fromY = 64;
            for (var k = 3; k >= 0; k--)
            {
                var f = Math.Clamp((step - s.At - k * 0.6f) / FlightSteps, 0, 1);
                f = 1 - (1 - f) * (1 - f);    // Slowing as it drops onto the target.
                var c = k == 0 ? Color.FromArgb(255, 250, 220) : ColorFx.Dim(Color.FromArgb(255, 150, 40), 1f - k * 0.28f);
                v.SetPixel((int)MathF.Round(fromX + (tx - fromX) * f), (int)MathF.Round(fromY + (ty - fromY) * f), c);
            }
            // The target cell blinks as the shell comes in.
            if ((step - s.At) % 2 == 0)
            {
                int x = SeaX + s.X * 3 + 1, y = SeaY + s.Y * 3 + 1;
                v.SetPixel(x, y, Color.FromArgb(255, 220, 120));
                v.SetPixel(x + 1, y + 1, Color.FromArgb(255, 220, 120));
            }
        }
    }

    // ---------- Panels ----------

    private void DrawGuns(IDisplay v, int p)
    {
        var seat = seats[p];
        var playing = Phase == SalvoPhase.Play;
        // Shell: reloads in 0.8 s.
        v.SetPixel(2, 34, ShellRed); v.SetPixel(1, 35, ShellRed); v.SetPixel(2, 35, Color.FromArgb(255, 200, 160)); v.SetPixel(3, 35, ShellRed);
        v.SetPixel(1, 36, ShellRed); v.SetPixel(3, 36, ShellRed);
        var ready = playing && seat.Reload == 0 && !ShellInFlight(p);
        Bar(v, 5, 35, 10, playing ? 1f - seat.Reload / (float)ReloadSteps : 0, ShellRed, ready && step / 5 % 2 == 0);
        // Sonar: recharges in 8 s.
        for (var a = 0; a < 8; a++)
        {
            var (dx, dy) = a switch { 0 => (1, 0), 1 => (2, 0), 2 => (3, 1), 3 => (3, 2), 4 => (2, 3), 5 => (1, 3), 6 => (0, 2), _ => (0, 1) };
            v.SetPixel(dx, 39 + dy, ColorFx.Dim(SonarCyan, 0.7f));
        }
        if (playing && seat.Sonar == 0 && step / 6 % 2 == 0) v.SetPixel(1, 40, SonarCyan);
        Bar(v, 5, 40, 10, playing ? 1f - seat.Sonar / (float)SonarSteps : 0, SonarCyan, playing && seat.Sonar == 0 && step / 5 % 2 == 0);
    }

    private static void Bar(IDisplay v, int x, int y, int width, float fill, Color c, bool blink)
    {
        var lit = (int)MathF.Round(Math.Clamp(fill, 0, 1) * width);
        for (var i = 0; i < width; i++)
        {
            var col = i < lit ? (lit == width ? (blink ? Color.White : c) : ColorFx.Dim(c, 0.45f)) : ColorFx.Dim(c, 0.08f);
            v.SetPixel(x + i, y, col);
            v.SetPixel(x + i, y + 1, col);
        }
    }

    /// <summary>A fleet as five rows of segments; sunk ships turn red. Mirrored hangs them from the right edge.</summary>
    private void DrawFleetGauge(IDisplay v, int left, SalvoSea sea, Color afloat, bool mirrored)
    {
        for (var n = 0; n < sea.Ships.Count; n++)
        {
            var ship = sea.Ships.OrderByDescending(s => s.Length).ElementAt(n);
            var y = 46 + n * 3;
            var width = ship.Length * 3 - 1;
            var x0 = mirrored ? 63 - width : left;
            Color c;
            if (sunkAt.TryGetValue(ship, out var at))
                c = step - at < 24 && (step - at) / 3 % 2 == 0 ? Color.White : Color.FromArgb(150, 10, 6);
            else c = afloat;
            for (var i = 0; i < width; i++)
            {
                if (i % 3 == 2) continue;
                v.SetPixel(x0 + i, y, c);
                v.SetPixel(x0 + i, y + 1, c);
            }
        }
    }

    private void DrawRounds(IDisplay v, int p)
    {
        var c = PlayerColors[p];
        for (var r = 0; r < RoundsToWin; r++)
        {
            var x = 51 + r * 7;
            var won = wins[p] > r;
            for (var i = 0; i < 5; i++)
            for (var j = 0; j < 5; j++)
            {
                var edge = i == 0 || j == 0 || i == 4 || j == 4;
                if (won || edge) v.SetPixel(x + i, 34 + j, won ? c : ColorFx.Dim(c, 0.3f));
            }
        }
        var tag = IsComputer(p) ? "CPU" : p == 1 ? "P1" : "P2";
        TinyFont.DrawCentered(v, 56, 41, ColorFx.Dim(c, 0.8f), tag);
    }

    // ---------- Messages ----------

    private void DrawMessage(IDisplay v, int p)
    {
        var t = step - phaseAt;
        string? text = null;
        string? second = null;
        var color = PlayerColors[p];
        switch (Phase)
        {
            case SalvoPhase.Intro:
                text = t < 34 ? (round == 1 ? "SINK THEM ALL" : wins[1] == 1 && wins[2] == 1 ? "DECIDER" : $"ROUND {round}") : "READY";
                if (t < 34 && round == 1) second = "FIRST TO 2";
                break;
            case SalvoPhase.Play when t < 14:
                text = "FIRE!";
                color = t / 2 % 2 == 0 ? Color.White : ShellRed;
                break;
            case SalvoPhase.RoundOver when t >= TextAt:
                text = $"{(roundWinner == p ? "WON" : "LOST")}  {wins[p]}-{wins[3 - p]}";
                if (roundWinner != p) color = Color.FromArgb(150, 150, 165);
                break;
            case SalvoPhase.MatchOver:
                var won = MatchWinner == p;
                text = won ? "VICTORY" : "DEFEAT";
                color = won ? (t / 6 % 2 == 0 ? Color.White : color) : Color.FromArgb(150, 150, 165);
                second = won ? $"{ShotsFired(p)} SHOTS" : IsComputer(3 - p) ? "CPU WINS" : $"{wins[p]} - {wins[3 - p]}";
                break;
        }
        if (text == null) return;
        var top = second == null ? 44 : 41;
        var height = second == null ? 9 : 15;
        v.DrawRectangle(0, top - 2, 64, height, Color.Black, Color.Black);
        v.DrawLine(0, top - 2, 63, top - 2, ColorFx.Dim(color, 0.4f));
        v.DrawLine(0, top + height - 3, 63, top + height - 3, ColorFx.Dim(color, 0.4f));
        TinyFont.DrawCentered(v, 32, top, color, text);
        if (second != null) TinyFont.DrawCentered(v, 32, top + 7, ColorFx.Dim(color, 0.75f), second);
    }

    // ---------- Picker ----------

    private static readonly string[] LevelNames = { "EASY", "NORMAL", "HARD" };

    private void DrawPicker(IDisplay v)
    {
        var t = step;
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var w = MathF.Sin(x * 0.4f + t * 0.1f) + MathF.Sin(y * 0.6f - t * 0.07f);
            v.SetPixel(x, y, Color.FromArgb(0, Clamp(8 + w * 3), Clamp(22 + w * 7)));
        }
        TinyFont.DrawCentered(v, 32, 3, Color.FromArgb(255, 70, 40), "SALVO", 2);
        TinyFont.DrawCentered(v, 32, 15, Color.White, "RUSH");

        // A destroyer crosses, leaving a wake.
        var sx = (int)(t * 0.35f % 90) - 16;
        for (var i = 0; i < 12; i++) v.SetPixel(sx - i - 2, 23, ColorFx.Dim(Color.FromArgb(120, 170, 220), 1f - i / 12f));
        v.DrawRectangle(sx, 22, 11, 2, Steel, Steel);
        v.DrawRectangle(sx + 3, 21, 4, 1, Color.FromArgb(150, 160, 180), Color.FromArgb(150, 160, 180));
        v.SetPixel(sx + 11, 23, Steel);
        if (t / 20 % 3 == 0) v.SetPixel(sx + 5, 20, Color.FromArgb(70, 70, 80));

        for (var i = 0; i < 3; i++)
        {
            var y = PickY(i);
            var on = i == pick;
            var c = on ? Color.White : Color.FromArgb(90, 110, 140);
            if (on)
            {
                v.DrawRectangle(10, y - 2, 44, 9, Color.Black, Color.Black);
                var bc = t / 6 % 2 == 0 ? PlayerColors[1] : ColorFx.Dim(PlayerColors[1], 0.5f);
                v.DrawRectangle(10, y - 2, 44, 9, bc);
            }
            TinyFont.DrawCentered(v, 32, y, c, LevelNames[i]);
        }
        TinyFont.DrawCentered(v, 32, 58, t / 15 % 2 == 0 ? ShellRed : ColorFx.Dim(ShellRed, 0.5f), "RED: GO");
    }

    // ---------- Colour helpers ----------

    private static int Clamp(float v) => Math.Clamp((int)v, 0, 255);

    private static Color Lerp(Color a, Color b, float f)
    {
        f = Math.Clamp(f, 0, 1);
        return Color.FromArgb(Clamp(a.R + (b.R - a.R) * f), Clamp(a.G + (b.G - a.G) * f), Clamp(a.B + (b.B - a.B) * f));
    }

    private static int Hash(int x, int y, int t)
    {
        unchecked
        {
            var h = x * 73856093 ^ y * 19349663 ^ t * 83492791;
            return (h ^ (h >> 13)) & 0x7fffffff;
        }
    }
}
