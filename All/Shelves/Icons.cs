using static System.Math;

namespace All.Shelves;

/// <summary>
/// One animated 24×24 picture per game, keyed by the catalog name. Each draws into a 24×24
/// canvas at time <c>t</c> seconds; anything drawn past the edge is clipped. A game with no icon
/// here gets <see cref="Fallback"/>: its first letter on a tile in its shelf colour.
/// </summary>
public static class Icons
{
    private static int F(double v) => (int)Floor(v);

    private static readonly Dictionary<string, Action<PixelCanvas, double>> All = new()
    {
        // ---- Shooters
        ["Slingwake"] = (g, t) =>
        {
            // A ship swings a mine round on its tether, the rope going hot magenta, then lets go:
            // the mine sails into a drone and both go up in a ring.
            g.S(3, 20, "#3a3f58"); g.S(21, 3, "#3a3f58"); g.S(13, 22, "#2a2e40");
            var p = t % 3.0;
            double sx = 9, sy = 14;
            double dx = 18, dy = 5;
            if (p < 2.4 || p > 2.95) { g.O(dx, dy, 2, "#ff5ca8"); g.S(dx, dy, "#ffffff"); }
            var swing = Min(p, 1.6);
            var a = swing * 6.5 - 1.2;
            var hot = p > 1.0 && p < 1.6;
            double mx, my;
            if (p < 1.6)
            {
                (mx, my) = (sx + Cos(a) * 8, sy + Sin(a) * 8);
                var rope = hot && F(t * 12) % 2 == 0 ? "#ff3cdc" : hot ? "#a040ff" : "#6a8ab0";
                g.L(sx, sy, mx, my, rope);
            }
            else
            {
                double ax = sx + Cos(a) * 8, ay = sy + Sin(a) * 8;
                var k = Min(1, (p - 1.6) / 0.8);
                (mx, my) = (ax + (dx - ax) * k, ay + (dy - ay) * k);
            }
            var ship = (int)Round(Atan2(my - sy, mx - sx) / (PI / 4));
            // The ship: a dart pointing along the rope, wings swept back.
            var h = ship * PI / 4;
            g.L(sx - Cos(h + 0.7) * 2.5, sy - Sin(h + 0.7) * 2.5, sx + Cos(h) * 3, sy + Sin(h) * 3, "#6ee1ff");
            g.L(sx - Cos(h - 0.7) * 2.5, sy - Sin(h - 0.7) * 2.5, sx + Cos(h) * 3, sy + Sin(h) * 3, "#6ee1ff");
            g.S(sx + Cos(h) * 3, sy + Sin(h) * 3, "#ffffff");
            if (p < 2.4) { g.C(mx, my, 2, "#ff8a3c"); g.S(mx, my, "#ffd27a"); }
            else
            {
                var k = (p - 2.4) / 0.6;
                g.O(dx, dy, (int)Round(1 + k * 4), k < 0.5 ? "#ffffff" : "#ff8a3c");
                for (var i = 0; i < 5; i++) g.S(dx + Cos(i * 1.26) * k * 7, dy + Sin(i * 1.26) * k * 7, "#ffcd5a");
            }
        },
        ["Shred Trials"] = (g, t) =>
        {
            // A clock ticks at the top; a drone flung into the charged wall is shredded to sparks.
            for (var i = 0; i < 24; i++) g.S(23, i, F(t * 8 + i) % 3 == 0 ? "#b26bff" : "#4a2a7a");
            g.O(6, 6, 4, "#5a6080");
            var hand = t * 2;
            g.L(6, 6, 6 + Sin(hand) * 3, 6 - Cos(hand) * 3, "#ffcd5a");
            var p = t % 2.0;
            if (p < 1.3)
            {
                var k = p / 1.3;
                double x = 4 + k * 17, y = 18 - k * 4;
                g.L(x - 4, y + 1, x - 1, y, "#3a2a58");
                g.R(x - 1, y - 1, 3, 3, "#ff5ca8"); g.S(x, y, "#ffffff");
            }
            else
            {
                var k = (p - 1.3) / 0.7;
                for (var i = 0; i < 6; i++)
                {
                    var a = PI * 0.6 + i * 0.32;
                    g.S(21 + Cos(a) * k * 8, 14 + Sin(a) * k * 8, k < 0.6 ? "#ffffff" : "#ff5ca8");
                }
            }
        },
        ["Wrecking Run"] = (g, t) =>
        {
            // A buggy shells a striped chimney until it goes over onto the radar.
            for (var x = 0; x < 24; x++) for (var y = 0; y < 24; y++) if ((x * 5 + y * 11) % 13 == 0) g.S(x, y, "#2a1a0c");
            var p = t % 3.2;
            var down = p > 2.0;
            g.R(16, 7, 8, 9, down ? "#4a4038" : "#525052");
            if (!down) { g.C(20, 11, 3, "#143a2c"); g.L(20, 11, 20 + Cos(t * 3) * 3, 11 + Sin(t * 3) * 3, "#28be78"); }
            else for (var i = 0; i < 9; i++) g.S(16 + i * 5 % 8, 7 + i * 7 % 9, "#8a7a68");
            if (p < 1.4)
            {
                g.R(9, 9, 5, 5, "#968a7a"); g.R(10, 10, 3, 3, "#100c0c");
                g.S(13, 9, p > 0.7 ? "#ff7828" : "#ffffff"); g.S(13, 13, "#ffffff");
                var b = p * 2 % 1;
                g.S(13, 19 - b * 5, "#ffc86e");
            }
            else
            {
                var reach = (int)(Math.Min(1, (p - 1.4) / 0.6) * 12);
                for (var x = 0; x < reach; x++) g.R(11 + x, 10, 1, 3, x / 3 % 2 == 0 ? "#b4301e" : "#968a7a");
                if (p > 2.0 && p < 2.5) g.O(19, 11, 1 + (int)((p - 2.0) * 12), "#ff8a1e");
            }
            g.R(11, 19, 5, 4, "#ff7614"); g.R(11, 19, 1, 4, "#181414"); g.R(15, 19, 1, 4, "#181414"); g.L(13, 20, 13, 17, "#ebe1cd");
        },
        ["Breachline"] = (g, t) =>
        {
            // A soldier pushes right along a jungle track, shoots a rifleman and lobs a grenade into a bunker.
            for (var x = 0; x < 24; x++) for (var y = 0; y < 24; y++) if ((x * 7 + y * 13) % 11 == 0) g.S(x, y, "#0d2a12");
            for (var x = 0; x < 24; x++) { var py = 16 - x / 4.0; g.S(x, py, "#3a2c16"); g.S(x, py + 1, "#2e2311"); }
            g.C(3, 5, 2, "#1d5a22"); g.C(20, 21, 2, "#1d5a22"); g.S(2, 4, "#3f9a36"); g.S(19, 20, "#3f9a36");
            g.R(16, 3, 6, 4, "#6e747e"); g.R(17, 4, 4, 2, "#2a2d33");
            var p = t % 2.6;
            double sx = 3 + Math.Min(p, 1.2) * 3, sy = 16;
            g.S(sx - 1, sy, "#2896b8"); g.S(sx + 1, sy, "#2896b8"); g.S(sx, sy - 1, "#2896b8"); g.S(sx, sy + 1, "#2896b8");
            g.S(sx, sy, "#d8faff"); g.S(sx + 2, sy, "#c8c8c8");
            double ex = 18, ey = 13;
            if (p < 1.0)
            {
                g.S(ex - 1, ey, "#645f39"); g.S(ex + 1, ey, "#645f39"); g.S(ex, ey - 1, "#645f39"); g.S(ex, ey + 1, "#645f39"); g.S(ex, ey, "#e0442c");
                var b = p * 4 % 1;
                g.S(sx + 3 + b * (ex - sx - 4), sy + b * (ey - sy), "#ffffff");
            }
            else if (p < 1.3) g.C(ex, ey, (p - 1.0) * 8, "#ff8a1e");
            if (p > 1.2 && p < 2.0)
            {
                var k = (p - 1.2) / 0.8;
                double gx = sx + (19 - sx) * k, gy = sy + (5 - sy) * k - Math.Sin(k * Math.PI) * 4;
                g.S(gx, gy, "#ffe04a");
            }
            else if (p >= 2.0)
            {
                var k = (p - 2.0) / 0.6;
                g.O(19, 5, (int)(1 + k * 4), k < 0.5 ? "#ffe04a" : "#ff8a1e");
                if (k < 0.4) g.C(19, 5, 2, "#ffffff");
            }
        },
        ["Shatterbelt"] = (g, t) =>
        {
            // A ship fires at a stone rock; it shatters into two halves and a spray of gold ore.
            g.S(3, 4, "#3a3f58"); g.S(20, 21, "#3a3f58"); g.S(9, 15, "#2a2e40");
            g.O(19, 5, 2, "#6ee1ff");
            var p = t % 2.4;
            double sx = 5, sy = 19;
            g.L(sx + 3, sy - 3, sx - 2, sy - 1, "#dce8ff"); g.L(sx + 3, sy - 3, sx + 1, sy + 2, "#dce8ff");
            g.S(sx + 3, sy - 3, "#ffffff");
            double rx = 15, ry = 9;
            if (p < 1.3)
            {
                var k = p / 1.3;
                double[] v = { 4.6, 3.8, 4.8, 3.6, 4.4, 4.0, 4.9, 3.7 };
                for (var i = 0; i < 8; i++)
                {
                    double a0 = i * PI / 4 + t * 0.6, a1 = (i + 1) * PI / 4 + t * 0.6;
                    g.L(rx + Cos(a0) * v[i], ry + Sin(a0) * v[i], rx + Cos(a1) * v[(i + 1) % 8], ry + Sin(a1) * v[(i + 1) % 8], "#af9170");
                }
                if (k > 0.35)
                {
                    var b = (k - 0.35) / 0.65;
                    g.S(sx + 3 + (rx - sx - 6) * b, sy - 3 + (ry - sy + 6) * b, "#ffffff");
                }
            }
            else
            {
                var k = (p - 1.3) / 1.1;
                var d = 1.5 + k * 6;
                g.O(rx - d, ry - d * 0.4, 2, "#af9170"); g.O(rx + d, ry + d * 0.5, 2, "#af9170");
                if (k < 0.2) g.C(rx, ry, 2, "#ffffff");
                for (var i = 0; i < 5; i++)
                {
                    var a = i * 1.3 + 0.4;
                    g.S(rx + Cos(a) * k * 8, ry + Sin(a) * k * 8, k < 0.8 ? "#ffcd5a" : "#7a5c1e");
                }
            }
        },
        ["Swarmfall"] = (g, t) =>
        {
            int sh = (int)Round(Sin(t * 2) * 2), f = F(t * 3) % 2;
            string[] cs = { "#ff5ca8", "#ffb03b", "#5cf2a0" };
            for (var r = 0; r < 3; r++)
            for (var c = 0; c < 4; c++)
            {
                int x = 3 + c * 5 + sh, y = 2 + r * 5;
                g.R(x, y, 3, 2, cs[r]); g.S(x - 1 + f * 2, y + 2, cs[r]); g.S(x + 1, y - 1, cs[r]);
            }
            g.R(10, 21, 5, 2, "#7fd0ff"); g.S(12, 20, "#7fd0ff"); g.S(12, 19 - t * 22 % 12, "#ffffff");
        },
        ["Skyburst"] = (g, t) =>
        {
            // Night over the water: a rocket climbs, slows and bursts, a new colour each time.
            for (var y = 0; y < 19; y++) g.R(0, y, 24, 1, y < 8 ? "#04060f" : y < 14 ? "#080c1e" : "#10142c");
            g.R(0, 19, 24, 5, "#05070f");
            g.S(3, 3, "#8890b0"); g.S(20, 5, "#8890b0"); g.S(15, 2, "#5a6080");
            string[] cs = { "#ff3848", "#38ff60", "#4a78ff" };
            var cycle = F(t / 2.2);
            var c = cs[cycle % 3];
            var p = t % 2.2;
            double bx = 8 + cycle * 5 % 9, by = 8;
            if (p < 0.7)
            {
                var k = p / 0.7;
                var ry = 18 - (18 - by) * (1 - (1 - k) * (1 - k));
                g.S(bx, ry, "#ffffff"); g.S(bx, ry + 1, c); g.S(bx, ry + 3, "#7a3010");
            }
            else
            {
                var k = (p - 0.7) / 1.5;
                var r = 7 * (1 - (1 - k) * (1 - k));
                var color = k < 0.12 ? "#ffffff" : c;
                for (var i = 0; i < 12; i++)
                {
                    var a = i * PI / 6 + cycle;
                    if (k > 0.75 && (i + F(t * 20)) % 3 == 0) continue;
                    g.S(bx + Cos(a) * r, by + Sin(a) * r + k * 2, color);
                    if (r > 3) g.S(bx + Cos(a) * (r - 2), by + Sin(a) * (r - 2) + k * 2, k < 0.5 ? "#ffb038" : "#6a3010");
                    g.S(bx + Cos(a) * r, 38 - by - Sin(a) * r * 0.5, k < 0.6 ? "#2a2a44" : "#14142a");
                }
            }
            for (var x = 0; x < 24; x += 3) g.R(x, 22 - (x / 3 % 2), 2, 2 + x / 3 % 2, "#000000");
        },
        ["Geometry Wars"] = (g, t) =>
        {
            for (var i = 0; i < 24; i += 6) { g.L(i, 0, i, 23, "#141838"); g.L(0, i, 23, i, "#141838"); }
            g.L(12, 8, 8, 15, "#ffffff"); g.L(12, 8, 16, 15, "#ffffff"); g.L(8, 15, 12, 12, "#ffffff"); g.L(16, 15, 12, 12, "#ffffff");
            for (var i = 0; i < 4; i++)
            {
                var a = t * 1.3 + i * PI / 2;
                double x = 12 + Cos(a) * 9, y = 12 + Sin(a) * 9;
                var c = i % 2 == 1 ? "#33e1ff" : "#ff3df0";
                g.S(x, y - 2, c); g.S(x - 2, y, c); g.S(x + 2, y, c); g.S(x, y + 2, c);
                g.S(x - 1, y - 1, c); g.S(x + 1, y - 1, c); g.S(x - 1, y + 1, c); g.S(x + 1, y + 1, c);
            }
        },
        ["Starfall"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#080d21");
            for (int i = 0; i < 12; i++)
            {
                var x = (i * 13 + 3) % 24; var y = (i * 7 + F(t * (2 + i % 3))) % 24;
                g.S(x, y, "#53678f");
            }
            for (int i = 0; i < 3; i++)
            {
                var k = (t * .7 + i / 3.0) % 1;
                var x = i == 1 ? 18 : 4 + i * 2; var y = 3 + F(k * 18);
                var r = 1 + F(k * 3);
                g.R(x-r, y-r, r*2+1, r*2+1, "#654535");
                g.R(x-r, y-r, r*2, 1, "#c69561");
                g.S(x-r, y, "#9d6e4a");
            }
            g.R(8, 17, 9, 1, "#a9c8e0"); g.R(10, 16, 5, 1, "#d6e8f4");
            g.S(12,15,"#e4edf7");g.S(12,17,"#3a7199");
            g.S(10,18,"#63deff");g.S(14,18,"#63deff");g.S(10,19,"#2689d7");g.S(14,19,"#2689d7");
            g.S(11,12,"#70fff1");g.S(13,10,"#70fff1");
        },
        ["Sunstrike"] = (g, t) =>
        {
            // Sunset over the sea, the horizon rocking as the jet banks, an enemy growing out of the haze.
            var tilt = Sin(t * 1.3) * 0.35;
            for (var y = 0; y < 24; y++)
            for (var x = 0; x < 24; x++)
            {
                var h = 11 + (x - 12) * Tan(tilt);
                var above = h - y;
                var dsun = Sqrt((x - 7) * (x - 7) + (y - (h - 3)) * (y - (h - 3)));
                string c;
                if (above > 0) c = dsun < 3 ? "#ffd27a" : above < 2 ? "#b04e34" : above < 5 ? "#7a2c3e" : "#2a1036";
                else c = ((int)(y * 1.0 + t * 9) % 3 == 0) ? "#1a2a60" : "#0e163c";
                g.S(x, y, c);
            }
            var k = t * 0.8 % 1;
            var ex = 15 + (int)Round(k * 3);
            var ey = 9 - (int)Round(k * 4);
            if (k < 0.5) g.S(ex, ey, "#ff4a3a");
            else { g.R(ex - 1, ey, 3, 1, "#ff4a3a"); g.S(ex, ey - 1, "#ffd25a"); }
            g.R(6, 17, 13, 1, "#bcc2d2"); g.R(9, 16, 7, 1, "#bcc2d2"); g.S(12, 15, "#6ed2ff");
            g.R(8, 18, 9, 1, "#636a80"); g.S(10, 19, F(t * 8) % 2 == 0 ? "#ff9628" : "#ffdc5a"); g.S(14, 19, F(t * 8) % 2 == 0 ? "#ff9628" : "#ffdc5a");
            g.S(11, 13, "#ffe9a0"); g.S(13, 11, "#ffe9a0");
        },
        ["Topple"] = (g, t) =>
        {
            // Night: Ridgeback hugs a tower's corner while the top half, its floor punched out, tips over
            // away from the gorilla and crashes down beside the next tower, then it all stands again.
            g.R(0, 0, 24, 22, "#08040e");
            g.S(4, 2, "#5a5070"); g.S(17, 4, "#5a5070"); g.S(10, 1, "#5a5070");
            g.R(0, 22, 24, 2, "#2a2630");
            void Tower(double x0, double y0, int w, int h, string wall, bool lit)
            {
                for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    g.S(x0 + x, y0 + y, x % 3 == 1 && y % 3 == 1 ? (lit ? "#ffcd6e" : "#16121a") : wall);
            }
            Tower(17, 8, 6, 14, "#46344a", true);
            g.S(18, 7, "#46e6d7"); g.S(19, 7, "#46e6d7");
            var p = t % 3.2;
            Tower(7, 19, 6, 3, "#5c2822", true);
            var a = p < 0.6 ? 0 : Math.Min(1.45, (p - 0.6) * (p - 0.6) * 1.6);
            if (p < 2.6)
            {
                // The top, pivoting on its right corner at (13, 18).
                double c = Math.Cos(a), sn = Math.Sin(a);
                for (var y = 0.0; y < 12; y += 0.5)
                for (var x = 0.0; x < 6; x += 0.5)
                {
                    double lx = x - 6, ly = y - 12;
                    var lit = (int)x % 3 == 1 && (int)y % 3 == 1;
                    g.S(13 + lx * c - ly * sn, 18 + lx * sn + ly * c, lit ? "#ffcd6e" : "#5c2822");
                }
                if (p > 0.3 && p < 0.6) g.S(6 + (F(t * 20) % 2), 18, "#ffe6aa");
            }
            else
            {
                var k = (p - 2.6) / 0.6;
                for (var i = 0; i < 8; i++) g.S(12 + i * 1.3 + k * (i % 3 - 1), 21 - k * 3 * ((i * 7) % 4) + k * k * 4, i % 2 == 0 ? "#78645f" : "#ffbe5a");
            }
            // Ridgeback, hugging the corner (the 10-wide climbing pose, its silver saddle glowing).
            string[] hug = { ".....hh...", "..hhh.hh..", ".#hhh#hh..", ".#SS#hE...", "#SSSS##h..", "#SSSS####.", "#SSS###hh.", ".###.#hh..", ".##..##...", "..##..hh.." };
            for (var y = 0; y < 10; y++)
            for (var x = 0; x < 10; x++)
            {
                var ch = hug[y][x];
                if (ch == '.') continue;
                g.S(x, 12 + y, ch switch { 'h' => "#927064", 'S' => "#d2d6f0", 'E' => "#ff9628", _ => "#543e3a" });
            }
        },
        ["Lifeline"] = (g, t) =>
        {
            // Night: a helicopter hovering over dark hills, its searchlight sweeping the ground, a prisoner's torch blinking.
            g.R(0, 0, 24, 24, "#0a0f26");
            g.S(19, 3, "#c8ccdc"); g.S(20, 3, "#c8ccdc"); g.S(19, 4, "#a0a5be"); g.S(20, 4, "#c8ccdc");
            g.S(4, 2, "#5a5f82"); g.S(13, 5, "#5a5f82");
            var sweep = Sin(t * 1.4) * 0.35;
            var hx = 9;
            for (var y = 9; y < 24; y++)
            for (var x = 0; x < 24; x++)
            {
                var ground = y >= 19 + (int)Round(Sin(x / 3.0) * 1.2);
                var a = Atan2(x - hx, y - 8) - sweep;
                var lit = Abs(a) < 0.32;
                if (ground) g.S(x, y, lit ? (y == 19 + (int)Round(Sin(x / 3.0) * 1.2) ? "#5ab45e" : "#9a7a52") : "#1b1a2a");
                else if (lit) g.S(x, y, "#3a3a46");
            }
            g.S(17, 18 + (int)Round(Sin(17 / 3.0) * 1.2), "#ffffff");
            if (F(t * 3) % 2 == 0) g.S(18, 17 + (int)Round(Sin(17 / 3.0) * 1.2), "#fff08c");
            var spin = F(t * 12) % 2 == 0;
            for (var i = -5; i <= 5; i++) if ((i % 2 == 0) == spin) g.S(hx + i, 4, "#c8cdd8");
            g.S(hx, 5, "#787d8c");
            g.R(hx - 2, 6, 5, 2, "#5abe6e"); g.S(hx + 2, 6, "#96dcff"); g.S(hx + 3, 7, "#96dcff");
            g.R(hx - 6, 6, 4, 1, "#46a05a"); g.S(hx - 6, 5, F(t * 2) % 2 == 0 ? "#ff5a4a" : "#782824");
            g.R(hx - 2, 8, 6, 1, "#82879a");
        },
        ["Counterfire"] = (g, t) =>
        {
            // Two skylines face each other. An amber strike falls on the green city, a green
            // interceptor climbs to meet it, and the burst blooms, flashes and fades.
            for (var y = 0; y < 24; y++) g.R(0, y, 24, 1, y < 12 ? (y < 3 ? "#2a1606" : "#000000") : (y > 20 ? "#0c2b22" : "#000000"));
            int[] hs = { 2, 3, 2, 1, 3, 2 };
            for (var i = 0; i < 6; i++)
            {
                var x = 1 + i * 4;
                for (var k = 0; k < hs[i]; k++) { g.R(x, 22 - k, 3, 1, k == hs[i] - 1 ? "#a8ffbe" : "#1f8a3c"); g.R(x, 1 + k, 3, 1, k == hs[i] - 1 ? "#ffe0a0" : "#8a5a10"); }
            }
            g.R(0, 23, 24, 1, "#0b3417"); g.R(0, 0, 24, 1, "#3f2700");
            for (var x = 0; x < 24; x += 4) { g.S(x, 11, "#2c3226"); g.S(x + 1, 12, "#2c3226"); }
            var k2 = t * 0.6 % 1;
            if (k2 < 0.6)
            {
                var p = k2 / 0.6;
                double sx = 17 - p * 6, sy = 4 + p * 12;
                g.L(17, 4, sx, sy, "#7a4a14");
                g.S(sx, sy, "#ffffff");
                if (p > 0.55)
                {
                    var q = (p - 0.55) / 0.45;
                    g.L(6, 19, 6 + (sx - 6) * q, 19 + (sy + 1.5 - 19) * q, "#2fbf5a");
                    g.S(6 + (sx - 6) * q, 19 + (sy + 1.5 - 19) * q, "#c8ffd6");
                }
            }
            else
            {
                var q = (k2 - 0.6) / 0.4;
                var r = 1 + q * 5;
                g.C(11, 16, r, q < 0.12 ? "#ffffff" : q < 0.5 ? "#ffb030" : "#a02a14");
                if (q < 0.6) g.C(11, 16, r * 0.45, "#ffe9a0");
                g.O(11, 16, (int)Round(r + q * 3), "#3a6a48");
            }
        },
        ["Pacific Wings"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#0b3157");
            for (var k = 0; k < 6; k++)
            {
                var y = (k * 5 + t * 10) % 24;
                g.S(k * 9 % 22, y, "#3f7fb3"); g.S(k * 9 % 22 + 1, y, "#3f7fb3");
            }
            g.R(11, 5, 2, 13, "#c8ced6"); g.R(4, 10, 16, 3, "#9aa4b1"); g.R(9, 16, 6, 2, "#9aa4b1");
            g.S(11 + F(t * 12) % 2, 4, "#ffffff");
            var b = t * 30 % 12;
            g.S(7, 8 - b, "#ffd23f"); g.S(16, 8 - b, "#ffd23f");
        },
        ["Buck Rogers"] = (g, t) =>
        {
            g.R(0, 12, 24, 12, "#1c0a2b");
            for (var i = 0; i < 9; i++) g.S(i * 3 % 23, i * 7 % 10, "#6d6a8a");
            for (var x = -12; x <= 36; x += 8) g.L(12, 12, x, 23, "#5a1fb0");
            for (var k = 0; k < 3; k++)
            {
                var p = (k / 3.0 + t * 0.5) % 1;
                var y = 12 + (int)Round(p * p * 11);
                g.L(0, y, 23, y, "#3a1670");
            }
            var sx = 12 + (int)Round(Sin(t * 1.5) * 5);
            g.R(sx - 3, 19, 7, 2, "#ffd23f"); g.S(sx, 18, "#ffd23f"); g.S(sx, 17 - t * 16 % 6, "#ffffff");
        },
        ["Round 42"] = (g, t) =>
        {
            for (var i = 0; i < 10; i++) g.S(i * 11 % 24, i * 7 % 14, "#4b4870");
            g.C(19, 21, 8, "#1f5f7a"); g.O(19, 21, 8, "#3fa0c0");
            var x = 12 + (int)Round(Sin(t * 2) * 7);
            g.R(x - 2, 5, 5, 2, "#ff6b6b"); g.S(x, 4, "#ffb0b0");
            g.R(5, 15, 3, 3, "#e8f0ff"); g.S(6, 14, "#e8f0ff"); g.S(6, 13 - t * 20 % 8, "#ffd23f");
        },
        ["Blindside"] = (g, t) =>
        {
            // A flashlight beam sweeps a dark corridor. The robot hiding at the back only shows when
            // the beam finds it, but its eyes glow all the time.
            var a = Sin(t * 1.4) * 0.7;
            var beam = PixelCanvas.H("#ffdc5a");
            g.L(0, 23, 7, 14, "#22222b");
            g.L(23, 23, 16, 14, "#22222b");
            for (var y = 3; y < 22; y++)
                for (var x = 0; x < 24; x++)
                {
                    double dx = x - 12, dy = 22 - y, off = Abs(Atan2(dx, dy) - a), d = Sqrt(dx * dx + dy * dy);
                    if (off > 0.34 || d > 21) continue;
                    var k = (1 - d / 21) * (off < 0.2 ? 1 : 0.5);
                    if (((x + y) & 1) == 0 || k > 0.5) g.S(x, y, PixelCanvas.Scale(beam, (float)(0.2 + k * 0.7)));
                }
            if (Abs(Atan2(-5, 13) - a) < 0.32)
            {
                g.R(5, 8, 5, 4, "#ff4fa0");
                g.S(7, 6, "#ff4fa0");
                g.S(7, 7, "#7a2850");
            }
            if (F(t * 2) % 6 != 0)
            {
                g.S(6, 9, "#ffffff");
                g.S(8, 9, "#ffffff");
            }
            g.R(11, 21, 3, 3, "#36d6e7");
            g.S(12, 20, "#ffffff");
        },
        ["Ricochet Tanks"] = (g, t) =>
        {
            g.B(0, 0, 24, 24, "#3a4a5a"); g.R(10, 8, 4, 8, "#3a4a5a");
            g.R(2, 17, 5, 4, "#3cb84a"); g.S(4, 18, "#9cf5b0"); g.L(6, 18, 9, 18, "#9cf5b0");
            g.R(17, 3, 5, 4, "#d0344b"); g.S(19, 4, "#ffb0b0"); g.L(19, 7, 19, 9, "#ffb0b0");
            (double X, double Y)[] path = { (9, 18), (22, 11), (15, 1), (2, 7) };
            var p = t * 0.9 % 1 * (path.Length - 1);
            for (var k = 0; k < 3; k++)
            {
                var q = Max(0, p - k * 0.08);
                int qs = F(q);
                var qf = q - qs;
                var x = path[qs].X + (path[qs + 1].X - path[qs].X) * qf;
                var y = path[qs].Y + (path[qs + 1].Y - path[qs].Y) * qf;
                g.S(x, y, k == 0 ? "#ffd23f" : "#6a5a20");
            }
        },

        // ---- Action
        ["Bomber Man"] = (g, t) =>
        {
            foreach (var (x, y) in new[] { (0, 0), (18, 0), (0, 18), (18, 18) })
            {
                g.R(x, y, 6, 6, "#7a4a2f"); g.L(x, y + 2, x + 5, y + 2, "#4a2a18"); g.L(x + 3, y, x + 3, y + 2, "#4a2a18");
            }
            g.C(11, 13, 5, "#2a2b35"); g.S(9, 11, "#8a8fa0"); g.S(10, 10, "#8a8fa0"); g.L(14, 8, 16, 6, "#c9a27e");
            var f = F(t * 10) % 2;
            g.S(17, 5, f == 1 ? "#ffd23f" : "#ff7a1a"); g.S(18, 4 - f, "#ffd23f"); g.S(16 + f * 2, 3, "#ff7a1a");
        },
        ["Dig Dug"] = (g, t) =>
        {
            g.R(0, 0, 24, 6, "#13305a"); g.R(0, 6, 24, 6, "#9c5b2a"); g.R(0, 12, 24, 6, "#7a4a24"); g.R(0, 18, 24, 6, "#5c351a");
            g.R(1, 12, 22, 3, "#000000"); g.R(10, 6, 3, 7, "#000000"); g.R(15, 15, 3, 6, "#000000");
            var x = 2 + (int)Round((Sin(t * 1.4) + 1) * 7);
            g.R(x, 12, 3, 3, "#e8f0ff"); g.S(x + 1, 11, "#3fa9ff");
            g.C(17, 20, 2 + F(t * 2) % 2, "#ff4b4b"); g.S(16, 19, "#ffffff");
        },
        ["Loosestone"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#8b5631");
            for (var k = 0; k < 14; k++) g.S(k * 7 % 23, k * 11 % 23, "#a56b3d");
            g.R(8, 0, 4, 20, "#150d09"); g.R(8, 16, 12, 4, "#150d09");
            g.R(7, 0, 1, 20, "#5e361d"); g.R(12, 0, 1, 16, "#5e361d"); g.R(12, 15, 8, 1, "#b98250");
            var p = t * 0.8 % 1;
            var y = Min(12, F(p * p * 30) - 4);
            g.R(8, y, 4, 4, "#a39a90"); g.S(9, y + 1, "#e8e2d8"); g.R(10, y + 2, 2, 2, "#6a625a");
            if (y == 12 && p > 0.75) { g.S(7, 16, "#8a7a6c"); g.S(12, 16, "#8a7a6c"); }
            g.R(16, 17, 1, 1, "#ffc21a"); g.R(16, 16, 3, 1, "#ffc21a"); g.S(19, 16, "#fffbd0");
            g.R(16, 17, 3, 1, "#f2b48c"); g.R(15, 18, 4, 1, "#3d6bff"); g.S(16, 19, "#6b4426"); g.S(18, 19, "#6b4426");
            var glint = F(t * 3) % 4 == 0 ? "#ffffff" : "#b8fff0";
            g.S(19, 6, "#b8fff0"); g.R(18, 7, 3, 1, "#3fe0c5"); g.S(18, 7, glint); g.R(18, 8, 3, 1, "#15978a"); g.S(19, 9, "#15978a");
            g.R(2, 10, 3, 3, "#a39a90"); g.S(2, 10, "#e8e2d8");
        },
        ["Fire Brigade"] = (g, t) =>
        {
            g.R(3, 4, 12, 20, "#4d5260");
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 3; c++)
                g.R(5 + c * 3, 6 + r * 4, 2, 2, (r + c + F(t * 6)) % 3 != 0 ? "#ff7a1a" : "#ffd23f");
            g.L(17, 23, 21, 5, "#cfd6df"); g.L(19, 23, 23, 5, "#cfd6df");
            for (var k = 0; k < 4; k++) g.L(17 + k, 23 - k * 5, 19 + k, 23 - k * 5, "#cfd6df");
            for (var k = 0; k < 5; k++)
            {
                var p = (t * 2 + k / 5.0) % 1;
                g.S(20 - p * 8, 6 + p * 4 - Sin(p * 3) * 3, "#5cc8ff");
            }
        },
        ["Root Beer Tapper"] = (g, t) =>
        {
            g.R(0, 18, 24, 6, "#6b3e1f"); g.L(0, 18, 23, 18, "#a8683a");
            g.R(19, 3, 4, 3, "#b8bcc6"); g.R(20, 6, 2, 4, "#b8bcc6");
            var x = 20 - (int)Round(t * 12 % 28);
            g.R(x, 11, 6, 7, "#c47a2c"); g.R(x, 10, 6, 2, "#fff4d6");
            g.S(x + 6, 13, "#e0a060"); g.S(x + 6, 15, "#e0a060"); g.S(x + 7, 14, "#e0a060");
        },
        ["Snake"] = (g, t) =>
        {
            g.C(18, 5, 2, "#ff3b3b"); g.S(18, 2, "#5cd65c");
            for (var i = 0; i < 15; i++)
            {
                var y = 14 + (int)Round(Sin((i - t * 8) / 2.5) * 3);
                g.S(3 + i, y, i % 2 == 1 ? "#36d46b" : "#25a852");
                g.S(3 + i, y + 1, i % 2 == 1 ? "#25a852" : "#1a7a3c");
            }
            var hy = 14 + (int)Round(Sin((14 - t * 8) / 2.5) * 3);
            g.S(18, hy, "#7cff9c"); g.S(18, hy - 1, "#000000");
        },
        ["Hot Pass"] = (g, t) =>
        {
            // A kitchen from above: a teal cook chops greens at a board, a coral cook carries a plate to the glowing hatch, a grill flares.
            for (var y = 0; y < 24; y++) for (var x = 0; x < 24; x++) g.S(x, y, ((x / 3 + y / 3) & 1) == 0 ? "#0c0a08" : "#120e0b");
            g.R(0, 0, 24, 3, "#2a1c12"); g.R(0, 21, 24, 3, "#2a1c12"); g.R(0, 0, 3, 24, "#2a1c12");
            var pulse = F(t * 3) % 2 == 0;
            g.R(17, 0, 4, 3, pulse ? "#ffc84c" : "#c8901c");
            // Grill on the bottom edge, flames licking up when the sizzle peaks.
            g.R(15, 21, 5, 3, "#1a1010"); g.R(15, 22, 5, 1, "#a02a08"); g.R(16, 21, 2, 1, "#9c5020");
            for (var i = 0; i < 4; i++) { var h = 1 + F(t * 9 + i * 1.7) % 3; for (var k = 0; k < h; k++) g.S(15 + i + (i > 1 ? 1 : 0), 20 - k, k == 0 ? "#ffd060" : "#ff6a10"); }
            // Board with greens, teal cook chopping.
            g.R(0, 9, 3, 4, "#6a5030"); var chop = F(t * 6) % 2 == 0;
            g.S(1, 10, "#7cff5a"); g.S(1, 11, chop ? "#3a8a28" : "#7cff5a");
            g.R(4, 9, 4, 4, "#1e8c84"); g.R(5, 9, 2, 4, "#46ebd2"); g.R(4, 10, 4, 2, "#46ebd2"); g.R(5, 10, 2, 2, "#ffffff");
            if (chop) { g.S(3, 9, "#ffffff"); g.S(2, 8, "#a0ff80"); }
            // Coral cook walking to the hatch with a finished salad.
            var p = t % 2.0 / 2.0; var cy = 15 - (int)(p * 9);
            g.R(15, cy, 4, 4, "#a04a2a"); g.R(16, cy, 2, 4, "#ff8a5c"); g.R(15, cy + 1, 4, 2, "#ff8a5c"); g.R(16, cy + 1, 2, 2, "#ffffff");
            g.R(16, cy - 4, 4, 3, "#8c8c96"); g.S(17, cy - 3, "#ff4a30"); g.S(18, cy - 3, "#7cff5a");
            // Ticket rail tick: one ticket with its two parts and a draining bar.
            g.R(5, 3, 8, 5, "#2a2214"); g.R(6, 4, 2, 2, "#ff4a30"); g.R(9, 4, 2, 2, "#7cff5a"); g.R(6, 6, 6 - F(t * 2) % 6, 1, F(t * 2) % 6 > 3 ? "#ff3020" : "#50e050");
        },
        ["Delvebound"] = (g, t) =>
        {
            // Two heroes in a torch-lit cellar: teal swings at a gnawer, coral shoots, the Kinlight braid between them, a loot beam rising.
            for (var y = 0; y < 24; y++) for (var x = 0; x < 24; x++) if ((x + (y / 4 % 2) * 2) % 5 == 0 || y % 4 == 0) g.S(x, y, "#141016");
            g.R(0, 0, 24, 4, "#120c0c"); g.R(0, 4, 24, 2, "#5a3c2c"); g.R(0, 4, 24, 1, "#7a5a44");
            var fl = F(t * 8) % 2;
            g.S(5, 3 - fl, "#ffd060"); g.S(5, 4, "#ff7020"); g.S(18, 3 - (1 - fl), "#ffd060"); g.S(18, 4, "#ff7020");
            var p = t % 2.4;
            // Loot beam, epic purple, over a dropped gem.
            for (var j = 0; j < 7; j++) g.S(20, 18 - j, j < 3 ? "#c864ff" : j < 5 ? "#7a3aa0" : "#40204e");
            g.S(20, 19, "#ffffff");
            // Teal hero with a sword arc.
            g.R(6, 13, 3, 2, "#8cffeb"); g.R(6, 15, 3, 3, "#1e8c84"); g.S(6, 18, "#3c2a22"); g.S(8, 18, "#3c2a22");
            var swing = F(t * 3) % 2 == 0;
            if (swing) { g.S(10, 13, "#ffffff"); g.S(11, 14, "#e0f8ff"); g.S(11, 16, "#80e0d0"); } else g.L(9, 15, 11, 13, "#c0c8d4");
            // Gnawer, red eyes, flinching on the hit.
            var gx = swing ? 13 : 12;
            g.R(gx, 15, 3, 2, "#6c5080"); g.S(gx + 2, 15, "#ff2010");
            // Coral hero far side, arrows flying.
            g.R(15, 7, 3, 2, "#ffc090"); g.R(15, 9, 3, 3, "#d8603a"); g.S(15, 12, "#3c2a22"); g.S(17, 12, "#3c2a22");
            var a = p % 0.8 / 0.8;
            g.S(16 - a * 3, 12 + a * 4, "#ffffff");
            // The Kinlight braid between them.
            for (var k = 1; k < 7; k++) { var w = Sin(k * 1.1 - t * 6) > 0; g.S(8 + k * 1.1, 14 - k * 0.6, w ? "#46ebd2" : "#ff8454"); }
            // Health bar along the bottom.
            g.R(1, 22, 9, 1, "#d82820"); g.R(10, 22, 3, 1, "#3a0a08");
        },
        ["Emberhold"] = (g, t) =>
        {
            // A hammer-and-shield hero swings at a club fighter on a road at night, a roof burning behind, embers rising.
            for (var y = 0; y < 14; y++) g.R(0, y, 24, 1, y < 7 ? "#0a0814" : "#24101a");
            g.R(14, 8, 8, 6, "#2a1a16"); g.L(13, 8, 18, 3, "#3a2218"); g.L(18, 3, 22, 8, "#3a2218");
            for (var x = 14; x < 22; x++) if (F(t * 8 + x * 3) % 3 != 0) g.S(x, 7 - Abs(x - 18) / 2 - F(t * 6 + x) % 2, x % 2 == 0 ? "#ff8a20" : "#ffc040");
            g.R(0, 14, 24, 10, "#1e1e28"); g.R(0, 14, 24, 1, "#2c2834");
            for (var i = 0; i < 4; i++) { var k = (t * 0.6 + i * 0.25) % 1; g.S(3 + i * 6 + Sin(t * 3 + i) * 1.5, 13 - k * 12, "#ff9a30"); }
            var swing = F(t * 2.5) % 2 == 1;
            // Hero: grey helm, green tunic, round shield behind.
            g.R(4, 15, 2, 4, "#966028"); g.R(6, 12, 3, 2, "#8c96a5"); g.S(7, 14, "#dca078"); g.R(6, 15, 3, 4, "#287848"); g.R(6, 19, 1, 3, "#5a3c28"); g.R(8, 19, 1, 3, "#5a3c28");
            if (swing) { g.L(9, 16, 12, 16, "#6e4623"); g.R(12, 15, 2, 3, "#aab4c0"); g.S(14, 15, "#ffffff"); }
            else { g.L(9, 16, 10, 12, "#6e4623"); g.R(9, 10, 3, 2, "#aab4c0"); }
            // Club fighter, flinching when struck.
            var fx = swing ? 17 : 16;
            g.R(fx, 12, 3, 2, "#783c28"); g.S(fx, 14, "#ff5014"); g.R(fx, 15, 3, 4, "#6e4632"); g.R(fx, 19, 1, 3, "#463228"); g.R(fx + 2, 19, 1, 3, "#463228");
            g.L(fx + 3, 16, fx + 4, 13, "#5a371e");
            // Ember meter.
            for (var i = 0; i < 4; i++) g.R(1 + i * 3, 22, 2, 1, i < 1 + F(t) % 4 ? "#ff7a22" : "#3c1808");
        },
        ["Threadlight"] = (g, t) =>
        {
            // Dim stone walls, a coral thread paying out along the halls, the lamp at its end, an ember waiting.
            const string w = "#1f4a43";
            g.B(0, 0, 24, 24, w); g.L(0, 8, 15, 8, w); g.L(8, 8, 8, 15, w); g.L(16, 16, 23, 16, w);
            g.L(4, 16, 4, 23, w); g.L(12, 16, 12, 20, w); g.L(16, 0, 16, 8, w);
            (int X, int Y)[] p = { (2, 21), (2, 12), (12, 12), (12, 4), (20, 4), (20, 12), (20, 20), (8, 20) };
            var k = t * 0.5 % (p.Length - 1);
            var i = F(k);
            var f = k - i;
            for (var j = 0; j < i; j++) g.L(p[j].X, p[j].Y, p[j + 1].X, p[j + 1].Y, "#ff4a36");
            double hx = p[i].X + (p[i + 1].X - p[i].X) * f, hy = p[i].Y + (p[i + 1].Y - p[i].Y) * f;
            g.L(p[i].X, p[i].Y, hx, hy, "#ff4a36");
            g.C(hx, hy, 2, "#5a4a2a");
            g.S(hx, hy, "#ffffff"); g.S(hx - 1, hy, "#ffe6a8"); g.S(hx + 1, hy, "#ffe6a8"); g.S(hx, hy - 1, "#ffe6a8"); g.S(hx, hy + 1, "#ffe6a8");
            var tw = F(t * 4) % 3 == 0 ? "#fff0b0" : "#ffae34";
            g.S(9, 20, tw); g.S(9, 19, "#ffae34"); g.S(9, 21, "#ffae34");
            g.S(5, 3, "#ff2a14"); g.S(7, 3, "#ff2a14");
        },
        ["Jaywalker"] = (g, t) =>
        {
            g.R(0, 0, 24, 4, "#1f6b33"); g.R(0, 20, 24, 4, "#1f6b33"); g.R(0, 4, 24, 16, "#26262e");
            for (var x = 0; x < 24; x += 6) g.R((x + F(t * 8)) % 24, 11, 3, 1, "#c8a800");
            double a = t * 14 % 36 - 8, b = 24 - t * 10 % 36 + 4;
            g.R(a, 6, 6, 3, "#ff4b6e"); g.R(a + 4, 6, 2, 1, "#ffd0d8");
            g.R(b, 15, 6, 3, "#4bc0ff"); g.R(b, 15, 2, 1, "#d0f0ff");
            var py = 21 - (int)Round((Sin(t * 1.2) + 1) * 1.5);
            g.R(11, py, 2, 2, "#ffd23f"); g.S(11, py - 1, "#ffe8a0");
        },
        ["Pac-Man"] = (g, t) =>
        {
            const string w = "#2f4bff";
            g.B(0, 6, 24, 13, w); g.L(0, 9, 7, 9, w); g.L(16, 9, 23, 9, w); g.L(0, 15, 7, 15, w); g.L(16, 15, 23, 15, w);
            var x = 2 + t * 8 % 22;
            for (var d = 3; d < 23; d += 3) if (d > x + 2) g.S(d, 12, "#ffd8a8");
            var open = F(t * 8) % 2 == 0;
            for (var y = -3; y <= 3; y++)
            for (var dx = -3; dx <= 3; dx++)
                if (dx * dx + y * y <= 10 && !(open && dx > 0 && Abs(y) <= dx * 0.8))
                    g.S(x + dx, 12 + y, "#ffd23f");
            var gy = 2 + (int)Round(Sin(t * 3));
            g.R(17, gy, 5, 3, "#ff5ca8"); g.S(17, gy + 3, "#ff5ca8"); g.S(19, gy + 3, "#ff5ca8"); g.S(21, gy + 3, "#ff5ca8");
            g.S(18, gy + 1, "#ffffff"); g.S(20, gy + 1, "#ffffff");
        },
        ["Metro Rush"] = (g, t) =>
        {
            g.L(9, 0, 1, 23, "#5a5f6b"); g.L(14, 0, 22, 23, "#5a5f6b");
            for (var k = 0; k < 4; k++)
            {
                var p = (k / 4.0 + t * 0.8) % 1;
                var y = (int)Round(p * p * 23);
                var half = 2.5 + p * 8;
                g.L(11.5 - half, y, 11.5 + half, y, "#3a3020");
            }
            var q = t * 0.6 % 1;
            var w = 4 + (int)Round(q * 14);
            var h = 3 + (int)Round(q * 10);
            var tx = 12 - w / 2;
            var ty = 1 + (int)Round(q * 6);
            g.R(tx, ty, w, h, "#3f8cff"); g.R(tx + 1, ty + 1, w - 2, Max(1, h / 3), "#9fd0ff");
            g.S(tx + 1, ty + h - 1, "#ffd23f"); g.S(tx + w - 2, ty + h - 1, "#ffd23f");
            var jump = (int)Round(Abs(Sin(t * 3)) * 3);
            g.R(17, 18 - jump, 2, 4, "#ff8a2a"); g.S(17, 17 - jump, "#ffd0a0");
        },

        ["Brinkrun"] = (g, t) =>
        {
            // A lit skyline, a catwalk running up to a corner that turns right, and the runner's lamp.
            for (var x = 0; x < 24; x += 4)
            {
                var h = 2 + x * 7 % 5;
                g.R(x, 7 - h, 3, h, "#1a1434");
                if ((F(t * 2) + x) % 3 == 0) g.S(x + 1, 8 - h, "#c08040");
            }
            for (var k = 0; k < 4; k++)
            {
                var p = (k / 4.0 + t * 1.2) % 1;
                var y = 9 + (int)Round(p * p * 14);
                var half = 2.5 + p * p * 8;
                g.L(11.5 - half, y, 11.5 + half, y, "#252a40");
            }
            g.L(1, 23, 8, 9, "#3cdcff"); g.L(22, 23, 15, 11, "#3cdcff");
            g.L(8, 9, 8, 7, "#3cdcff"); g.L(8, 7, 23, 7, "#3cdcff"); g.L(15, 11, 15, 10, "#3cdcff"); g.L(15, 10, 23, 10, "#3cdcff");
            if (F(t * 4) % 2 == 0) { g.L(16, 8, 19, 8, "#ffbe3c"); g.S(18, 9, "#ffbe3c"); g.S(18, 7, "#ffbe3c"); }
            var bob = F(t * 6) % 2;
            g.R(10, 13 + bob, 3, 2, "#28d7be");
            g.R(9, 15 + bob, 5, 4, "#168c82");
            g.R(10, 16 + bob, 3, 2, "#ffa032"); g.S(11, 16 + bob, "#fff0c0");
            g.R(9, 19 + bob, 2, 3 - bob, "#2c3256"); g.R(12, 19 + bob, 2, 2 + bob, "#2c3256");
        },

        // ---- Platform
        ["Spike Rush"] = (g, t) =>
        {
            for (var x = 0; x < 24; x += 4)
            {
                g.S(x + 1, 2, "#ff3d6e"); g.R(x, 0, 3, 2, "#ff3d6e");
                g.S(x + 1, 21, "#ff3d6e"); g.R(x, 22, 3, 2, "#ff3d6e");
            }
            var y = 12 + (int)Round(Sin(t * 4) * 6);
            g.R(10, y - 1, 3, 3, "#e8f0ff"); g.S(11, y - 2, "#ffd23f");
            for (var k = 1; k < 5; k++) g.S(10 - k * 2, 12 + (int)Round(Sin((t - k * 0.06) * 4) * 6), "#6a6680");
        },
        ["Moonboot"] = (g, t) =>
        {
            for (var i = 0; i < 6; i++) g.S(i * 9 % 23, i * 5 % 7, "#4b4870");
            g.R(0, 9, 9, 2, "#6a6680"); g.L(0, 9, 8, 9, "#9a96b0");
            g.R(14, 17, 10, 2, "#6a6680"); g.L(14, 17, 23, 17, "#9a96b0");
            g.R(4, 21, 5, 2, "#8a8fa0"); g.L(5, 20, 7, 18, "#ffd23f"); g.L(7, 18, 5, 16, "#ffd23f");
            var p = t * 0.7 % 1;
            var x = 3 + p * 15;
            var y = 13 - Sin(p * PI) * 11 + p * 2;
            g.R(x, y, 3, 3, "#e8f0ff"); g.S(x + 1, y, "#3fa9ff"); g.R(x, y + 3, 4, 1, "#ff8a2a");
        },
        ["Brinepop"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#061a2a");
            for (var k = 0; k < 4; k++)
            {
                var y = 20 - (t * 5 + k * 6) % 22;
                var x = 14 + k * 3 % 8 + (int)Round(Sin(t * 2 + k) * 1.5);
                g.O(x, y, 1 + k % 2, "#5fd8ff");
            }
            var by = 9 + (int)Round(Sin(t * 1.3) * 2);
            g.O(7, by, 5, "#9fefff"); g.S(5, by - 3, "#ffffff");
            g.R(5, by, 5, 2, "#ff6b4a"); g.S(4, by - 1, "#ff6b4a"); g.S(10, by - 1, "#ff6b4a"); g.S(6, by - 1, "#000000"); g.S(8, by - 1, "#000000");
            g.R(0, 22, 24, 2, "#2a4a3a");
            var hop = (int)Round(Abs(Sin(t * 3)) * 2);
            g.C(17, 19 - hop, 2, "#4ee06e"); g.S(18, 18 - hop, "#ffffff");
        },
        ["Scaffold"] = (g, t) =>
        {
            // Night site: two sloped beams, an orange ladder, a cable spool rolling toward the climber.
            g.R(0, 0, 24, 24, "#0c1020");
            for (var x = 0; x < 24; x++)
            {
                g.S(x, 8 + x / 8, "#8096b0");
                g.S(x, 19 - x / 8, "#8096b0");
            }
            g.R(4, 10, 1, 7, "#ff8c24"); g.R(7, 10, 1, 7, "#ff8c24");
            for (var y = 11; y < 17; y += 2) g.R(5, y, 2, 1, "#ff8c24");
            var sx = 20 - F(t * 5) % 12;
            var sy = 17 - sx / 8;
            g.R(sx - 1, sy - 2, 3, 3, "#b86834"); g.S(sx - 2, sy - 1, "#ffc043"); g.S(sx + 2, sy - 1, "#ffc043");
            g.R(10, 2, 5, 3, "#fad428"); g.S(12, 3, "#1e3e56"); g.R(9, 5, 7, 1, "#282c34");
            g.R(2, 14, 3, 1, "#fad428"); g.S(3, 15, "#e8aa78"); g.R(2, 16, 3, 1, "#ff7014"); g.S(2, 17, "#344a80"); g.S(4, 17, "#344a80");
        },
        ["Skyspring"] = (g, t) =>
        {
            // Dusk sky scrolling down past Pip, who bounces from ledge to ledge.
            for (var y = 0; y < 24; y++) g.R(0, y, 24, 1, y < 8 ? "#241e48" : y < 16 ? "#1c4a80" : "#2c5c8a");
            var scroll = t * 6 % 24;
            for (var k = 0; k < 3; k++)
            {
                var y = (int)(k * 8 + scroll) % 24;
                var x = k * 7 % 15 + 2;
                g.R(x, y, 7, 1, k == 1 ? "#9fdcff" : "#7ee36d");
                g.R(x, y + 1, 7, 1, k == 1 ? "#3a78c9" : "#3e9e45");
            }
            g.S(5, 3, "#fff6a0"); g.S(19, 6, "#ffffff");
            var hop = Abs(Sin(t * 3.2));
            var py = 15 - (int)Round(hop * 9);
            g.R(10, py, 4, 3, "#ff7aa2"); g.S(12, py + 1, "#ffffff"); g.S(13, py + 1, "#1a1030");
            g.R(11, py + 3, 2, 1, "#c9d1dc");
        },
        ["Rivetrun"] = (g, t) =>
        {
            // Nib the otter sprints across scrolling scrap at dusk, Overdrive trail behind, a rivet flying ahead.
            for (var y = 0; y < 24; y++) g.R(0, y, 24, 1, y < 10 ? "#1a0f22" : y < 17 ? "#2a1420" : "#3a1c16");
            g.C(17, 11, 3, "#5a2814");
            var scroll = F(t * 14) % 8;
            for (var x = 0; x < 24; x++)
            {
                var h = 3 + (x + scroll) % 8 / 3;
                g.R(x, 20 - h, 1, h, "#2e2026");
            }
            g.R(0, 20, 24, 4, "#3a3640"); g.L(0, 20, 23, 20, "#77707e");
            for (var x = -scroll; x < 24; x += 8) g.S(x + 3, 22, "#56505e");
            var bob = F(t * 8) % 2;
            for (var k = 1; k <= 3; k++) g.R(8 - k * 3, 14 + bob, 2, 4, k == 1 ? "#a8520e" : k == 2 ? "#6a340a" : "#3a1c08");
            g.R(8, 14 + bob, 4, 4, "#96603a"); g.R(9, 12 + bob, 3, 2, "#96603a");
            g.S(11, 13 + bob, "#3cd2dc"); g.S(12, 13 + bob, "#3cd2dc"); g.S(11, 15 + bob, "#ebcd96");
            g.R(12, 16 + bob, 2, 1, "#afafbe"); g.S(7, 17 + bob, "#5a371c");
            g.S(9, 18 + bob, "#5a371c"); g.S(11, 18 + bob, "#5a371c");
            var sx = 14 + F(t * 30) % 10;
            g.S(sx, 16 + bob, "#ffebaa"); g.S(sx - 1, 16 + bob, "#8a7a50");
            g.S(20, 6, "#e6b93c"); g.S(4, 4, "#e6b93c");
        },
        ["Lanternfall"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#0a0812");
            var x = 9 + (int)Round(Sin(t * 0.9) * 4);
            var glow = 7 + F(t * 9) % 2;
            for (var y = 0; y < 24; y++)
            for (var dx = 0; dx < 24; dx++)
            {
                var d = Sqrt((dx - x - 2) * (dx - x - 2) + (y - 13) * (y - 13));
                if (d < glow) g.S(dx, y, d < glow - 3 ? "#3a2a14" : "#22180c");
            }
            g.R(0, 18, 24, 6, "#2a2234"); g.L(0, 18, 23, 18, "#5a4a6a");
            g.R(0, 0, 3, 18, "#2a2234"); g.R(20, 0, 4, 9, "#2a2234"); g.L(20, 9, 23, 9, "#5a4a6a");
            g.R(x, 14, 2, 4, "#7ab0ff"); g.S(x, 13, "#ffd0a0");
            g.S(x + 2, 13, "#ffd23f"); g.S(x + 2, 14, "#ffb03b"); g.S(x + 3, 13, "#ffe8a0");
            for (var k = 0; k < 3; k++)
            {
                var my = 12 - (t * 3 + k * 4) % 10;
                g.S(x + 2 + Round(Sin(t * 2 + k) * 2), my, "#8a6a30");
            }
        },
        ["Cinderdeep"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#0d0a14");
            g.R(0, 0, 24, 3, "#4e4660"); g.R(0, 0, 3, 24, "#5a3c24"); g.R(21, 3, 3, 10, "#5a3c24");
            g.R(0, 20, 24, 4, "#5a3c24"); g.L(3, 20, 23, 20, "#46a43c");
            g.S(17, 2, "#0d0a14"); g.S(18, 2, "#0d0a14");
            for (var k = 0; k < 5; k++) g.S(17 + k % 2, 3 + (t * 14 + k * 3) % 14, "#deba6e");
            g.R(14, 19, 8, 1, "#deba6e"); g.R(15, 18, 6, 1, "#deba6e"); g.R(16, 17, 4, 1, "#c9a45e");
            g.R(3, 18, 6, 2, "#2e70dc"); g.S(3 + F(t * 4) % 6, 18, "#8ab8ff");
            g.L(4, 8, 11, 8, "#92602e");
            for (var k = 0; k < 4; k++) g.S(5 + k * 2, 7 - F(t * 8 + k) % 2, k % 2 == 0 ? "#ffd060" : "#ff7a1f");
            g.S(7, 5 - F(t * 5) % 2, "#5a5262");
            g.S(10, 13, "#9650dc"); g.R(9, 14, 3, 1, "#6e3cb4");
            g.R(9, 15, 3, 1, "#f5cda5"); g.S(11, 15, "#140a1e");
            g.R(9, 16, 3, 2, "#47d7ff"); g.S(9, 18, "#2a8ccd"); g.S(11, 18, "#2a8ccd"); g.S(9, 19, "#47d7ff"); g.S(11, 19, "#47d7ff");
            var bx = 13 + t * 18 % 9;
            g.S(bx, 16, "#fffad7"); g.S(bx - 1, 16, "#ff9a1f");
        },
        ["Donkey Kong"] = (g, t) =>
        {
            for (var k = 0; k < 3; k++)
            {
                var y = 6 + k * 7;
                var up = k % 2 == 1;
                g.L(0, y + (up ? 0 : 2), 23, y + (up ? 2 : 0), "#d0344b");
                g.L(0, y + 1 + (up ? 0 : 2), 23, y + 1 + (up ? 2 : 0), "#8a1f30");
            }
            g.L(18, 8, 18, 13, "#4bc0ff"); g.L(20, 8, 20, 13, "#4bc0ff"); g.S(19, 10, "#4bc0ff");
            var bx = t * 0.45 % 1 * 22;
            g.C(bx + 1, 4 + Round(bx / 23 * 2), 1.5, "#c8793a");
            g.R(4, 17, 2, 3, "#4bc0ff"); g.S(4, 16, "#ffd0a0");
        },
        ["Bubble Bobble"] = (g, t) =>
        {
            for (var k = 0; k < 5; k++)
            {
                var y = 24 - (t * 6 + k * 5) % 28;
                var x = 4 + k * 4 + (int)Round(Sin(t * 2 + k));
                g.O(x, y, 2, "#7fe7ff"); g.S(x - 1, y - 1, "#ffffff");
            }
            g.C(8, 19, 3, "#4ee06e"); g.S(9, 18, "#ffffff"); g.S(10, 18, "#000000");
            g.S(5, 17, "#9cf5b0"); g.S(6, 16, "#9cf5b0"); g.R(0, 23, 24, 1, "#3a6b4a");
        },
        ["Geometry Dash"] = (g, t) =>
        {
            g.R(0, 19, 24, 5, "#1f2a6b"); g.L(0, 19, 23, 19, "#5cc8ff");
            for (var k = 0; k < 2; k++)
            {
                var x = (int)Round(((k * 12 - t * 14) % 24 + 24) % 24);
                g.S(x + 1, 16, "#e8f0ff"); g.R(x, 17, 3, 1, "#e8f0ff"); g.R(x - 1, 18, 5, 1, "#e8f0ff");
            }
            var y = (int)Round(15 - Abs(Sin(t * 3.5)) * 7);
            g.R(5, y, 4, 4, "#ffd23f"); g.R(6, y + 1, 2, 2, "#ff7a1a");
        },

        // ---- Bat & ball
        ["Breakout"] = (g, t) =>
        {
            string[] cs = { "#ff4d7d", "#ffb03b", "#22d3a6", "#3fa9ff" };
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                if (!(r == 3 && c == 1)) g.R(c * 6, 2 + r * 3, 5, 2, cs[r]);
            int bx = 12 + (int)Round(Sin(t * 2.3) * 9), by = 17 + (int)Round(Cos(t * 3.1) * 3);
            g.S(bx, by, "#ffffff"); g.R(bx - 3, 22, 7, 1, "#e8f0ff");
        },
        ["Pulse Pong"] = (g, t) =>
        {
            for (var y = 0; y < 24; y += 3) g.S(12, y, "#2f6b5f");
            int bx = 12 + (int)Round(Sin(t * 2) * 8), by = 12 + (int)Round(Sin(t * 3.3) * 8);
            g.R(2, by - 3 + (int)Round(Sin(t * 2.2)), 1, 6, "#22d3a6"); g.R(21, by - 3, 1, 6, "#22d3a6");
            g.O(bx, by, (int)Round(t * 6 % 4) + 1, "#1b7d66"); g.S(bx, by, "#ffffff");
        },
        ["Rallyquake"] = (g, t) =>
        {
            var shake = F(t * 14) % 2 == 0 && F(t * 1.5) % 2 == 0 ? 1 : 0;
            g.OffsetX += shake;
            g.L(2, 12, 7, 9, "#7a4a24"); g.L(7, 9, 10, 13, "#7a4a24"); g.L(10, 13, 16, 8, "#7a4a24"); g.L(16, 8, 21, 12, "#7a4a24");
            g.L(10, 13, 11, 19, "#5c351a"); g.L(16, 8, 15, 3, "#5c351a");
            g.R(10, 1, 5, 1, "#ff8a2a"); g.R(9, 22, 6, 1, "#ff8a2a");
            g.OffsetX -= shake;
            int bx = 12 + (int)Round(Sin(t * 2.4) * 8), by = 12 + (int)Round(Cos(t * 1.7) * 9);
            g.S(bx, by, "#ffffff");
            if (F(t * 4) % 3 == 0) { g.S(bx - 1, by, "#ffb03b"); g.S(bx + 1, by, "#ffb03b"); g.S(bx, by - 1, "#ffb03b"); g.S(bx, by + 1, "#ffb03b"); }
        },
        ["Stormhold"] = (g, t) =>
        {
            // Rain over slate, two storm cells that arc lightning, flippers and a steel ball.
            g.R(0, 0, 24, 24, "#0d151c");
            for (var i = 0; i < 6; i++)
            {
                var y = (F(t * 18) + i * 7) % 24;
                g.S(((i * 5 + 3 - F(t * 4)) % 24 + 24) % 24, y, "#3b5670");
            }
            foreach (var (cx, cy) in new[] { (6, 7), (17, 7) })
            {
                g.R(cx - 2, cy - 1, 5, 3, "#22324a"); g.R(cx - 1, cy - 2, 3, 5, "#22324a");
                g.S(cx, cy, "#5f8ef0"); g.S(cx - 1, cy - 1, "#a9cdff");
            }
            if (F(t * 2.5) % 3 == 0)
            {
                g.L(8, 7, 11, 5, "#f2fdff"); g.L(11, 5, 12, 9, "#f2fdff"); g.L(12, 9, 15, 7, "#f2fdff");
                g.S(11, 4, "#7864ff"); g.S(12, 10, "#7864ff");
            }
            var flip = Sin(t * 3.1) > 0.55 ? 2 : 0;
            g.L(3, 19, 9, 21, "#2fd2ff"); g.L(20, 19, 14, 21 - flip, "#2fd2ff");
            int bx = 12 + (int)Round(Sin(t * 1.9) * 6), by = 15 - (int)Round(Abs(Sin(t * 3.1)) * 5);
            g.R(bx, by, 2, 2, "#c9d3da"); g.S(bx, by, "#ffffff");
        },
        ["Dragon Egg"] = (g, t) =>
        {
            g.L(1, 3, 4, 20, "#6a6680"); g.L(22, 3, 19, 20, "#6a6680");
            g.L(4, 20, 10, 22 - F(t * 2) % 2 * 2, "#e8f0ff"); g.L(19, 20, 13, 22, "#e8f0ff");
            for (var y = -5; y <= 5; y++)
            {
                var w = (int)Round(Sqrt(1 - Pow(y / 5.6, 2)) * 3.6 * (y < 0 ? 0.85 : 1));
                g.R(12 - w, 9 + y, 2 * w + 1, 1, "#f2e6c9");
            }
            g.S(11, 7, "#d94f3d"); g.S(13, 10, "#d94f3d"); g.S(10, 11, "#d94f3d");
            g.S(12 + Round(Sin(t * 2.6) * 6), 17 - Round(Abs(Sin(t * 3)) * 3), "#cfd6df");
        },

        // ---- Drive & fly
        ["Rally-X"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#1a1d24");
            foreach (var (x, y) in new[] { (3, 3), (15, 3), (3, 15), (15, 15) }) g.R(x, y, 6, 6, "#1d6b3a");
            (int X, int Y)[] pts = { (11, 1), (11, 11), (1, 11), (11, 11), (11, 1) };
            var p = t * 0.5 % 4;
            var s = F(p);
            var f = p - s;
            g.R(pts[s].X + (pts[s + 1].X - pts[s].X) * f, pts[s].Y + (pts[s + 1].Y - pts[s].Y) * f, 2, 2, "#4bc0ff");
            g.L(21, 10, 21, 14, "#cccccc"); g.R(22, 10, 2, 2, "#ffd23f");
            g.S(1, 21, "#ff4b4b"); g.S(2, 21, "#ff4b4b");
        },
        ["Kartwheel"] = (g, t) =>
        {
            // A little chase view: sky, hills, the road narrowing to the horizon, kerbs streaming past.
            g.R(0, 0, 24, 8, "#285cc8"); g.R(0, 5, 24, 3, "#8fb8e0");
            for (var x = 0; x < 24; x++) g.L(x, 8 - (int)Round(1.5 + Sin(x * .7 + t * .6) * 1.2), x, 8, "#466080");
            g.R(0, 9, 24, 15, "#2c7a34");
            for (var y = 9; y < 24; y++)
            {
                var half = 1 + (y - 9) * .9;
                var kerb = (F(y * 0.6 + t * 8) % 2 == 0) ? "#d42c28" : "#e4e4e4";
                g.L(12 - half, y, 12 + half, y, "#4a4852");
                g.S(12 - half - 1, y, kerb); g.S(12 + half + 1, y, kerb);
            }
            var sway = (int)Round(Sin(t * 1.3) * 2);
            int kx = 8 + sway, ky = 16;
            g.R(kx + 2, ky, 4, 2, "#a8e8f8"); g.R(kx + 3, ky + 1, 2, 1, "#181822");
            g.R(kx, ky + 2, 8, 3, "#28c4ec"); g.R(kx + 3, ky + 3, 2, 1, "#fafadc");
            g.R(kx - 1, ky + 3, 2, 3, "#343442"); g.R(kx + 7, ky + 3, 2, 3, "#343442");
            g.R(kx + 2, ky + 5, 4, 1, "#ff3c28");
            var spark = F(t * 12) % 3;
            var sc = spark == 0 ? "#ffffff" : spark == 1 ? "#ff6e1e" : "#ffdc28";
            g.S(kx - 2, ky + 5 - spark % 2, sc); g.S(kx + 9, ky + 5 - (spark + 1) % 2, sc);
            g.R(10, 2, 4, 4, F(t * 4) % 2 == 0 ? "#ffd23f" : "#ff8a2a"); g.S(11, 3, "#fff6c8");
        },
        ["Breakaway"] = (g, t) =>
        {
            // A sky highway at sunset running into the distance, neon edges streaming past, the car
            // racing ahead; every couple of seconds a slab of the right lane breaks off and drops.
            for (var y = 0; y < 9; y++) g.L(0, y, 23, y, y < 3 ? "#1a0a34" : y < 6 ? "#4a1650" : "#8a2a5a");
            g.R(9, 6, 6, 2, "#ffb050"); g.R(10, 5, 4, 1, "#ffd27a"); g.L(8, 8, 15, 8, "#ff7a3c");
            g.R(0, 9, 24, 15, "#0c0818");
            var p = t % 2.4;
            for (var y = 9; y < 24; y++)
            {
                var half = 1 + (y - 9) * 0.75;
                var edge = F(y * 0.5 - t * 7) % 2 == 0 ? "#ff3c96" : "#32d2ff";
                g.L(12 - half, y, 12 + half, y, (y & 2) == 0 ? "#3a3450" : "#302b44");
                g.S(12 - half, y, edge); g.S(12 + half, y, edge);
                if ((y + F(t * 9)) % 4 == 0) g.S(12, y, "#9696af");
            }
            // the slab: cracks glow, then it falls away into the dark
            if (p > 0.8)
            {
                var drop = p < 1.3 ? 0 : (p - 1.3) * (p - 1.3) * 14;
                var col = p < 1.3 ? (F(t * 10) % 2 == 0 ? "#e61928" : "#ff7828") : "#a04070";
                for (var y = 16; y < 20; y++)
                {
                    var half = 1 + (y - 9) * 0.75;
                    if (drop > 0) g.L(12 + 1, y, 12 + half - 1, y, "#0c0818");
                    var yy = y + drop;
                    if (yy < 24) g.L(12 + 1, yy, 12 + half, yy, col);
                }
            }
            var sway = (int)Round(Sin(t * 1.5) * 2);
            int cx = 9 + sway, cy = 18;
            g.R(cx + 1, cy, 4, 1, "#8ab0e0");
            g.R(cx, cy + 1, 6, 2, "#ff6e1e");
            g.S(cx, cy + 2, "#ff2838"); g.S(cx + 5, cy + 2, "#ff2838");
            g.R(cx, cy + 3, 2, 1, "#101018"); g.R(cx + 4, cy + 3, 2, 1, "#101018");
        },
        ["Undercut"] = (g, t) =>
        {
            for (var y = 0; y < 4; y++)
            for (var x = 0; x < 8; x++)
                if ((x + y) % 2 == 1) g.S(8 + x, 1 + y, "#e8e8e8");
            for (var k = 0; k < 4; k++)
            {
                var x = 23 - (t * 30 + k * 7) % 24;
                g.L(x, 9 + k * 3, x + 3, 9 + k * 3, "#3a3a48");
            }
            g.R(3, 13, 18, 4, "#ff3b3b"); g.R(11, 11, 4, 2, "#202028"); g.R(19, 12, 3, 2, "#ff3b3b"); g.R(2, 12, 3, 1, "#ff3b3b");
            foreach (var wx in new[] { 7, 17 })
            {
                g.C(wx, 18, 2, "#111111");
                g.S(wx + (F(t * 10) % 2 == 1 ? 1 : -1), 18, "#9aa0aa");
            }
        },
        ["Lunar Lander"] = (g, t) =>
        {
            g.L(0, 20, 5, 16, "#7a8292"); g.L(5, 16, 10, 21, "#7a8292"); g.L(10, 21, 19, 21, "#7a8292"); g.L(19, 21, 23, 14, "#7a8292");
            g.R(12, 21, 7, 1, "#ffd23f");
            for (var i = 0; i < 6; i++) g.S(i * 9 % 23, i * 5 % 9, "#4b4870");
            var y = (int)Round(3 + t * 2.5 % 13);
            g.R(14, y, 5, 4, "#d8dde6"); g.S(15, y + 1, "#3fa9ff"); g.S(13, y + 4, "#d8dde6"); g.S(19, y + 4, "#d8dde6");
            if (F(t * 14) % 2 == 1) { g.S(16, y + 5, "#ff7a1a"); g.S(16, y + 6, "#ffd23f"); }
        },
        ["Flappy Bird"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#123c63");
            var x = 24 - t * 8 % 32;
            g.R(x, 0, 4, 8, "#2f9e3e"); g.R(x - 1, 7, 6, 1, "#3cc84a"); g.R(x, 16, 4, 8, "#2f9e3e"); g.R(x - 1, 15, 6, 1, "#3cc84a");
            var y = 10 + (int)Round(Sin(t * 4) * 2);
            g.R(6, y, 4, 3, "#ffd23f"); g.S(9, y, "#000000"); g.S(10, y + 1, "#ff7a1a"); g.S(6, y + 1 + F(t * 8) % 2, "#fff0a0");
        },
        ["Blitz"] = (g, t) =>
        {
            int[] hs = { 8, 14, 10, 17, 6, 12 };
            for (var i = 0; i < hs.Length; i++)
            {
                var h = hs[i];
                g.R(i * 4, 24 - h, 4, h, "#3f4756");
                for (var y = 24 - h + 2; y < 23; y += 3) g.S(i * 4 + 1 + y % 2, y, (i + y) % 3 != 0 ? "#ffd23f" : "#2a3040");
            }
            var x = (int)Round(t * 9 % 30) - 6;
            g.R(x, 3, 6, 2, "#e0e6ee"); g.S(x, 2, "#e0e6ee"); g.S(x + 5, 5, "#9aa0aa");
            g.S(x + 2, 6 + t * 9 % 14, "#ff7a1a");
        },

        // ---- Puzzle
        ["Tetris"] = (g, t) =>
        {
            void Cell(int x, int y, string c) { g.R(x * 3, y * 3, 3, 3, c); g.S(x * 3, y * 3, "#ffffff"); }
            (int, int, string)[] st =
            {
                (0, 7, "#ff4d7d"), (1, 7, "#ff4d7d"), (2, 7, "#3fa9ff"), (3, 7, "#3fa9ff"), (5, 7, "#ffd23f"), (6, 7, "#ffd23f"),
                (7, 7, "#22d3a6"), (0, 6, "#b77bff"), (1, 6, "#b77bff"), (6, 6, "#22d3a6"), (7, 6, "#22d3a6"), (0, 5, "#b77bff"),
            };
            foreach (var (x, y, c) in st) Cell(x, y, c);
            var fy = F(t * 3 % 6);
            Cell(3, fy, "#ff8a2a"); Cell(4, fy, "#ff8a2a"); Cell(5, fy, "#ff8a2a"); Cell(4, fy + 1, "#ff8a2a");
        },
        ["Stacker"] = (g, t) =>
        {
            int[] ws = { 18, 16, 14, 12 };
            string[] cs = { "#5a2a8a", "#7a3ab0", "#9a4ad0", "#b77bff" };
            for (var i = 0; i < 4; i++) g.R((24 - ws[i]) / 2, 20 - i * 3, ws[i], 2, cs[i]);
            var x = (int)Round(7 + Sin(t * 2.5) * 7);
            g.R(x, 8, 10, 2, "#ff4d7d"); g.S(x, 7, "#ffb0c8");
        },
        ["Mine Sweeper"] = (g, t) =>
        {
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                int x = c * 6, y = r * 6;
                g.R(x, y, 5, 5, "#38405c"); g.L(x, y, x + 3, y, "#707ca4"); g.L(x, y, x, y + 3, "#707ca4");
                g.L(x + 1, y + 4, x + 4, y + 4, "#1a1e2e"); g.L(x + 4, y + 1, x + 4, y + 4, "#1a1e2e");
            }
            // Opened cells: a blue 1 and a green 2 beside a flag, and a mine that flashes.
            g.R(0, 6, 5, 5, "#0e101a"); g.L(2, 6, 2, 10, "#4696ff"); g.S(1, 7, "#4696ff");
            g.R(6, 6, 5, 5, "#0e101a"); g.L(7, 6, 9, 6, "#3cdc5a"); g.L(9, 7, 7, 9, "#3cdc5a"); g.L(7, 10, 9, 10, "#3cdc5a");
            g.L(13, 7, 13, 10, "#e1e1eb"); g.R(14, 7, 2, 2, "#ff3228");
            var lit = F(t * 2) % 2 == 1;
            g.R(12, 12, 5, 5, lit ? "#ff2a1e" : "#6e160e"); g.R(13, 13, 3, 3, "#14141a");
            g.S(14, 12, "#d7d7e1"); g.S(12, 14, "#d7d7e1"); g.S(16, 14, "#d7d7e1"); g.S(14, 16, "#d7d7e1");
        },
        ["Last Orders"] = (g, t) =>
        {
            // The Greasy Moon: Pim the cook holds out a glowing Nova burger to a wobbling, blinking Glorb under the EAT neon.
            g.R(0, 0, 24, 24, "#1a0812");
            g.R(0, 17, 24, 7, "#1c1620");
            for (var x = 0; x < 24; x += 4) g.R(x + (x / 4 % 2) * 2, 17 + (x / 4 % 2), 2, 1, "#2c2630");
            var neon = F(t * 3) % 7 != 0;
            g.L(14, 1, 22, 1, neon ? "#ff4d63" : "#4a1020"); g.L(14, 5, 22, 5, neon ? "#ff4d63" : "#4a1020");
            g.S(15, 3, "#ff4d63"); g.S(18, 3, neon ? "#ff4d63" : "#4a1020"); g.S(21, 3, "#ff4d63");
            // Pim: chef's hat, face, red shirt.
            var bob = F(t * 4) % 2;
            g.R(3, 8 - bob, 4, 1, "#ffffff"); g.R(2, 9 - bob, 6, 2, "#ffffff");
            g.R(3, 11 - bob, 4, 2, "#f2b48a"); g.S(5, 11 - bob, "#2a1a10");
            g.R(2, 13 - bob, 6, 3, "#e8283c"); g.R(3, 14 - bob, 4, 2, "#f4ecdc");
            g.S(3, 16, "#3a4a9a"); g.S(6, 16, "#3a4a9a");
            // The Nova burger, glowing.
            var hot = F(t * 6) % 2 == 0;
            g.R(9, 11, 3, 1, "#e8a040"); g.R(9, 12, 3, 1, hot ? "#ff3020" : "#ff8040"); g.R(9, 13, 3, 1, "#e8a040");
            if (hot) g.S(10, 10, "#ffd23f");
            // The Glorb.
            var wob = Sin(t * 5);
            for (var r = 0; r < 9; r++)
            {
                var half = (int)Round(Sin(r / 9.0 * 3) * 4.5 + 1 + Sin(t * 5 + r * 0.6) * 0.5);
                g.L(18 - half, 8 + r, 18 + half, 8 + r, r == 0 ? "#1f8a3a" : "#3fdc6a");
            }
            var blink = t % 3.2 < 0.15;
            if (blink) { g.L(15, 12, 16, 12, "#111111"); g.L(19, 12, 20, 12, "#111111"); }
            else { g.R(15, 11, 2, 2, "#ffffff"); g.R(19, 11, 2, 2, "#ffffff"); g.S(15, 12, "#111111"); g.S(19, 12, "#111111"); }
            g.L(17, 14, 18 + (wob > 0.3 ? 1 : 0), 14, "#0b3a18");
        },
        ["Tinmarch"] = (g, t) =>
        {
            // Tin walkers marching up a stair to the door; the selected one blinks under its caret.
            g.R(0, 0, 24, 24, "#0b0a14");
            g.R(0, 19, 24, 5, "#6b3f1f"); g.L(0, 19, 23, 19, "#4f9a3a");
            g.R(15, 13, 9, 11, "#7a4a24"); g.L(15, 13, 23, 13, "#4f9a3a");
            for (var i = 0; i < 6; i++) g.S(8 + i, 18 - i, "#e0aa5c");
            g.L(19, 6, 23, 6, "#f0c04c"); g.L(19, 6, 19, 12, "#f0c04c"); g.L(23, 6, 23, 12, "#f0c04c");
            g.R(20, 7, 3, 6, F(t * 4) % 2 == 0 ? "#1f9a55" : "#2fe07a");
            for (var k = 0; k < 3; k++)
            {
                var d = (t * 4 + k * 7) % 21;
                var x = F(d);
                var y = d < 8 ? 18 : d < 14 ? 17 - (x - 8) : 12;
                var blink = k == 0 && F(t * 4) % 2 == 0;
                g.S(x, y, blink ? "#ffffff" : "#2f6bff"); g.S(x, y - 1, blink ? "#ffffff" : "#ff3b30"); g.S(x, y - 2, blink ? "#ffffff" : "#ffcc33");
                g.S(x - 1, y - 1, "#c9a227");
                if (k == 0) { g.S(x, y - 4, "#ffffff"); g.S(x - 1, y - 5, "#ffffff"); g.S(x + 1, y - 5, "#ffffff"); }
            }
        },
        ["Tidecoil"] = (g, t) =>
        {
            // Sea pearls drift along a winding channel toward the Maw; the bell below fires one up.
            g.R(0, 0, 24, 24, "#03191d");
            string[] cs = { "#ff2a24", "#ffc400", "#1eff50", "#14c8ff", "#ff32c8" };
            g.O(6, 14, 2, Sin(t * 5) > 0 ? "#ff5a3c" : "#28c8b4");
            const double top = 4, row = 14, r = 5, arc = PI * r;
            var offset = t * 2 % 30 + 18;
            for (var k = F((offset - 50) / 3); k <= F(offset / 3); k++)
            {
                var s = offset - k * 3;
                if (s < 0 || s > 20 + arc + 11) continue;
                double x, y;
                if (s < 20) { x = s; y = top; }
                else if (s < 20 + arc) { var a = (s - 20) / r - PI / 2; x = 20 + r * Cos(a); y = top + r + r * Sin(a); }
                else { x = 20 - (s - 20 - arc); y = row; }
                g.C(x, y, 1, cs[((k * 7 + 3) % 5 + 5) % 5]);
            }
            g.R(10, 22, 5, 1, "#28787f"); g.R(11, 21, 3, 1, "#5ac8c8");
            var shot = t * 18 % 8;
            g.S(12, 19 - shot, cs[F(t * 18 / 8) % 5]);
        },
        ["Gear Works"] = (g, t) =>
        {
            // Three genuinely counter-rotating cog silhouettes with brushed brass and a cyan
            // machine hub. Their pitch-radius sum is the centre distance.
            for (var y = 2; y < 24; y += 4)
            for (var x = 2; x < 24; x += 4) g.S(x, y, "#26383b");
            void Cog(int cx, int cy, int r, double angle, bool steel)
            {
                for (var y = -r-1; y <= r+1; y++)
                for (var x = -r-1; x <= r+1; x++)
                {
                    var d = Sqrt(x*x+y*y);
                    var a = Atan2(y,x);
                    var outer = r + (Cos((a-angle) * r * 2) > .1 ? .8 : -.6);
                    if (d > outer) continue;
                    var color = d < 1.4 ? "#16252b" :
                        steel ? (x+y < 0 ? "#b3f5e1" : "#2a8d94") :
                        x+y < 0 ? "#ffd28b" : "#a75a24";
                    if (d > 1.5 && d < r-1 && Cos((a-angle)*3) < -.4) color = "#2d352f";
                    g.S(cx+x,cy+y,color);
                }
                g.S(cx,cy,steel?"#75ffc7":"#fff3c9");
            }
            Cog(7,12,5,t*2,false);
            Cog(16,12,4,-t*2.5,false);
            Cog(16,5,3,t*(10.0/3),true);
            g.S(12,12,"#fff1bb");
            if ((int)(t*7)%3==0) g.S(16,8,"#a2ffdc");
        },
        ["Laser Lab"] = (g, t) =>
        {
            // A red and a green laser meet in a half-silvered splitter and leave as one yellow beam
            // into a yellow target, while a keep-dark sensor waits beside the path.
            for (var y = 2; y < 24; y += 4)
            for (var x = 2; x < 24; x += 4) g.S(x, y, "#16242e");
            g.R(0, 10, 3, 3, "#3a4250"); g.S(1, 11, "#ff3020");
            g.R(10, 21, 3, 3, "#3a4250"); g.S(11, 22, "#30ff50");
            g.L(3, 11, 10, 11, "#ff3020"); g.L(3, 10, 10, 10, "#4a1410"); g.L(3, 12, 10, 12, "#4a1410");
            g.L(11, 20, 11, 12, "#30ff50"); g.L(10, 20, 10, 13, "#0f4a18"); g.L(12, 20, 12, 13, "#0f4a18");
            g.L(12, 11, 19, 11, "#ffe030"); g.L(12, 10, 19, 10, "#4a4010"); g.L(12, 12, 19, 12, "#4a4010");
            g.L(11, 10, 11, 4, "#ffe030");
            for (var i = -3; i <= 3; i++) g.S(11 + i, 11 - i, (i & 1) == 0 ? "#ffc450" : "#6a5020");
            var lit = (int)(t * 2) % 2 == 0;
            g.L(20, 9, 22, 9, "#ffe030"); g.L(20, 13, 22, 13, "#ffe030"); g.L(22, 9, 22, 13, "#ffe030");
            g.R(21, 10, 1, 3, lit ? "#ffffff" : "#ffe030");
            g.L(9, 1, 13, 1, "#ffe030"); g.L(9, 1, 9, 3, "#ffe030"); g.L(13, 1, 13, 3, "#ffe030");
            g.S(19, 18, "#9a9aaa"); g.S(18, 19, "#9a9aaa"); g.S(20, 19, "#9a9aaa"); g.S(19, 20, "#9a9aaa"); g.S(19, 19, "#ff3020");
            var p = (t * 18) % 16;
            if (p < 8) g.S(3 + p, 11, "#ffffff"); else g.S(12 + (p - 8), 11, "#ffffff");
            g.S(11, 20 - (int)((t * 18) % 8), "#ffffff");
        },
        ["Patchbay"] = (g, t) =>
        {
            // A 4x4 board of 6-pixel cells: three wires laid, the yellow one being drawn, current on the red.
            var wires = new (string C, int[] P)[]
            {
                ("#ff2828", new[] { 0, 1, 2, 3, 7 }), ("#2864ff", new[] { 4, 8, 12, 13 }),
                ("#ffd200", new[] { 5, 6, 10, 9 }), ("#1ed246", new[] { 11, 15, 14 }),
            };
            for (var c = 0; c < 16; c++) g.S(c % 4 * 6, c / 4 * 6, "#22222a");
            var grow = F(t * 3 % 8);
            for (var i = 0; i < wires.Length; i++)
            {
                var (col, p) = wires[i];
                var n = i == 2 ? Min(p.Length, 1 + grow) : p.Length;
                for (var j = 1; j < n; j++)
                {
                    int ax = p[j - 1] % 4 * 6 + 2, ay = p[j - 1] / 4 * 6 + 2, bx = p[j] % 4 * 6 + 2, by = p[j] / 4 * 6 + 2;
                    g.R(Min(ax, bx), Min(ay, by), Abs(ax - bx) + 2, Abs(ay - by) + 2, col);
                }
                foreach (var e in new[] { p[0], p[^1] }) g.R(e % 4 * 6 + 1, e / 4 * 6 + 1, 4, 4, col);
            }
            var s = F(t * 8) % 9;
            if (s < 5) g.R(wires[0].P[s] % 4 * 6 + 2, wires[0].P[s] / 4 * 6 + 2, 2, 2, "#ffffff");
        },
        ["Hearthstead"] = (g, t) =>
        {
            // A little two-sided island: grass and a tree on top, then it rolls over to crystals and stars.
            var k = t % 5;
            var roll = k < 2.2 ? 0 : k < 2.7 ? (k - 2.2) * 2 : k < 4.5 ? 1 : 1 - (k - 4.5) * 2;
            var squash = Math.Abs(Math.Cos(roll * Math.PI));
            var under = roll > .5;
            g.R(0, 0, 24, 24, under ? "#150a30" : "#12386e");
            if (under)
                foreach (var (x, y) in new[] { (3, 3), (9, 2), (18, 4), (21, 8), (2, 10), (14, 2), (20, 21), (4, 21) }) g.S(x, y, (int)(t * 3 + x) % 5 == 0 ? "#6a5cb0" : "#d8dcff");
            void Px(int x, int y, string c)
            {
                // y is measured from the middle of the island, up being out of the side that shows.
                var row = 14 - (int)Math.Round(y * squash);
                g.S(x, row, c);
            }
            for (var x = 2; x < 22; x++)
            {
                var deep = 5 - Math.Abs(x - 12) / 3;
                for (var y = -deep; y <= 0; y++)
                    Px(x, y, y == 0 ? under ? (x * 7 % 5 == 0 ? "#6ef5e1" : "#54389a") : x % 3 == 0 ? "#5a9a3c" : "#6eb848"
                        : y > -3 ? under ? "#423c56" : (x + y) % 4 == 0 ? "#86603e" : "#7a563a" : (x * y) % 3 == 0 ? "#80808a" : "#6c6c74");
            }
            if (under)
            {
                for (var y = 1; y < 8; y++)
                for (var x = 5; x < 9; x++) if (x is 6 or 7 || y < 5) Px(x, y, (x + y) % 4 == 0 ? "#d6fffa" : "#46c8dc");
                for (var y = 1; y < 5; y++) Px(16, y, "#c4b4ce");
                for (var x = 13; x < 20; x++) { Px(x, 5, "#e24696"); if (x is > 13 and < 19) Px(x, 6, x % 3 == 0 ? "#ffd6f0" : "#e24696"); }
                return;
            }
            for (var y = 1; y < 5; y++) { Px(6, y, "#6a4f32"); Px(7, y, "#54402a"); }
            for (var y = 4; y < 10; y++)
            for (var x = 3; x < 11; x++)
                if (!((x is 3 or 10) && y is 4 or 9)) Px(x, y, (x * 3 + y * 5) % 4 == 0 ? "#50963c" : "#346e2a");
            for (var y = 1; y < 5; y++)
            for (var x = 14; x < 19; x++)
                Px(x, y, x is 14 or 18 || y == 4 ? "#a03e2e" : y == 3 ? (int)(t * 8) % 2 == 0 ? "#ff8228" : "#ffb040" : "#ffec96");
        },
        ["Night Raid"] = (g, t) =>
        {
            // The hearth in the dark, with eyes closing in from both sides until a swing pops one.
            g.R(0, 0, 24, 24, "#0a0820");
            foreach (var (x, y) in new[] { (2, 2), (7, 4), (13, 1), (19, 3), (22, 7), (4, 8) }) g.S(x, y, (int)(t * 2 + x) % 4 == 0 ? "#4c4880" : "#c8ccf4");
            g.R(0, 19, 24, 5, "#1c3c20");
            for (var x = 0; x < 24; x += 3) g.S(x, 19, "#2c5a2c");
            for (var d = 4; d < 11; d++)
            {
                g.S(12 - d, 19, d < 7 ? "#7a6a2a" : "#3c5226");
                g.S(11 + d, 19, d < 7 ? "#7a6a2a" : "#3c5226");
            }
            g.R(9, 17, 6, 2, "#70625c");
            var f = (int)(t * 8) % 3;
            g.R(10, 13, 4, 4, "#ff8228");
            g.R(11, 11 - f % 2, 2, 4, "#ff8228");
            g.S(10 + f, 12, "#ff5a1e");
            g.R(11, 14, 2, 3, "#ffec96");
            var k = t % 3 / 3;
            foreach (var (from, dir) in new[] { (-5, 1), (23, -1) })
            {
                var x = from + dir * (int)(k * 9);
                if (k > .85 && dir > 0)
                {
                    foreach (var (a, b) in new[] { (0, 0), (5, 1), (1, 5), (5, 6), (3, -1) }) g.S(x + a, 12 + b, "#be78ff");
                    continue;
                }
                var y = 12 + (int)(t * 4 + from) % 2;
                g.R(x + 1, y, 4, 7, "#783cb8");
                g.R(x, y + 1, 6, 5, "#783cb8");
                g.R(x + 1, y + 1, 4, 5, "#140a22");
                g.S(x + 1, y + 2, "#ff465a");
                g.S(x + 4, y + 2, "#ff465a");
            }
        },
        ["Turnover"] = (g, t) =>
        {
            // A braced steel tin tips a quarter turn; the baker drops to the new floor and eats the sweet there.
            var k = t % 3;
            var e = Math.Clamp((k - .6) / .5, 0, 1);
            e = e * e * (3 - 2 * e);
            var a = e * Math.PI / 2;
            double cos = Math.Cos(a), sin = Math.Sin(a), scale = 1 / (cos + sin);
            for (var y = 0; y < 24; y++)
            for (var x = 0; x < 24; x++)
            {
                double dx = (x - 11.5) / scale, dy = (y - 11.5) / scale;
                int u = (int)Math.Floor(dx * cos + dy * sin + 12), v = (int)Math.Floor(-dx * sin + dy * cos + 12);
                if (u is < 0 or > 23 || v is < 0 or > 23) continue;
                var rim = u < 5 || u > 18 || v < 5 || v > 18;
                var shelf = v is >= 5 and < 10 && u is >= 14 and < 19;
                if (!rim && !shelf) { g.S(x, y, "#0a0814"); continue; }
                int i = (u < 12 ? u : 23 - u) % 5, j = (v < 12 ? v : 23 - v) % 5;
                if (shelf) (i, j) = (u - 14, v - 5);
                g.S(x, y, i == 2 && j == 2 ? "#f4f0ff" : i is > 0 and < 4 && j is > 0 and < 4 ? i == j || i + j == 4 ? "#b4aadc" : "#0c0818" : "#4a4270");
            }
            // The baker starts low on the left, rides the turn up the wall, then drops onto the sweet.
            var fall = Math.Clamp((k - 1.15) / .3, 0, 1);
            (int X, int Y) At(double lx, double ly) =>
                ((int)Math.Round(11.5 + (lx * cos - ly * sin) * scale) - 1, (int)Math.Round(11.5 + (lx * sin + ly * cos) * scale) - 1);
            var (sx, sy) = At(5, 5);
            if (fall < 1) g.R(sx, sy, 3, 3, "#ff5890");
            var (px, py) = At(-3.5, 4);
            py += (int)Math.Round(7 * fall * fall);
            g.R(px, py, 3, 1, "#f4f4ff");
            g.R(px, py + 1, 3, 1, "#f0a070");
            g.R(px, py + 2, 3, 1, "#5a78ff");
        },
        ["Shunt"] = (g, t) =>
        {
            // A robot walks a crate onto its lamp: the lamp lights, a chase runs round the walls, then again.
            g.R(0, 0, 24, 24, "#1e2038");
            g.R(2, 2, 20, 20, "#0d0d12");
            var k = F(t * 4) % 16;
            var push = Min(k, 8);
            var lit = k >= 8;
            g.R(15, 9, 6, 6, lit ? "#ffd650" : "#96700f");
            g.R(16, 10, 4, 4, lit ? "#ffd650" : "#0d0d12");
            var cx = 3 + push;
            g.R(cx + 1, 9, 6, 6, lit ? "#fffac8" : "#78390e");
            g.R(cx + 2, 10, 4, 4, lit ? "#e1b43c" : "#b25e1a");
            for (var i = 0; i < 4; i++) g.S(cx + 2 + i, 13 - i, lit ? "#fff0a0" : "#fa9f3c");
            var bx = cx - 5;
            if (bx >= 2)
            {
                g.R(bx, 10, 4, 4, "#3cdcff");
                g.S(bx + 2, 11, "#0a1428");
                g.S(bx + 1, 9, k % 2 == 0 ? "#ff3c28" : "#5a140f");
            }
            if (lit)
            {
                var c = (k - 8) * 9;
                for (var j = 0; j < 3; j++)
                {
                    var p = (c + j * 2) % 80;
                    int x = p < 20 ? p + 2 : p < 40 ? 22 : p < 60 ? 61 - p : 1, y = p < 20 ? 1 : p < 40 ? p - 18 : p < 60 ? 22 : 81 - p;
                    g.S(x, y, j == 0 ? "#ffffff" : "#ffd650");
                }
            }
        },
        ["Ninefold"] = (g, t) =>
        {
            // One 3x3 box of the board: spectrum digits pop in one by one, then a sweep clears it.
            string[] glyphs = { "", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
                "111100111001111", "111100111101111", "111001010010010", "111101111101111", "111101111001111" };
            string[] cols = { "", "#ff3333", "#ff9233", "#ffeb33", "#7eff33", "#33ff99", "#33ebff", "#337eff", "#9233ff", "#ff33d6" };
            int[] order = { 5, 3, 8, 1, 9, 2, 7, 4, 6 };
            g.R(0, 0, 24, 24, "#0b0716");
            for (var k = 0; k < 4; k++)
            {
                var c = k is 0 or 3 ? "#7a52d0" : "#3a2468";
                g.L(1 + k * 7, 1, 1 + k * 7, 22, c);
                g.L(1, 1 + k * 7, 22, 1 + k * 7, c);
            }
            var n = F(t * 3) % 13;
            for (var i = 0; i < 9 && i < n; i++)
            {
                int x = 2 + i % 3 * 7, y = 2 + i / 3 * 7;
                var d = order[i];
                var fresh = i == n - 1 && n <= 9;
                if (fresh) g.R(x, y, 6, 6, "#ffffff");
                var glyph = glyphs[d];
                for (var k = 0; k < 15; k++)
                    if (glyph[k] == '1') g.S(x + 1 + k % 3, y + 1 + k / 3, fresh ? "#20103a" : cols[d]);
            }
            if (n >= 10)
            {
                // The finished box: a white band sweeps across it.
                var band = 2 + (n - 10) * 7;
                g.R(band, 2, 6, 20, "#ffffff");
            }
        },
        ["Master Mind"] = (g, t) =>
        {
            string[] cs = { "#ff4d7d", "#ffd23f", "#3fa9ff", "#22d3a6", "#ff8a2a", "#b77bff" };
            for (var r = 0; r < 4; r++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var hole = r == 3 && F(t * 3) % 4 == c;
                    g.R(2 + c * 4, 2 + r * 5, 3, 3, hole ? "#2a2436" : cs[(r * 3 + c * 5) % 6]);
                }
                g.S(19, 2 + r * 5, r < 3 ? "#ffffff" : "#3a3449");
                g.S(21, 2 + r * 5, r < 2 ? "#ff3b3b" : "#3a3449");
                g.S(19, 4 + r * 5, r < 1 ? "#ffffff" : "#3a3449");
            }
        },
        ["Pairs"] = (g, t) =>
        {
            var up = F(t / 1.2) % 4;
            var cards = new[] { (1, 1), (13, 1), (1, 13), (13, 13) };
            for (var i = 0; i < 4; i++)
            {
                var (x, y) = cards[i];
                if (i == up)
                {
                    g.R(x, y, 10, 10, "#f2f2f2");
                    g.S(x + 5, y + 2, "#ffd23f"); g.R(x + 3, y + 4, 5, 1, "#ffd23f"); g.R(x + 4, y + 5, 3, 2, "#ffd23f");
                    g.S(x + 3, y + 7, "#ffd23f"); g.S(x + 7, y + 7, "#ffd23f");
                }
                else
                {
                    g.R(x, y, 10, 10, "#3b4cca"); g.B(x + 1, y + 1, 8, 8, "#6a7aff");
                }
            }
        },

        ["Echo"] = (g, t) =>
        {
            string[] on = { "#ff2a1a", "#ffd000", "#18e040", "#1a6cff" };
            string[] off = { "#3a0c08", "#3a3000", "#06361a", "#081c40" };
            var lit = new[] { 0, 3, 1, 1, 2, 0 }[F(t * 2.5) % 6];
            for (var i = 0; i < 4; i++)
            {
                int x = i % 2 * 13, y = i / 2 * 13;
                g.R(x, y, 11, 11, i == lit ? on[i] : off[i]);
            }
            g.R(9, 9, 6, 6, "#000000");
        },
        ["Glimpse"] = (g, t) =>
        {
            var showing = F(t / 1.1) % 2 == 0;
            var cells = new[] { 1, 7, 8, 12, 18, 23 };
            for (var c = 0; c < 25; c++)
            {
                var col = showing && cells.Contains(c) ? "#ffc400" : "#141c2c";
                g.R(c % 5 * 5, c / 5 * 5, 4, 4, col);
            }
            var cur = new[] { 6, 7, 12, 13 }[F(t * 3) % 4];
            if (!showing) g.B(cur % 5 * 5, cur / 5 * 5, 4, 4, "#ffffff");
        },

        // ---- Tabletop
        ["Chess"] = (g, t) =>
        {
            ChessBoard(g);
            // Gold king against ice king; the ice king's square flashes red: check.
            if (F(t * 2) % 2 == 1) g.R(12, 0, 12, 12, "#5a1a12");
            ChessPiece(g, ChessKing, 13, 0, "#5ac8ff", flip: true);
            ChessPiece(g, ChessKing, 1, 11, "#ffd696");
        },
        ["Chess Rush"] = (g, t) =>
        {
            ChessBoard(g);
            ChessPiece(g, ChessKnight, 13, 0, "#5ac8ff", flip: true);
            // A gold rook glides across, then waits while its cooldown bar refills.
            var p = t * 0.6 % 1;
            var slide = Min(1, p * 4);
            var x = (int)Round(1 + slide * 11);
            if (slide < 1) g.R(1, 15, x, 8, "#3a2f22");
            ChessPiece(g, ChessRook, x, 11, p < 0.25 ? "#ffd696" : "#6b5a40");
            if (p >= 0.25) g.R(x, 9, (int)Round(10 * Min(1, (p - 0.25) / 0.7)), 1, "#ffd696");
        },
        ["Checkers"] = (g, t) =>
        {
            for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                g.R(x * 3, y * 3, 3, 3, (x + y) % 2 == 1 ? "#4a2f1c" : "#1a120c");
            void Pc(double cx, double cy, string c) { g.C(cx, cy, 1, c); g.S(cx - 1, cy - 1, "#ffffff"); }
            Pc(4, 4, "#e0344b"); Pc(10, 4, "#e0344b"); Pc(16, 10, "#e0344b"); Pc(4, 16, "#8a8fa0"); Pc(10, 22, "#8a8fa0");
            var p = t * 0.7 % 1;
            Pc(4 + p * 12, 16 - p * 12 - Sin(p * PI) * 4, "#8a8fa0");
        },
        ["Morris"] = (g, t) =>
        {
            // Three neon squares; a cyan man slides in to close the top line, which lights up and
            // takes a magenta man.
            const string line = "#1a2050";
            foreach (var k in new[] { 1, 5, 8 })
            {
                var e = 23 - k;
                g.L(k, k, e, k, line); g.L(k, e, e, e, line); g.L(k, k, k, e, line); g.L(e, k, e, e, line);
            }
            g.L(12, 1, 12, 8, line); g.L(12, 15, 12, 22, line); g.L(1, 12, 8, 12, line); g.L(15, 12, 22, 12, line);
            void Man(double x, double y, string c) => g.R(x - 1, y - 1, 3, 3, c);
            var phase = t % 3.0;
            var slide = Min(1, phase / 0.6);
            var milled = phase > 0.6;
            if (milled)
            {
                var glow = phase < 0.9 ? "#ffffff" : "#1e9ad0";
                g.L(1, 1, 22, 1, glow);
            }
            Man(1, 1, "#1ec8ff"); Man(12, 1, "#1ec8ff"); Man(22, 1 + 7 * (1 - slide), "#1ec8ff");
            Man(5, 12, "#1ec8ff"); Man(15, 8, "#1ec8ff");
            Man(8, 8, "#ff32a0"); Man(18, 12, "#ff32a0"); Man(12, 22, "#ff32a0");
            if (phase < 1.2) Man(1, 22, phase > 0.9 && F(t * 20) % 2 == 0 ? "#ffffff" : "#ff32a0");
            else if (phase < 1.6)
                for (var i = 0; i < 5; i++) g.S(1 + (phase - 1.2) * 10 * Cos(i * 1.3), 22 - (phase - 1.2) * 12 * Abs(Sin(i * 1.3)), "#ff32a0");
            if (phase is > 0.9 and < 1.2) g.L(12, 2, 1 + (F(t * 30) % 3), 21, "#bff6ff");
        },
        ["Othello"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#1e6b3a");
            for (var i = 0; i < 24; i += 6) { g.L(i, 0, i, 23, "#12502a"); g.L(0, i, 23, i, "#12502a"); }
            void D(int x, int y, string c) => g.C(x * 6 + 3, y * 6 + 3, 2, c);
            D(1, 1, "#111111"); D(2, 1, "#eeeeee"); D(1, 2, "#eeeeee"); D(2, 2, "#111111"); D(3, 2, "#111111"); D(0, 3, "#eeeeee");
            D(2, 3, F(t * 2) % 2 == 1 ? "#111111" : "#eeeeee");
        },
        ["Connect Four"] = (g, t) =>
        {
            g.R(1, 5, 22, 18, "#2048c8");
            for (var r = 0; r < 5; r++)
            for (var c = 0; c < 7; c++)
                g.C(3 + c * 3, 8 + r * 3, 1, "#08070d");
            foreach (var (c, r, k) in new[] { (0, 4, "#ff3b3b"), (1, 4, "#ffd23f"), (2, 4, "#ff3b3b"), (2, 3, "#ffd23f"), (4, 4, "#ffd23f"), (3, 4, "#ff3b3b"), (3, 3, "#ffd23f") })
                g.C(3 + c * 3, 8 + r * 3, 1, k);
            g.C(12, Min(14, (int)Round(t * 14 % 24) - 2), 1, "#ff3b3b");
        },
        ["Runback"] = (g, t) =>
        {
            // A backgammon board: points from top and bottom, checkers, and a die tumbling in the middle.
            for (var i = 0; i < 6; i++)
            {
                var c = i % 2 == 0 ? "#3a2450" : "#5a2c18";
                g.R(i * 4, 0, 3, 7, c); g.S(i * 4 + 1, 7, c);
                g.R(i * 4, 17, 3, 7, i % 2 == 0 ? "#5a2c18" : "#3a2450"); g.S(i * 4 + 1, 16, i % 2 == 0 ? "#5a2c18" : "#3a2450");
            }
            foreach (var (x, y, c) in new[] { (0, 0, "#d6c8a0"), (0, 3, "#d6c8a0"), (8, 0, "#e13428"), (20, 0, "#e13428"), (20, 3, "#e13428"),
                         (4, 22, "#e13428"), (12, 22, "#d6c8a0"), (12, 19, "#d6c8a0"), (16, 22, "#d6c8a0") })
                g.R(x, y, 3, 2, c);
            var hot = Sin(t * 5) > 0 ? "#ffbe00" : "#a07800";
            g.R(8, 17, 3, 7, hot); g.S(9, 16, hot);
            var b = Abs(Sin(t * 3)) * 3;
            var face = F(t * 6) % 6;
            g.R(9, 9 - b, 6, 6, "#d6c8a0");
            g.S(10 + face % 3 * 2 % 5, 10 - b, "#281408"); g.S(13, 13 - b, "#281408"); g.S(11, 11 - b + face % 2, "#281408");
        },
        ["Crossdeck"] = (g, t) =>
        {
            // Two hands of cards facing each other across a monster: the near card fires, the
            // far one guards, and the monster's red sword blinks at whoever it's about to hit.
            for (var i = 0; i < 3; i++)
            {
                var up = i == 1 && Sin(t * 3) > 0 ? 1 : 0;
                g.R(3 + i * 7, 16 - up, 5, 7, "#2a120a"); g.B(3 + i * 7, 16 - up, 5, 7, i == 1 ? "#ff6a3a" : "#8a3a20");
                g.R(3 + i * 7, 1, 5, 7, "#06241f"); g.B(3 + i * 7, 1, 5, 7, "#1a8f82");
            }
            g.R(12, 18, 1, 1, "#ff3646"); g.S(11, 19, "#ff3646"); g.S(13, 19, "#ff3646");
            g.R(5, 3, 1, 2, "#4f9bff"); g.R(12, 3, 1, 2, "#4f9bff"); g.R(19, 3, 1, 2, "#ffc83a");
            g.R(9, 9, 6, 5, "#46b83a"); g.S(10, 10, "#e8ffe0"); g.S(13, 10, "#e8ffe0"); g.R(10, 12, 4, 1, "#d83030");
            g.S(8, 9, "#1f6a1a"); g.S(15, 9, "#1f6a1a"); g.S(11, 8, "#1f6a1a");
            var k = t * 1.2 % 1;
            if (k < 0.5) g.S(12, 15 - k * 6, "#ffe0a0");
            else if (k < 0.62) g.C(12, 11, 2, "#ffffff");
            if (F(t * 2) % 2 == 0) { g.S(17, 12, "#ff3646"); g.S(18, 11, "#ff3646"); g.S(19, 10, "#ff3646"); }
        },
        ["Boomtown"] = (g, t) =>
        {
            // A ring of lots in district colours, a token hopping round it and cash in the middle.
            string[] cs = { "#aa6028", "#8c6edc", "#ff8010", "#2864ff", "#e62424", "#ffd628", "#38c840", "#dcdeec" };
            (int X, int Y) Sq(int i) => i < 6 ? (20 - i * 4, 20) : i < 12 ? (0, 20 - (i - 6) * 4) : i < 18 ? ((i - 12) * 4, 0) : (20, (i - 18) * 4);
            for (var i = 0; i < 24; i++)
            {
                var (x, y) = Sq(i);
                if (i % 6 == 0) { g.R(x, y, 3, 3, "#5a4a10"); continue; }
                g.R(x, y, 3, 3, cs[(i - 1 - i / 6) / 3 % 8]);
                if (i is 8 or 9 or 10 or 15) g.S(x + 1, y + 1, "#28e0e0");
                if (i is 19 or 20 or 22) g.S(x + 1, y + 1, "#ff4fa6");
            }
            var (tx, ty) = Sq(F(t * 4) % 24);
            g.R(tx, ty, 3, 3, "#ffffff");
            var glow = Sin(t * 4) > 0 ? "#ffc400" : "#c89000";
            g.R(11, 6, 2, 12, glow); g.R(9, 8, 6, 2, glow); g.R(9, 11, 6, 2, glow); g.R(9, 14, 6, 2, glow);
            g.S(9, 10, glow); g.S(14, 13, glow);
        },
        ["Frontline"] = (g, t) =>
        {
            // Two lands split by a ragged front, a column marching across it and the far land flipping.
            for (var y = 0; y < 24; y++)
            {
                var front = 12 + (int)Round(Sin(y * 0.7) * 2 + Sin(y * 0.23) * 2);
                for (var x = 0; x < 24; x++)
                    g.S(x, y, x == front ? "#000000" : x < front ? "#063434" : "#2a0a1c");
                g.S(front - 1, y, "#178a8a"); g.S(front + 1, y, "#8c2a5c");
            }
            g.L(3, 3, 9, 9, "#000000"); g.L(15, 14, 21, 20, "#000000");
            var k = t * 0.8 % 1;
            for (var i = 0; i < 4; i++)
            {
                var p = k - i * 0.08;
                if (p < 0) continue;
                g.S(4 + p * 16, 17 - p * 10, "#28e0e0");
            }
            var taken = F(t * 0.8) % 2 == 1;
            g.R(16, 4, 5, 5, taken ? "#28e0e0" : "#ff4fa6");
            g.S(17, 5, "#ffc400"); g.S(19, 5, "#ffc400"); g.S(18, 4, "#ffc400");
            g.R(3, 16, 5, 5, "#28e0e0");
        },
        ["Fingerboard"] = (g, t) =>
        {
            // The neon board: violet frame, corner pockets, the rack round the magenta queen, a striker flicked in.
            g.R(0, 0, 24, 24, "#0c0a24"); g.B(0, 0, 24, 24, "#46209a");
            foreach (var (px, py) in new[] { (2, 2), (21, 2), (2, 21), (21, 21) }) { g.C(px, py, 2, "#5a28c8"); g.C(px, py, 1, "#000000"); }
            g.O(12, 11, 5, "#5f0c50");
            g.C(12, 11, 1, Sin(t * 5) > 0 ? "#ff28c8" : "#b81c90");
            string[] cs = { "#00e1ff", "#ff7800" };
            for (var i = 0; i < 6; i++) g.C(12 + Cos(i * PI / 3 + PI / 6) * 3.2, 11 + Sin(i * PI / 3 + PI / 6) * 3.2, 0.9, cs[i % 2]);
            var k = t * 0.7 % 1;
            var sy = k < 0.5 ? 20 - k * 10 : 15;
            g.C(12, sy, 1.3, "#96faff"); g.S(12, sy, "#0c0a24");
            if (k < 0.5) g.S(12, sy + 2, "#2a6a80");
            g.L(5, 20, 19, 20, "#004b5f");
        },
        ["Trick Shots"] = (g, t) =>
        {
            // One cyan coin banked into a corner past an orange blocker, with the lime aim line.
            g.R(0, 0, 24, 24, "#0c0a24"); g.B(0, 0, 24, 24, "#46209a");
            g.C(2, 2, 2, "#5a28c8"); g.C(2, 2, 1, "#000000"); g.C(21, 2, 2, "#5a28c8"); g.C(21, 2, 1, "#000000");
            g.C(9, 10, 1.4, "#ff7800");
            var k = t * 0.6 % 1;
            if (k < 0.6)
            {
                for (var i = 0; i < 9; i += 2) g.S(16 - i * 0.5, 19 - i, "#78ff8c");
                g.C(6, 6, 1.4, "#00e1ff");
            }
            else
            {
                var f = (k - 0.6) / 0.4;
                g.C(6 - f * 4, 6 - f * 4, 1.4 * (1 - f * 0.6), "#00e1ff");
                g.O(2, 2, (int)(f * 4), "#00e1ff");
            }
            g.C(16, 20, 1.3, "#96faff");
        },
        ["Tic Tac Toe"] = (g, t) =>
        {
            const string l = "#b9b2cc";
            g.L(9, 2, 9, 21, l); g.L(15, 2, 15, 21, l); g.L(2, 8, 21, 8, l); g.L(2, 15, 21, 15, l);
            void X(int x, int y) { g.L(x, y, x + 4, y + 4, "#ff4b5c"); g.L(x + 4, y, x, y + 4, "#ff4b5c"); }
            X(3, 2); X(10, 10); g.O(18, 4, 2, "#3fa9ff"); g.O(5, 18, 2, "#3fa9ff");
            if (F(t * 2) % 2 == 1) X(17, 16);
        },
        ["Blackjack"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#002c16");
            for (var k = 0; k < 3; k++) Core.Cards.Chips.DrawChip(g, 1, 21 - k * 2, Core.Cards.Chips.Denominations[4].Color);
            Core.Cards.CardArt.Draw(g, 4, 3, new Core.Cards.PlayingCard(1, Core.Cards.Suit.Spades));
            // The king turns over, rests face up, and turns back.
            var p = t * 0.6 % 2;
            var king = new Core.Cards.PlayingCard(13, Core.Cards.Suit.Hearts);
            if (p < 0.4) Core.Cards.CardArt.DrawFlip(g, 12, 8, king, (float)(p / 0.4));
            else if (p < 1.6) Core.Cards.CardArt.Draw(g, 12, 8, king);
            else Core.Cards.CardArt.DrawFlip(g, 12, 8, king, (float)(1 - (p - 1.6) / 0.4));
        },
        ["Dead Man's Dice"] = (g, t) =>
        {
            // By candlelight a cup rattles, comes down, then lifts off a skull and a five.
            g.R(0, 0, 24, 24, "#0a1614");
            g.R(0, 17, 24, 7, "#3a1c10"); g.R(0, 17, 24, 1, "#784222");
            g.R(2, 11, 7, 7, "#8a141c");
            g.R(3, 12, 5, 3, "#e9dfc4"); g.S(4, 13, "#4a0f14"); g.S(6, 13, "#4a0f14"); g.S(4, 15, "#e9dfc4"); g.S(6, 15, "#e9dfc4");
            g.R(11, 11, 7, 7, "#e9dfc4");
            foreach (var (x, y) in new[] { (12, 12), (16, 12), (14, 14), (12, 16), (16, 16) }) g.S(x, y, "#26100c");
            var p = t % 3.2;
            var up = p < 1.3 ? 0 : p < 2.85 ? Min(1, (p - 1.3) / 0.35) : 1 - Min(1, (p - 2.85) / 0.2);
            var dx = p < 1 ? (int)Round(Sin(t * 26)) : 0;
            var dy = -(int)Round(up * 20);
            for (var j = 0; j < 12; j++) g.R(2 - j / 6 + dx, 7 + j + dy, 17 + j / 6 * 2, 1, j is 2 or 3 ? "#d29632" : "#823c1e");
            g.R(21, 12, 2, 6, "#e9dfc4"); g.S(21, 11, "#ffc846"); g.S(21 + F(t * 7) % 2, 10, "#ff6e1e");
        },
        ["Poker"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#001e32");
            Core.Cards.CardArt.Draw(g, 1, 6, new Core.Cards.PlayingCard(1, Core.Cards.Suit.Spades));
            Core.Cards.CardArt.Draw(g, 7, 4, new Core.Cards.PlayingCard(1, Core.Cards.Suit.Hearts));
            // The stack grows, chip by chip, and starts again: all in.
            var n = F(t * 3) % 8;
            for (var k = 0; k < Min(n, 6); k++) Core.Cards.Chips.DrawChip(g, 18, 21 - k * 2, Core.Cards.Chips.Denominations[k % 3 + 1].Color);
            if (n >= 6) g.S(20, 8 - (n - 6), "#ffd23f");
        },
        ["Salvo Rush"] = (g, t) =>
        {
            g.R(0, 0, 24, 24, "#03183c");
            for (var i = 0; i < 24; i += 4) { g.L(i, 0, i, 23, "#020c20"); g.L(0, i, 23, i, "#020c20"); }
            for (var k = 0; k < 6; k++) g.S((k * 7 + t * 3) % 24, (k * 11) % 24, "#1d4f8f");
            // A sunk ship glowing red, and a cruiser with one hit burning.
            g.R(1, 1, 3, 11, "#3a0404"); g.B(0, 0, 5, 13, F(t * 3) % 2 == 0 ? "#ff3a20" : "#c02010");
            g.R(9, 17, 11, 3, "#22222e"); g.R(13, 17, 3, 3, F(t * 8) % 2 == 0 ? "#ff8a00" : "#ffd23c");
            g.S(14, 15 - t * 6 % 3, "#5a5050");
            // A shell drops onto (17, 7): tracer, then a flash and a splash ring.
            var p = t * 0.9 % 1;
            if (p < 0.5)
            {
                var f = p / 0.5;
                g.S(12 + 5 * f, 23 - 16 * f, "#fff4c8"); g.S(12 + 5 * (f - 0.08), 23 - 16 * (f - 0.08), "#ff9a30");
            }
            else
            {
                var r = (p - 0.5) * 10;
                g.O(17, 7, (int)r, p < 0.65 ? "#ffffff" : "#5aa0ff");
                g.S(17, 7, "#d0e4ff");
            }
            g.B(15, 5, 5, 5, "#28e678"); g.S(17, 5, "#03183c"); g.S(17, 9, "#03183c"); g.S(15, 7, "#03183c"); g.S(19, 7, "#03183c");
        },
        ["Overspeed"] = (g, t) =>
        {
            // Red chevrons race behind a centre pile; a card slams on from below, then another from
            // above, each landing with a flash in its player's colour.
            for (var k = 0; k < 6; k++)
            {
                var x = (k * 6 + F(t * 24)) % 30 - 4;
                g.L(x, 4, x + 3, 12, "#3a0008"); g.L(x + 3, 12, x, 20, "#3a0008");
            }
            void Card(double x, double y, string ink, bool court)
            {
                g.R(x, y, 9, 13, court ? "#debe6e" : "#d6d0be"); g.B(x, y, 9, 13, "#78746a");
                g.R(x + 1, y + 1, 3, 1, ink); g.R(x + 1, y + 1, 1, 5, ink); g.R(x + 5, y + 11, 3, 1, ink); g.R(x + 7, y + 7, 1, 5, ink);
            }
            var p = t % 1.6;
            var fromBottom = p < 0.8;
            var k2 = Min(1, (p % 0.8) / 0.25);
            Card(7.5, 5.5, fromBottom ? "#12121e" : "#d61a24", fromBottom);
            if (k2 < 1) Card(7.5 + (fromBottom ? -6 : 6) * (1 - k2), 5.5 + (fromBottom ? 14 : -14) * (1 - k2), fromBottom ? "#d61a24" : "#12121e", !fromBottom);
            else if (p % 0.8 < 0.35) g.B(6.5, 4.5, 11, 15, fromBottom ? "#ff4628" : "#288cff");
            for (var x = 0; x < 24; x++) g.S(x, 23, x < F(p / 1.6 * 24) ? "#e61428" : "#2a0006");
        },
    };

    public static bool Has(string name) => All.ContainsKey(name);

    /// <summary>Draws the game's icon into a cleared 24×24 canvas at time <paramref name="t"/>.</summary>
    public static void Draw(PixelCanvas canvas, string name, double t, System.Drawing.Color shelfColour)
    {
        canvas.Clear();
        canvas.ResetState();
        if (All.TryGetValue(name, out var draw)) draw(canvas, t);
        else Fallback(canvas, name, shelfColour);
        canvas.ResetState();
    }

    public static void Fallback(PixelCanvas canvas, string name, System.Drawing.Color shelfColour)
    {
        canvas.R(0, 0, 24, 24, PixelCanvas.Scale(shelfColour, 0.25f));
        canvas.B(2, 2, 20, 20, PixelCanvas.Scale(shelfColour, 0.6f));
        BigFont.Draw(canvas, 10, 9, shelfColour, name.Length > 0 ? name[..1] : "?");
    }

    // ---- Chess pieces at double size, the same shapes the game draws.
    private static readonly string[] ChessKing = { "..#..", ".###.", "..#..", "#####", ".###.", "#####" };
    private static readonly string[] ChessRook = { "#.#.#", "#####", ".###.", ".###.", ".###.", "#####" };
    private static readonly string[] ChessKnight = { "..##.", ".####", "##.##", "...##", "..###", ".####" };

    private static void ChessBoard(PixelCanvas g)
    {
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
            g.R(x * 3, y * 3, 3, 3, (x + y) % 2 == 0 ? "#2e261c" : "#0c0a0e");
    }

    private static void ChessPiece(PixelCanvas g, string[] rows, int x, int y, string c, bool flip = false)
    {
        for (var j = 0; j < 6; j++)
        for (var i = 0; i < 5; i++)
            if ((flip ? rows[5 - j][4 - i] : rows[j][i]) == '#') g.R(x + i * 2, y + j * 2, 2, 2, c);
    }
}
