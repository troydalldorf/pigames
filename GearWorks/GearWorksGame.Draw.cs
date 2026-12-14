using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace GearWorks;

public sealed partial class GearWorksGame
{
    private readonly LitCanvas lit = new() { BloomThreshold = .66f, BloomStrength = .6f, Exposure = 1f };
    private readonly PanelFrame frame = new();
    private readonly Fireworks fireworks = new(64, 64, new Random(7));
    private static readonly Color Brass = Color.FromArgb(255, 176, 75);
    private static readonly Color Copper = Color.FromArgb(231, 109, 55);
    private static readonly Color Teal = Color.FromArgb(82, 246, 194);
    private static readonly Color Steel = Color.FromArgb(114, 159, 181);
    private static readonly Color RearBlue = Color.FromArgb(70, 160, 235);
    private static readonly Color Pale = Color.FromArgb(204, 219, 226);
    private static readonly Color Dull = Color.FromArgb(104, 122, 130);
    private static readonly Color Ink = Color.FromArgb(5, 10, 15);
    private static readonly Color Danger = Color.FromArgb(255, 76, 35);
    private static readonly Color P1 = Color.FromArgb(149, 255, 206);
    private static readonly Color P2 = Color.FromArgb(255, 209, 94);

    // Metal tints (linear 0..1) for the procedurally shaded cogs.
    private static readonly (float R, float G, float B) BrassMetal = (.90f, .55f, .20f), RearMetal = (.30f, .62f, .92f),
        MotorMetal = (.78f, .80f, .84f), MachineMetal = (.70f, .80f, .80f), IdlerMetal = (.46f, .48f, .52f),
        BellMetal = (.78f, .30f, .26f), HotMetal = (.95f, .31f, .13f), BronzeMetal = (.74f, .36f, .14f),
        DullBrass = (.50f, .42f, .30f), DeepRearMetal = (.18f, .36f, .80f), DullRear = (.30f, .40f, .52f);

    public void Draw(IDisplay display)
    {
        if (Phase == WorkshopPhase.Briefing) DrawBriefing();
        else
        {
            DrawBench();
            DrawHud();
            if (Phase == WorkshopPhase.Build && step - phaseAt < BannerSteps && !bannerDone) DrawBanner();
            if (Phase == WorkshopPhase.Running && PhaseSteps >= CardSteps) DrawRunning();
            if (Phase == WorkshopPhase.Complete) DrawComplete();
        }
        frame.Present(display);
    }

    private void DrawBench()
    {
        var surface = new LitSurface(lit);
        lit.Clear(.02f, .03f, .04f);
        // A dark forged plate with brushed texture and a machined border.
        for (int y = 7; y < 57; y++)
        for (int x = 0; x < 64; x++)
        {
            float n = ((x * 37 + y * 17 + x * y * 3) & 15) * .0010f;
            float brush = ((y * 5 + (x >> 3)) % 7 == 0) ? .006f : 0;
            float edge = x == 0 || x == 63 || y == 7 || y == 56 ? .05f : 0;
            lit.Set(x, y, .020f + n + brush + edge, .027f + n + brush + edge, .032f + n + brush + edge);
        }
        foreach (var o in Level.Obstacles) DrawObstacle(o);
        // Peg sockets: a dark countersink, the pin itself is drawn after the lighting.
        for (int h = 0; h < Level.Holes.Count; h++)
        {
            var (x, y) = Level.Holes[h];
            lit.Set(x + 1, y, .02f, .025f, .03f); lit.Set(x, y + 1, .02f, .025f, .03f);
            lit.Set(x + 1, y + 1, .01f, .012f, .015f);
            lit.Set(x - 1, y, .09f, .11f, .12f); lit.Set(x, y - 1, .09f, .11f, .12f);
        }
        for (int i = 0; i < Level.F; i++) DrawHousing(i);

        foreach (Deck deck in new[] { Deck.Rear, Deck.Front })
        for (int node = 0; node < Level.NodeCount; node++)
        {
            var p = Level.PieceAt(pieces, node);
            int radius = p.Radius(deck);
            if (radius == 0) continue;
            bool driven = !result.Locked && result.Speeds[node] is not null;
            bool locked = result.Locks.Any(l => l.A == node || l.B == node) ||
                node < Level.F && result.RingingBells.Contains(node);
            float angle = angles[node] + (deck == Deck.Rear ? .18f : 0);
            if (locked) angle += .05f * MathF.Sin(step * 1.6f);
            // Placed parts are tinted by the way they turn: neighbours in mesh always turn opposite
            // ways, so a gold gear's partners are bronze, and a still part is a dull grey brass.
            int sign = driven ? Math.Sign(result.Speeds[node]!.Value.N) : 0;
            var metal = node >= Level.F ? (deck == Deck.Front ? (sign > 0 ? BrassMetal : sign < 0 ? BronzeMetal : DullBrass)
                    : (sign > 0 ? RearMetal : sign < 0 ? DeepRearMetal : DullRear)) : Level.Fixtures[node].Kind switch
            {
                FixtureKind.Motor => MotorMetal,
                FixtureKind.Machine => deck == Deck.Rear ? RearMetal : MachineMetal,
                FixtureKind.Bell => BellMetal,
                _ => deck == Deck.Rear ? RearMetal : IdlerMetal,
            };
            if (locked) metal = HotMetal;
            bool fresh = node >= Level.F && editHole == node - Level.F && step - editAt < 8;
            // The rear deck sits lower: it is a touch darker so the front deck reads on top.
            float power = (driven ? 1f : .74f) * (deck == Deck.Rear ? .82f : 1f) * (fresh ? 1.25f : 1f);
            DrawWheel(Level.X[node], Level.Y[node], radius, angle, metal, power, radius * 2);
        }
        for (int node = 0; node < Level.NodeCount; node++)
        {
            var p = Level.PieceAt(pieces, node);
            if (!p.Compound) continue;
            // A compound shaft shows a blue collar for its rear gear even under a bigger front gear.
            int x = Level.X[node], y = Level.Y[node];
            lit.Set(x, y, .82f, .88f, .87f);
            lit.Set(x + 1, y, .13f, .55f, .93f); lit.Set(x - 1, y, .13f, .55f, .93f);
            lit.Set(x, y + 1, .10f, .42f, .77f); lit.Set(x, y - 1, .10f, .42f, .77f);
        }
        for (int i = 0; i < Level.F; i++)
        {
            var f = Level.Fixtures[i];
            if (f.Kind == FixtureKind.Machine) DrawMachine(i);
            else if (f.Kind == FixtureKind.Bell) DrawBell(i);
            else if (f.Kind == FixtureKind.Idler)
            {
                // A fixed idler is bolted down: a steel hex nut on its hub.
                lit.Set(f.X, f.Y, .70f, .72f, .74f);
                lit.Set(f.X - 1, f.Y, .32f, .34f, .36f); lit.Set(f.X + 1, f.Y, .32f, .34f, .36f);
            }
        }
        if (Phase == WorkshopPhase.Build) DrawGhosts();

        // Lighting: warm motor lamps, cool light from running machines, red from locks and bells.
        lit.BeginLight(.66f, .72f, .78f);
        foreach (int m in Level.Motors) lit.Light(Level.X[m], Level.Y[m], 22, .94f, .57f, .22f);
        foreach (int i in result.RunningMachines) lit.Light(Level.X[i], Level.Y[i], 15 + (spin - 1) * 3, .24f, .82f, .57f);
        foreach (var l in result.Locks.Take(3)) { var (x, y) = Contact(l); lit.Light(x, y, 12, 1.2f, .25f, .035f); }
        foreach (int b in result.RingingBells) lit.Light(Level.X[b], Level.Y[b], 14, 1.1f, .2f, .1f);
        if (Phase == WorkshopPhase.Build)
        {
            var (x, y) = Level.Holes[seats[focusedSeat].Cursor];
            lit.Light(x, y, 11, .26f, .42f, .39f);
        }
        lit.ApplyLight();
        foreach (int m in Level.Motors)
        {
            // The motor's hub is a glowing lamp: the only orange light source on the bench.
            lit.Glow(Level.X[m], Level.Y[m], 3.5f, .95f, .48f, .09f, .45f + .15f * Pulse(step * .20f) + (spin - 1) * .08f);
            lit.Set(Level.X[m], Level.Y[m], 1.3f, .75f, .3f);
            lit.Add(Level.X[m] + 1, Level.Y[m], .5f, .25f, .05f); lit.Add(Level.X[m] - 1, Level.Y[m], .5f, .25f, .05f);
            lit.Add(Level.X[m], Level.Y[m] + 1, .5f, .25f, .05f); lit.Add(Level.X[m], Level.Y[m] - 1, .5f, .25f, .05f);
        }
        if (!result.Locked)
            foreach (var mesh in result.Meshes)
            {
                if (result.Speeds[mesh.A] is null) continue;
                var (x, y) = Contact(mesh);
                float k = (.18f + .26f * Pulse(step * .43f * spin + mesh.A)) * (Phase == WorkshopPhase.Running ? 1.4f : 1f);
                lit.Glow(x, y, 2.6f, mesh.Deck == Deck.Front ? 1.0f : .18f, .58f, mesh.Deck == Deck.Front ? .22f : 1f, k);
            }
        foreach (var l in result.Locks.Take(4))
        {
            var (x, y) = Contact(l);
            lit.Glow(x, y, 6, 1.5f, .18f, .015f, .65f + .35f * Pulse(step * .65f));
            lit.Add((int)MathF.Round(x), (int)MathF.Round(y), 1.7f, .40f, .045f);
        }
        if (sweep.Active)
            for (int y = 8; y < 56; y++)
            {
                float f = sweep.Intensity(y) * .05f;
                if (f <= 0) continue;
                for (int x = 1; x < 63; x++) lit.Add(x, y, f, f * .75f, f * .38f);
            }
        foreach (var ring in rings) ring.Draw(surface);
        sparks.Draw(surface);
        lit.Present(frame);
        // Empty pegs are crisp pale pins on the final frame, so bloom never smears them.
        for (int h = 0; h < Level.Holes.Count; h++)
        {
            if (pieces[h] != 0) continue;
            var (x, y) = Level.Holes[h];
            frame.SetPixel(x, y, Color.FromArgb(178, 164, 132));
        }
        DrawLabels();
        if (Phase == WorkshopPhase.Build)
        {
            if (hintHole >= 0 && step - hintAt < 30) CursorMark(hintHole, Teal, true, true);
            CursorMark(seats[0].Cursor, P1, false);
            if (coop) CursorMark(seats[1].Cursor, P2, true);
        }
    }

    private void DrawObstacle(Obstacle o)
    {
        if (o.Bolt)
        {
            // A domed bolt head: lit from the upper left, with a slot.
            for (int dy = -o.W - 1; dy <= o.W + 1; dy++)
            for (int dx = -o.W - 1; dx <= o.W + 1; dx++)
            {
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > o.W + .6f) continue;
                float k = .30f + .22f * MathF.Max(0, -(dx + dy) / (float)(o.W + 1));
                lit.Set(o.X + dx, o.Y + dy, k * .9f, k * .95f, k);
            }
            lit.Set(o.X - 1, o.Y - 1, .75f, .78f, .8f);
            if (o.W >= 2) { lit.Set(o.X - 1, o.Y + 1, .1f, .1f, .12f); lit.Set(o.X + 1, o.Y - 1, .1f, .1f, .12f); }
            return;
        }
        // A riveted steel bar, hatched so it never reads as a gear.
        for (int y = o.Y; y < o.Y + o.H; y++)
        for (int x = o.X; x < o.X + o.W; x++)
        {
            bool rim = x == o.X || y == o.Y;
            bool dark = x == o.X + o.W - 1 || y == o.Y + o.H - 1;
            float k = rim ? .42f : dark ? .14f : ((x + y) % 3 == 0 ? .19f : .27f);
            lit.Set(x, y, k * .95f, k * .9f, k * .85f);
        }
        if (o.W >= o.H) for (int x = o.X + 1; x < o.X + o.W - 1; x += 4) lit.Set(x, o.Y + o.H / 2, .6f, .6f, .58f);
        else for (int y = o.Y + 1; y < o.Y + o.H - 1; y += 4) lit.Set(o.X + o.W / 2, y, .6f, .6f, .58f);
    }

    private void DrawHousing(int i)
    {
        var f = Level.Fixtures[i];
        int r = 2 * Math.Max(f.Front, f.Rear);
        var s = new LitSurface(lit);
        if (f.Kind == FixtureKind.Motor)
        {
            // The motor's mounting plate: four corner bolts just outside its gear.
            int h = r + 1;
            foreach (var (dx, dy) in new[] { (-h, -h), (h, -h), (-h, h), (h, h) })
            {
                lit.Set(f.X + dx, f.Y + dy, .55f, .36f, .2f);
            }
        }
        else if (f.Kind == FixtureKind.Machine)
        {
            bool on = result.RunningMachines.Contains(i);
            Color c = on ? Color.FromArgb(70, 210, 170) : Color.FromArgb(34, 96, 92);
            s.DrawCircle(f.X, f.Y, r + 2, c, Color.FromArgb(12, 30, 32));
        }
        else if (f.Kind == FixtureKind.Bell)
            s.DrawCircle(f.X, f.Y, r + 2, Color.FromArgb(120, 34, 26), Color.FromArgb(34, 12, 12));
    }

    /// <summary>Software-rendered bevelled cog. The tooth phase is the real angular position; teeth
    /// are shaded by a fixed light so the reflection travels as they turn.</summary>
    private void DrawWheel(int cx, int cy, int r, float angle, (float R, float G, float B) metal, float power, int teeth, float alpha = 1)
    {
        int bound = r + 2;
        for (int dy = -bound; dy <= bound; dy++)
        for (int dx = -bound; dx <= bound; dx++)
        {
            float d = MathF.Sqrt(dx * dx + dy * dy), a = MathF.Atan2(dy, dx);
            float tooth = MathF.Cos(teeth * (a - angle));
            float edge = r + (tooth > .18f ? .95f : -.66f);
            float coverage = Math.Clamp(edge - d + .48f, 0, 1);
            if (coverage <= 0) continue;
            float light = .57f + .36f * MathF.Max(0, -.72f * MathF.Cos(a) - .69f * MathF.Sin(a));
            float border = d > r - 1.1f ? .19f + .22f * MathF.Max(0, tooth) : 0;
            float spoke = MathF.Cos((r == 6 ? 5 : 3) * (a - angle));
            float hole = r >= 4 && d > r * .37f && d < r * .73f && spoke < -.16f ? .31f : 1f;
            // A dark groove at the root circle outlines each gear against its meshing neighbours.
            float groove = r >= 4 && d > r - 1.7f && d < r - .7f ? .5f : 1f;
            float k = (light + border) * hole * groove * power;
            if (d < (r >= 4 ? 1.3f : .8f)) k = .21f;
            lit.Mix(cx + dx, cy + dy, metal.R * k, metal.G * k, metal.B * k, coverage * alpha);
            if (alpha >= 1 && d > r - .85f && d < edge + .2f && dx + dy < 0 && tooth > .2f)
                lit.Add(cx + dx, cy + dy, .22f * coverage, .17f * coverage, .10f * coverage);
        }
        if (alpha < 1) return;
        lit.Set(cx, cy, .43f + .3f * (power > .8f ? 1 : 0), .45f + .3f * (power > .8f ? 1 : 0), .42f + .3f * (power > .8f ? 1 : 0));
        if (r >= 4)
            lit.Add(cx + (int)MathF.Round(MathF.Cos(angle) * (r - 1)), cy + (int)MathF.Round(MathF.Sin(angle) * (r - 1)), .5f, .38f, .22f);
    }

    /// <summary>The selected part, faint, on each cursor's empty peg: green where it would fit,
    /// red where it would clash. Its would-be meshes with turning gears glint.</summary>
    private void DrawGhosts()
    {
        for (int p = 0; p < (coop ? 2 : 1); p++)
        {
            var seat = seats[p];
            int h = seat.Cursor;
            if (pieces[h] != 0 || Level.Options.Count == 0) continue;
            var left = Level.Remaining(pieces);
            var piece = Level.Options[seat.Option];
            if (left[piece.Kind] <= 0) continue;
            bool fits = Level.Blocker(pieces, h, piece) == -1;
            var (x, y) = Level.Holes[h];
            float pulse = .42f + .14f * Pulse(step * .25f);
            foreach (Deck deck in new[] { Deck.Rear, Deck.Front })
            {
                int r = piece.Radius(deck);
                if (r == 0) continue;
                var tint = fits ? (deck == Deck.Front ? (.60f, 1f, .50f) : (.30f, .70f, 1f)) : (1f, .25f, .12f);
                DrawWheel(x, y, r, step * .02f, tint, 1, r * 2, pulse);
            }
            if (!fits) continue;
            var copy = (byte[])pieces.Clone(); copy[h] = piece.Code;
            int node = Level.F + h;
            foreach (int k in Level.NearOfHole[h])
            {
                var (a, b, d2) = Level.Near[k];
                int other = a == node ? b : a;
                var o = Level.PieceAt(pieces, other);
                for (int deck = 0; deck < 2; deck++)
                {
                    int ra = piece.Radius((Deck)deck), rb = o.Radius((Deck)deck);
                    if (ra == 0 || rb == 0 || d2 != (ra + rb) * (ra + rb)) continue;
                    float f = ra / (float)(ra + rb);
                    lit.Add((int)MathF.Round(x + (Level.X[other] - x) * f), (int)MathF.Round(y + (Level.Y[other] - y) * f), .5f, .9f, .5f);
                }
            }
        }
    }

    private void DrawMachine(int i)
    {
        var f = Level.Fixtures[i];
        bool on = result.RunningMachines.Contains(i);
        int r = 2 * Math.Max(f.Front, f.Rear);
        float a = angles[i];
        // The target: a lamp orbiting the housing at the wanted speed and direction. When the
        // machine's gear turns at exactly that speed the lamp and the gear's mark move together.
        float target = step * .073f * f.Speed.Value * spin + i;
        int ox = f.X + (int)MathF.Round(MathF.Cos(target) * (r + 2)), oy = f.Y + (int)MathF.Round(MathF.Sin(target) * (r + 2));
        if (on) lit.Add(ox, oy, .3f, 1.1f, .8f);
        else lit.Add(ox, oy, .25f, .55f, .48f);
        if (!on) return;
        var s = new LitSurface(lit);
        // Each running machine has its own motion at the hub.
        if (f.Style == Machine.Piston)
        {
            int px = f.X + (int)MathF.Round(MathF.Cos(a) * Math.Max(1, r - 1));
            int py = f.Y + (int)MathF.Round(MathF.Sin(a) * Math.Max(1, r - 1));
            int end = f.X + (int)MathF.Round(MathF.Cos(a) * 2);
            s.DrawLine(px, py, end, f.Y, Teal);
            s.DrawLine(end, f.Y - 1, end, f.Y + 1, Color.FromArgb(180, 255, 215));
        }
        else if (f.Style == Machine.Dynamo)
        {
            for (int k = 0; k < 2; k++)
            {
                float t = a + k * MathF.PI;
                lit.Add(f.X + (int)MathF.Round(MathF.Cos(t) * Math.Max(1, r - 1)), f.Y + (int)MathF.Round(MathF.Sin(t) * Math.Max(1, r - 1)), .24f, 1.2f, .9f);
            }
            lit.Glow(f.X, f.Y, 3, .2f, .6f, 1f, .25f + .2f * Pulse(step * .9f));
        }
        else
        {
            for (int k = 0; k < 3; k++)
            {
                float t = a + k * MathF.Tau / 3;
                lit.Add(f.X + (int)MathF.Round(MathF.Cos(t) * Math.Max(1, r - 2)), f.Y + (int)MathF.Round(MathF.Sin(t) * Math.Max(1, r - 2)), .3f, .9f, .52f);
            }
        }
    }

    private void DrawBell(int i)
    {
        var f = Level.Fixtures[i];
        bool ringing = result.RingingBells.Contains(i);
        int sway = ringing ? (int)MathF.Round(MathF.Sin(step * 1.3f)) : 0;
        // A small bell dome on the hub.
        float k = ringing ? 1.2f : .7f;
        int x = f.X + sway, y = f.Y;
        lit.Set(x, y - 1, .95f * k, .75f * k, .3f * k);
        lit.Set(x - 1, y, .85f * k, .6f * k, .2f * k); lit.Set(x, y, .95f * k, .75f * k, .3f * k); lit.Set(x + 1, y, .7f * k, .45f * k, .15f * k);
        lit.Set(x, y + 1, .5f * k, .3f * k, .1f * k);
        if (ringing) lit.Glow(f.X, f.Y, 5, 1.2f, .25f, .1f, .5f + .4f * Pulse(step * 1.1f));
    }

    private void DrawLabels()
    {
        for (int i = 0; i < Level.F; i++)
        {
            var f = Level.Fixtures[i];
            int r = 2 * Math.Max(f.Front, f.Rear) + 2;
            if (f.Kind == FixtureKind.Machine)
            {
                bool on = result.RunningMachines.Contains(i);
                var actual = result.Locked ? null : result.Speeds[i];
                bool wrong = actual is Ratio s && s != f.Speed;
                string text = wrong && (step / 24) % 2 == 1 ? actual!.Value.Size : f.Speed.Size;
                Color c = on ? Teal : wrong ? Danger : Pale;
                int lx = f.X + f.LabelDx, ly = f.Y + f.LabelDy;
                frame.Fill(lx - 1, ly - 1, TinyFont.Width(text) + 2, 7, Ink);
                TinyFont.Draw(frame, lx, ly, c, text);
                // Wanted direction, alternating with the actual one in red while it's wrong.
                if (wrong && (step / 24) % 2 == 1) Arrow(f.X, f.Y - r, actual!.Value.N > 0, Danger);
                else Arrow(f.X, f.Y - r, f.Speed.N > 0, on ? Teal : Color.FromArgb(120, 200, 180));
            }
            else if (f.Kind == FixtureKind.Motor)
                Arrow(f.X, f.Y - r - 1, f.Speed.N > 0, Brass);
            else if (f.Kind == FixtureKind.Bell)
            {
                // A "stay still" bar across the top of the housing.
                Color c = result.RingingBells.Contains(i) && (step / 6) % 2 == 0 ? Color.White : Danger;
                for (int dx = -1; dx <= 1; dx++) frame.SetPixel(f.X + dx, f.Y - r, c);
            }
        }
    }

    /// <summary>A small arrow along the top of a housing: pointing right is clockwise.</summary>
    private void Arrow(int x, int y, bool clockwise, Color c)
    {
        int d = clockwise ? 1 : -1;
        for (int i = -2; i <= 1; i++) frame.SetPixel(x + i * d, y, c);
        frame.SetPixel(x + 2 * d, y, c);
        frame.SetPixel(x + d, y - 1, c); frame.SetPixel(x + d, y + 1, c);
    }

    private void CursorMark(int hole, Color color, bool secondary, bool hint = false)
    {
        var (cx, cy) = Level.Holes[hole];
        var p = Piece.FromCode(pieces[hole]);
        if (p.IsEmpty && Level.Options.Count > 0) p = Level.Options[seats[secondary && !hint ? 1 : 0].Option];
        int r = Math.Max(4, p.MaxRadius + 2);
        if ((step / 10) % 3 == 2) color = ColorFx.Dim(color, .6f);
        // Corner brackets (two opposite pairs per seat) stay legible with two cursors on one peg.
        for (int i = 0; i < 3; i++)
        {
            if (!secondary || hint)
            {
                frame.SetPixel(cx - r + i, cy - r, color); frame.SetPixel(cx - r, cy - r + i, color);
                frame.SetPixel(cx + r - i, cy + r, color); frame.SetPixel(cx + r, cy + r - i, color);
            }
            if (secondary || hint)
            {
                frame.SetPixel(cx + r - i, cy - r, color); frame.SetPixel(cx + r, cy - r + i, color);
                frame.SetPixel(cx - r + i, cy + r, color); frame.SetPixel(cx - r, cy + r - i, color);
            }
        }
    }

    private void DrawHud()
    {
        frame.Fill(0, 0, 64, 7, Ink); frame.Fill(0, 57, 64, 7, Ink);
        var l = Level;
        int number = levelIndex - FirstOfHall(l.Hall) + 1;
        TinyFont.Draw(frame, 1, 1, Pale, $"{l.Hall + 1}-{number}");
        string par = $"PAR{l.Par}";
        int used = PartsPlaced;
        TinyFont.Draw(frame, 17, 1, used > l.Par ? Copper : Dull, par);
        var scoreText = score.ToString("00000");
        TinyFont.Draw(frame, 63 - TinyFont.Width(scoreText), 1, Brass, scoreText);
        if (Phase == WorkshopPhase.Build && step - messageAt < 45)
        {
            TinyFont.DrawCentered(frame, 32, 58, messageColor, message);
            return;
        }
        if (Phase == WorkshopPhase.Running) { TinyFont.DrawCentered(frame, 32, 58, Teal, "POWER ONLINE!"); return; }
        DrawTray();
    }

    /// <summary>The tray: every kind of part this workshop has, each with a column of pips for how
    /// many are left. The focused seat's choice sits on a lit pad (P2's too in CO-OP), drawn with the
    /// face it will be fitted: brass is the front deck, blue the rear.</summary>
    private void DrawTray()
    {
        var left = Level.Remaining(pieces);
        var kinds = Enumerable.Range(0, Inventory.Kinds).Where(k => Level.Stock[k] > 0).ToList();
        int Width(int k) => IconWidth(k) + 2 + (Level.Stock[k] > 5 ? 2 : 1) + 1;
        int total = kinds.Sum(Width) - 1, x = 32 - total / 2;
        foreach (int k in kinds)
        {
            int w = IconWidth(k), slot = Width(k) - 1;
            Piece shown = Inventory.Orientations(k).First();
            bool sel1 = Level.Options[seats[0].Option].Kind == k, sel2 = coop && Level.Options[seats[1].Option].Kind == k;
            if (sel1) shown = Level.Options[seats[0].Option];
            else if (sel2) shown = Level.Options[seats[1].Option];
            if (sel1) frame.Fill(x - 1, 57, slot + 1, sel2 ? 4 : 7, Color.FromArgb(18, 70, 48));
            if (sel2) frame.Fill(x - 1, sel1 ? 61 : 57, slot + 1, sel1 ? 3 : 7, Color.FromArgb(80, 62, 14));
            bool any = left[k] > 0;
            DrawIcon(x + w / 2, 60, shown, any ? 1f : .3f);
            for (int n = 0; n < Level.Stock[k]; n++)
            {
                int px = x + w + 1 + n / 5 * 2, py = 62 - n % 5 * 1 - 1;
                frame.SetPixel(px, py, n < left[k] ? Pale : Color.FromArgb(48, 54, 58));
            }
            x += Width(k);
        }
    }

    private static int IconWidth(int kind)
    {
        int s = kind < 3 ? kind + 1 : Inventory.Orientations(kind).Max(p => Math.Max(p.Front, p.Rear));
        return 2 * s + 1;
    }

    private void DrawIcon(int cx, int cy, Piece p, float k)
    {
        void Disk(int size, Color c, bool ring)
        {
            for (int dy = -size; dy <= size; dy++)
            for (int dx = -size; dx <= size; dx++)
            {
                int d = dx * dx + dy * dy;
                if (d > size * size + (size > 1 ? size - 1 : 1)) continue;
                bool edge = d >= (size - 1) * (size - 1) + (size > 1 ? 1 : 0);
                if (ring && !edge) continue;
                bool notch = size >= 2 && d >= size * size - 1 && ((dx + dy) & 1) == 0 && dx != 0 && dy != 0;
                var col = notch ? ColorFx.Dim(c, .45f) : (dx + dy < 0 ? c : ColorFx.Dim(c, .72f));
                frame.SetPixel(cx + dx, cy + dy, ColorFx.Dim(col, k));
            }
        }
        // A compound shows both gears: the smaller one drawn over (or, if it's the rear, as a blue
        // ring inside) the bigger one, so S/M, S/L and M/L can't be confused.
        if (p.Compound && p.Front > p.Rear) { Disk(p.Front, Brass, false); Disk(p.Rear, RearBlue, true); return; }
        if (p.Rear > 0) Disk(p.Rear, RearBlue, false);
        Disk(p.Front, Brass, false);
        frame.SetPixel(cx, cy, ColorFx.Dim(Color.FromArgb(60, 40, 20), k));
    }

    private void DrawBanner()
    {
        int age = step - phaseAt;
        float fade = age < BannerSteps - 12 ? 1 : (BannerSteps - age) / 12f;
        var l = Level;
        int number = levelIndex - FirstOfHall(l.Hall) + 1;
        var lines = Wrap(l.Lesson, 15);
        int h = 21 + 6 * lines.Count, top = 32 - h / 2;
        frame.DrawRectangle(0, top, 64, h, ColorFx.Dim(Brass, fade), Ink);
        TinyFont.DrawCentered(frame, 32, top + 3, ColorFx.Dim(Dull, fade), $"WORKSHOP {l.Hall + 1}-{number}");
        TinyFont.DrawCentered(frame, 32, top + 10, ColorFx.Dim(Pale, fade), l.Name);
        for (int i = 0; i < lines.Count; i++)
            TinyFont.DrawCentered(frame, 32, top + 17 + 6 * i, ColorFx.Dim(Teal, fade), lines[i]);
    }

    private static List<string> Wrap(string text, int width)
    {
        var lines = new List<string> { "" };
        foreach (var word in text.Split(' '))
        {
            if (lines[^1].Length > 0 && lines[^1].Length + 1 + word.Length > width) lines.Add("");
            lines[^1] = lines[^1].Length == 0 ? word : lines[^1] + " " + word;
        }
        return lines;
    }

    private void DrawBriefing()
    {
        lit.Clear(.018f, .027f, .036f);
        var s = new LitSurface(lit);
        s.DrawRectangle(0, 0, 64, 64, Color.FromArgb(46, 72, 80));
        lit.BeginLight(.9f, .9f, .9f); lit.Light(22, 30, 20, .9f, .5f, .2f);
        DrawWheel(19, 30, 6, step * .073f, BrassMetal, 1, 12);
        DrawWheel(29, 30, 4, -step * .1095f + .15f, BrassMetal, 1, 8);
        DrawWheel(39, 30, 4, step * .1095f, MachineMetal, 1, 8);
        DrawWheel(47, 30, 2, -step * .219f, BrassMetal, 1, 4);
        lit.ApplyLight();
        lit.Glow(19, 30, 6, 1f, .48f, .1f, .3f);
        lit.Present(frame);
        TinyFont.DrawCentered(frame, 32, 3, Brass, "GEAR", 2);
        TinyFont.DrawCentered(frame, 32, 14, Pale, "WORKS");
        int first = FirstOfHall(picked) + 1, last = FirstOfHall(picked + 1);
        TinyFont.DrawCentered(frame, 32, 40, P1, $"< HALL {picked + 1} >");
        TinyFont.DrawCentered(frame, 32, 46, Brass, HallNames[Math.Min(picked, HallNames.Length - 1)]);
        string[] help = { "GREEN FIT PART", "RED LIFT / UNDO", "BLUE NEXT PART", "HOLD BLUE HINT", $"WORKSHOPS {first}-{last}" };
        TinyFont.DrawCentered(frame, 32, 52, Dull, help[(step / 60) % help.Length]);
        TinyFont.DrawCentered(frame, 32, 58, ColorFx.Dim(Pale, .66f + .34f * Pulse(step * .15f)), "GREEN START");
    }

    private void DrawRunning()
    {
        bool hallDone = levelIndex == Workshop.Levels.Count - 1 || Workshop.Levels[levelIndex + 1].Hall != Level.Hall;
        frame.DrawRectangle(6, 18, 52, 28, Teal, Ink);
        TinyFont.DrawCentered(frame, 32, 21, Teal, hallDone ? "HALL CLEAR!" : "IT WORKS!");
        TinyFont.DrawCentered(frame, 32, 28, Brass, $"+{award}", 2);
        int extra = PartsPlaced - Level.Par;
        string note = levelHints > 0 ? $"HINTS {levelHints}" : extra <= 0 ? "PAR PARTS!" : $"PAR +{extra}";
        TinyFont.DrawCentered(frame, 32, 39, extra <= 0 && levelHints == 0 ? P1 : Dull, note);
    }

    private void DrawComplete()
    {
        frame.Dim(.25f);
        fireworks.Draw(frame);
        frame.DrawRectangle(3, 24, 58, 32, Brass, Ink);
        TinyFont.DrawCentered(frame, 32, 27, Pale, "FACTORY ONLINE");
        TinyFont.DrawCentered(frame, 32, 34, Brass, score.ToString(), 2);
        int count = Workshop.Levels.Count - FirstOfHall(startHall);
        TinyFont.DrawCentered(frame, 32, 47, Teal, $"{count} WORKSHOPS");
    }

    private static float Pulse(float t) => .5f + .5f * MathF.Sin(t);
}
