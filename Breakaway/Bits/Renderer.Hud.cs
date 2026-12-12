using static Breakaway.Bits.K;

namespace Breakaway.Bits;

public sealed partial class Renderer
{
    private static readonly double[] TurnGlow = { 255, 120, 200 };

    // The pick screen: the race scene dimmed behind a car on a lit turntable, or the power-up's icon.
    private void PickScene(Car c, PickState pk)
    {
        for (var i = 0; i < W * h * 3; i++) fb[i] *= 0.3f;
        var big = h > 40;
        var cy = big ? 40 : 21;
        if (pk.Stage == 0)
        {
            var pw = big ? 40 : 24;
            for (var x = -pw * 0.7; x <= pw * 0.7; x++)
            for (var q = 0; q < 2; q++)
            {
                var a = 1 - Math.Abs(x) / (pw * 0.7);
                Add(Rnd(W / 2.0 + x), cy + q, TurnGlow, 0.9 * a * (q != 0 ? 0.4 : 1));
            }
            var was = emOn;
            emOn = false;
            LitCar(c, W / 2.0, cy, pw, 0, c.Spr, Math.Sin(R.Frame * 0.05) * 0.7, false, 0, 0, c.Pw, c.Color);
            emOn = was;
        }
        else if (pk.Stage == 1)
        {
            int sc = big ? 3 : 2, sz = 9 * sc;
            DrawIcon(c.Pw.Icon, c.Pw.Col, Rnd(W / 2.0 - sz / 2.0), cy - sz + (big ? 4 : 2), sc, 1.6);
        }
    }

    private static readonly double[] IconW = { 235, 235, 245 }, IconR = { 230, 40, 50 }, IconO = { 255, 150, 40 };

    private void DrawIcon(string[] icon, double[] col, int x, int y, int sc, double em)
    {
        for (var r = 0; r < 9; r++)
        for (var q = 0; q < 9; q++)
        {
            var ch = icon[r][q];
            if (ch == '.') continue;
            var c = ch == 'c' ? col : ch == 'w' ? IconW : ch == 'r' ? IconR : IconO;
            for (var a = 0; a < sc; a++)
            for (var b = 0; b < sc; b++)
            {
                var yy = y + r * sc + b;
                if (yy >= 0 && yy < h) Put(x + q * sc + a, yy, c[0] * em, c[1] * em, c[2] * em);
            }
        }
    }

    // ---------------------------------------------------------------- HUD

    public static readonly string[] ORD = { "1ST", "2ND", "3RD", "4TH", "5TH", "6TH" };
    private static readonly double[] Gold = { 255, 215, 60 }, White = { 235, 235, 245 }, Dim = { 170, 160, 190 }, Mint = { 80, 255, 140 };
    private static readonly double[] Hot = { 255, 140, 60 }, BadRed = { 255, 90, 90 }, Cyanish = { 120, 230, 255 }, Off = { 30, 24, 40 };

    private void DrawHud(Frame f, Car c)
    {
        var big = h > 40;
        if (R.TCam != null && V == R.Views[0])
        {
            for (var x = 0; x < W; x++)
            for (var r = 0; r < 4; r++)
            {
                f.Put(x, r, 0, 0, 0);
                f.Put(x, h - 1 - r, 0, 0, 0);
            }
            if (((R.Frame >> 3) & 1) != 0)
            {
                f.Put(2, 6, 255, 40, 40); f.Put(3, 6, 255, 40, 40);
                f.Put(2, 7, 255, 40, 40); f.Put(3, 7, 255, 40, 40);
            }
            f.Text("REPLAY", 6, 5, White);
            if (c.MsgT > 0) f.Text(c.Msg, Rnd(W / 2.0 - Frame.TextW(c.Msg) / 2.0), h - 13, Gold);
            return;
        }
        if (R.Phase == RacePhase.Pick)
        {
            var pk = c.Player >= 0 && c.Player < R.Pick.Length ? R.Pick[c.Player] : null;
            if (pk == null)
            {
                f.Centered("WAIT", Rnd(h / 2.0) - 2, Dim);
                return;
            }
            if (pk.Stage == 2)
            {
                f.Centered("READY", Rnd(h / 2.0) - 2, Mint);
                return;
            }
            var name = pk.Stage == 0 ? c.Kind.Name : c.Pw.Name;
            var blink = ((R.Frame >> 4) & 1) != 0;
            f.Centered(name, 1, pk.Stage == 0 ? White : c.Pw.Col);
            if (blink)
            {
                f.Text("<", 1, Rnd(h * 0.45), Dim);
                f.Text(">", W - 4, Rnd(h * 0.45), Dim);
            }
            if (pk.Stage == 0)
            {
                string[] lab = { "S", "G", "H" };
                var y = h - 6;
                for (var j = 0; j < 3; j++)
                {
                    var v = c.Kind.St[j];
                    var x = 2 + j * 21;
                    f.Text(lab[j], x, y, Dim, 1, false);
                    for (var q = 0; q < 5; q++)
                    for (var r = 1; r < 4; r++)
                    for (var w = 0; w < 2; w++)
                        if (q < v) f.Put(x + 4 + q * 3 + w, y + r, 255, 200, 60);
                        else f.Put(x + 4 + q * 3 + w, y + r, 50, 40, 60);
                }
            }
            else f.Centered(c.Pw.Tip, h - 6, Dim);
            return;
        }
        if (R.Phase == RacePhase.Count)
        {
            var n = (int)Math.Ceiling(3.2 - R.Tm - 0.2);
            var s = n > 0 ? n.ToString() : "GO!";
            f.Text(s, Rnd(W / 2.0 - Frame.TextW(s, 2) / 2.0), Rnd(h * 0.3) - 5, n > 0 ? White : Mint, 2);
            return;
        }
        if (R.RaceT < 0.8) f.Text("GO!", Rnd(W / 2.0 - Frame.TextW("GO!", 2) / 2.0), Rnd(h * 0.3) - 5, Mint, 2);
        f.Text(c.Place >= 1 && c.Place <= 6 ? ORD[c.Place - 1] : "", 1, 1, c.Place == 1 ? Gold : White);
        var lap = (int)Clamp(Math.Floor(c.D / R.T.Len) + 1, 1, LAPS);
        var ls = c.Finished ? "END" : lap + "/" + LAPS;
        f.Text(ls, W - Frame.TextW(ls) - 1, 1, lap == LAPS && !c.Finished ? Hot : Dim);
        // nitro bar
        var by = h - 2;
        var ready = c.Nitro >= 0.25;
        for (var x = 0; x < 14; x++)
        {
            var on = x < Rnd(c.Nitro * 14);
            if (!on) f.Put(1 + x, by, Off);
            else if (ready) f.Put(1 + x, by, 255, 200, 40);
            else f.Put(1 + x, by, 120, 90, 30);
        }
        // power-up: letter and charge bar, bottom right; blinks when ready
        {
            var pw = c.Pw;
            var rdy = c.Pc >= 1;
            var x = W - 16;
            var show = !rdy || ((R.Frame >> 3) & 1) != 0;
            if (show) f.Text(pw.Name[0].ToString(), x, h - 7, rdy ? pw.Col : new double[] { 90, 80, 110 }, 1, false);
            for (var q = 0; q < 10; q++)
            {
                if (q < Rnd(c.Pc * 10)) f.Put(x + 5 + q, by, pw.Col, rdy ? 1 : 0.45);
                else f.Put(x + 5 + q, by, Off);
            }
        }
        if (c.Finished)
        {
            var s = c.FinishPlace >= 1 && c.FinishPlace <= 6 ? ORD[c.FinishPlace - 1] : "";
            f.Text(s, Rnd(W / 2.0 - Frame.TextW(s, 2) / 2.0), Rnd(h * 0.28) - 4, c.FinishPlace == 1 ? Gold : White, 2);
            if (c.FinishPlace == 1 && ((R.Frame >> 3) & 1) != 0) f.Centered("WIN", Rnd(h * 0.28) + 8, Gold);
            return;
        }
        if (c.MsgT > 0)
        {
            var s = c.Msg;
            var col = s is "OOPS" or "WRECKED" or "SPUN" ? BadRed : s is "TAKEDOWN" or "DOUBLE!" or "TRIPLE!" ? Gold : s == c.Pw.Name ? c.Pw.Col : Cyanish;
            f.Text(s, Rnd(W / 2.0 - Frame.TextW(s) / 2.0), big ? 9 : 8, col);
        }
    }
}
