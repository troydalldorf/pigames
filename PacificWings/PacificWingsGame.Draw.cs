using System.Drawing;
using Core.Display;
using Core.Fonts;
using Core.Display.Sprites;
using PacificWings.Bits;

namespace PacificWings;

public sealed partial class PacificWingsGame
{
    private sealed class Spk
    {
        public float X, Y, Vx, Vy, R, G, B;
        public int Life, Max;
        public bool Smoke;
    }

    private sealed class Ring
    {
        public float X, Y, Radius, Max;
        public bool Water;
    }

    private sealed class FloatText
    {
        public float X, Y;
        public string Text = "";
        public Color Color;
        public int Life;
    }

    private static readonly Color Navy = Color.FromArgb(11, 34, 47);
    private readonly List<Spk> sparks = new();
    private readonly List<Ring> rings = new();
    private readonly List<FloatText> floats = new();
    private int Shake { get; set; }

    // ---------------------------------------------------------------- effects

    private void UpdateEffects()
    {
        var drift = phase is Phase.Flying or Phase.Crashed or Phase.Cleared ? 0.5f * terrain.Direction : 0.5f;
        foreach (var s in sparks)
        {
            s.X += s.Vx;
            s.Y += s.Vy + (s.Smoke ? drift : drift * 0.4f);
            s.Vx *= 0.92f;
            s.Vy *= 0.92f;
            s.Life--;
        }
        sparks.RemoveAll(s => s.Life <= 0);
        foreach (var r in rings)
        {
            r.Radius += 0.45f;
            r.Y += drift;
        }
        rings.RemoveAll(r => r.Radius >= r.Max);
        foreach (var f in floats)
        {
            f.Y -= 0.3f;
            f.Life--;
        }
        floats.RemoveAll(f => f.Life <= 0);
        if (bolt != null)
        {
            bolt.Update();
            if (!bolt.Active) bolt = null;
        }
        if (Shake > 0) Shake--;
    }

    private void Spark(float x, float y, float vx, float vy, float r, float g, float b, int life, bool smoke = false)
    {
        if (sparks.Count > 220) return;
        sparks.Add(new Spk { X = x, Y = y, Vx = vx, Vy = vy, R = r, G = g, B = b, Life = life, Max = life, Smoke = smoke });
    }

    private void Boom(float x, float y, int count, bool big)
    {
        for (int i = 0; i < count; i++)
        {
            var a = random.NextDouble() * Math.PI * 2;
            var v = (float)(0.3 + random.NextDouble() * (big ? 1.7 : 1.1));
            var hot = random.Next(3);
            Spark(x, y, MathF.Cos((float)a) * v, MathF.Sin((float)a) * v,
                1.4f, hot == 0 ? 1.2f : 0.55f, hot == 0 ? 0.55f : 0.12f, 8 + random.Next(big ? 22 : 12));
        }
        for (int i = 0; i < count / 4; i++)
            Spark(x + random.Next(-2, 3), y + random.Next(-2, 3), 0, -0.1f, 0.35f, 0.33f, 0.32f, 20 + random.Next(20), smoke: true);
        rings.Add(new Ring { X = x, Y = y, Radius = 1, Max = big ? 9 : 5 });
    }

    private void Splash(float x, float y)
    {
        for (int i = 0; i < 6; i++)
            Spark(x, y, (float)(random.NextDouble() - 0.5) * 1.2f, (float)(random.NextDouble() - 0.5) * 1.2f, 0.9f, 0.96f, 1f, 6 + random.Next(6));
        rings.Add(new Ring { X = x, Y = y, Radius = 1, Max = 5, Water = true });
    }

    private void Smoke(float x, float y) =>
        Spark(x, y, (float)(random.NextDouble() - 0.5) * 0.2f, -0.15f, 0.3f, 0.29f, 0.28f, 24, smoke: true);

    private void Float(float x, float y, string text, Color color) =>
        floats.Add(new FloatText { X = x, Y = y, Text = text, Color = color, Life = 30 });

    // ---------------------------------------------------------------- drawing

    public void Draw(IDisplay display)
    {
        var c = canvas;
        var style = sector.Style;
        var playing = phase is Phase.Flying or Phase.Crashed or Phase.Cleared or Phase.Briefing;
        terrain.Draw(c);
        var th = Clouds.Threshold(style);
        var cloudy = th < 1 && phase != Phase.Picker;

        if (cloudy)
            for (int y = 7; y < 64; y++)
            {
                var row = clouds.Row(y - 6);
                for (int x = 0; x < 64; x++)
                    if (row[x + 4] > th) c.Shade(x, y, 0.72f);
            }

        // On the water and the ground.
        if (landing != null) DrawCarrier(landing);
        foreach (var f in convoy) DrawTransport(f);
        if (playing)
        {
            foreach (var h in hazards) DrawHazardBelow(h);
            foreach (var e in wave.Enemies) if (!e.Airborne) DrawSurface(e);
            foreach (var o in ordnance) DrawOrdnance(o);
        }

        // Shadows of everything flying, offset by height.
        if (playing)
            foreach (var e in wave.Enemies)
                if (e.Airborne) DrawEnemy(e, e.Kind == EnemyKind.FlyingBoat ? 8 : 5, e.Kind == EnemyKind.FlyingBoat ? 10 : 7, 0.6f);
        var showPlayer = phase is not (Phase.Crashed or Phase.Map or Phase.Picker or Phase.Continue or Phase.Finale);
        var blink = player.Protected && player.Frame % 6 >= 3;
        if (showPlayer)
        {
            var off = 1 + player.Altitude * 4;
            DrawPlane(player.X + off * 0.8f, player.Y + off, 0.55f);
        }
        if (showPlayer && !player.High && !blink) DrawPlane(player.X, player.Y, 0);

        if (cloudy)
        {
            var (cr, cg, cb) = style switch
            {
                SectorStyle.Typhoon => (0.47f, 0.51f, 0.55f),
                SectorStyle.Ember => (0.43f, 0.39f, 0.37f),
                _ => (0.9f, 0.93f, 0.94f)
            };
            var alpha = style == SectorStyle.Typhoon ? 0.55f : 0.85f;
            for (int y = 7; y < 64; y++)
            {
                var row = clouds.Row(y);
                for (int x = 0; x < 64; x++)
                {
                    var d = row[x + 8];
                    if (d > th) c.Mix(x, y, cr, cg, cb, MathF.Min(alpha, (d - th) * 6));
                }
            }
        }

        if (playing)
            foreach (var e in wave.Enemies)
                if (e.Airborne) DrawEnemy(e, 0, 0, 0);
        // The storm layer hides everything at height until the lightning shows it.
        if (style == SectorStyle.Typhoon && flash == 0 && playing)
            for (int y = 7; y < 64; y++)
            {
                var row = clouds.Row(y);
                for (int x = 0; x < 64; x++)
                {
                    var d = row[x + 8];
                    if (d > th - 0.04f) c.Mix(x, y, 0.4f, 0.44f, 0.48f, MathF.Min(0.95f, (d - th + 0.04f) * 7));
                }
            }

        // Your own plane is never lost in the storm (it's the enemies the cloud hides).
        if (showPlayer && player.High && !blink) DrawPlane(player.X, player.Y, 0);

        foreach (var p in supplies) DrawCrate(p);
        if (playing) foreach (var h in hazards) DrawHazardAbove(h);
        foreach (var r in rings)
        {
            var fade = 1 - r.Radius / r.Max;
            for (float a = 0; a < 6.3f; a += 0.35f)
            {
                int x = (int)MathF.Round(r.X + MathF.Cos(a) * r.Radius), y = (int)MathF.Round(r.Y + MathF.Sin(a) * r.Radius);
                if (r.Water) c.Mix(x, y, 0.85f, 0.94f, 0.98f, 0.6f * fade);
                else c.Add(x, y, 0.9f * fade, 0.6f * fade, 0.25f * fade);
            }
        }
        foreach (var s in sparks)
        {
            var a = (float)s.Life / s.Max;
            if (s.Smoke) c.Mix((int)s.X, (int)s.Y, s.R, s.G, s.B, 0.6f * a);
            else c.Add((int)s.X, (int)s.Y, s.R * a, s.G * a, s.B * a);
        }
        DrawShots();

        if (sector.Night && phase != Phase.Picker)
        {
            Night();
            // Your own plane always shows at night, lit by its own exhausts.
            if (showPlayer && !blink) DrawPlane(player.X, player.Y, 0);
        }
        if (style == SectorStyle.Typhoon) Storm();
        if (style == SectorStyle.Ember)
            for (int k = 0; k < 14; k++)
                c.Mix((int)((Noise.Hash(k, 1) * 64 + tick * 0.3f) % 64), (int)((Noise.Hash(k, 2) * 64 + tick * 0.7f) % 64), 0.35f, 0.33f, 0.31f, 0.5f);
        if (phase is Phase.Map or Phase.Picker or Phase.Continue) Dim(0.45f);

        IDisplay target = display;
        if (Shake > 0) target = new OffsetDisplay(display, random.Next(-1, 2), random.Next(-1, 2));
        c.Present(target);

        bolt?.Draw(display);
        fireworks?.Draw(display);
        foreach (var f in floats)
            TinyFont.Draw(display, (int)f.X - TinyFont.Width(f.Text) / 2, (int)f.Y, f.Color, f.Text);
        Hud(display);
        switch (phase)
        {
            case Phase.Picker:
                DrawMap(display, choice, true);
                Banner(display, (choice > 1 ? "< " : "  ") + Sector.All[choice - 1].Name + (choice < unlocked ? " >" : "  "), $"SECTOR {choice}", 40);
                break;
            case Phase.Map:
                DrawMap(display, sector.Number, false);
                Banner(display, banner, subBanner, 40);
                break;
            case Phase.Continue:
                Banner(display, "CONTINUE?", $"{timer / 20 + 1}  PRESS A BUTTON", 21);
                break;
            case Phase.Briefing or Phase.Cleared:
                Banner(display, banner, subBanner, 21);
                break;
            case Phase.Landing when timer > 0:
                Banner(display, banner, subBanner, 21);
                break;
            case Phase.Finale:
                Banner(display, banner, subBanner, 21);
                break;
        }
    }

    private void Dim(float k)
    {
        for (int i = 0; i < canvas.Buf.Length; i++) canvas.Buf[i] *= k;
    }

    private void Sprite(ISprite s, float cx, float cy, int frame, bool flash = false, float shadow = 0, bool flip = false)
    {
        int x0 = (int)MathF.Round(cx) - s.Width / 2, y0 = (int)MathF.Round(cy) - s.Height / 2;
        for (int y = 0; y < s.Height; y++)
        for (int x = 0; x < s.Width; x++)
        {
            var col = s.GetColor(frame, x, flip ? s.Height - 1 - y : y);
            if (col == null) continue;
            if (shadow > 0) canvas.Shade(x0 + x, y0 + y, shadow);
            else if (flash) canvas.Set(x0 + x, y0 + y, 1.3f, 1.3f, 1.3f);
            else canvas.Set(x0 + x, y0 + y, col.Value);
        }
    }

    private void DrawPlane(float x, float y, float shadow)
    {
        var frame = player.Frame / 3 % 2;
        Sprite(AircraftArt.Lightning, x, y, frame, shadow: shadow, flip: player.Reversed);
        if ((player.Wingmen & 1) != 0) Sprite(AircraftArt.Lightning, x - 9, y + 2, frame, shadow: shadow, flip: player.Reversed);
        if ((player.Wingmen & 2) != 0) Sprite(AircraftArt.Lightning, x + 9, y + 2, frame, shadow: shadow, flip: player.Reversed);
    }

    private void DrawEnemy(Enemy e, int dx, int dy, float shadow)
    {
        if (e.X < -8 || e.X > 71 || e.Y < -6 || e.Y > 72) return;
        var frame = e.Frame / 3 % 2;
        if (e.Kind is EnemyKind.Fighter or EnemyKind.DiveBomber or EnemyKind.Chaser)
            Sprite(AircraftArt.FighterAt(e.Heading, frame), e.X + dx, e.Y + dy, 0, shadow == 0 && e.Flashing, shadow);
        else Sprite(e.Sprite, e.X + dx, e.Y + dy, frame, shadow == 0 && e.Flashing, shadow);
        if (shadow > 0) return;
        if (e.HasUpgrade) canvas.Set(e.X, e.Y - 1, 1f, 0.84f, 0);
        if (e.AboutToFire) canvas.Add(e.X, e.Y + 1, 0.9f, 0.25f, 0.1f);
    }

    private void Wake(float x, float y, int length, float spread, float strength)
    {
        for (int k = 1; k <= length; k++)
        {
            var a = strength * (1 - k / (float)(length + 1));
            canvas.Mix((int)MathF.Round(x - k * spread), (int)MathF.Round(y + k), 0.8f, 0.9f, 0.94f, a);
            canvas.Mix((int)MathF.Round(x + k * spread), (int)MathF.Round(y + k), 0.8f, 0.9f, 0.94f, a);
        }
    }

    private void DrawSurface(Enemy e)
    {
        if (e.X < -12 || e.X > 75 || e.Y < -30 || e.Y > 90) return;
        var frame = e.Frame / 3 % 2;
        switch (e.Kind)
        {
            case EnemyKind.Sub when e.Layer == Layer.Deep:
                for (int y = -4; y <= 4; y++) canvas.Shade(e.X, e.Y + y, 0.7f);
                canvas.Shade(e.X - 1, e.Y, 0.8f);
                canvas.Shade(e.X + 1, e.Y, 0.8f);
                canvas.Set(e.X, e.Y + 4, 0.9f, 0.95f, 0.95f);
                Wake(e.X, e.Y + 4, 3, 0.7f, 0.55f);
                return;
            case EnemyKind.Battleship:
                DrawBattleship(e);
                return;
            case EnemyKind.Turret:
                Sprite(e.Sprite, e.X, e.Y, 0, e.Flashing);
                if (e.AboutToFire) canvas.Add(e.X, e.Y + 2, 1f, 0.6f, 0.2f);
                return;
            case EnemyKind.Boat or EnemyKind.Sub or EnemyKind.Tender or EnemyKind.Cruiser:
                Wake(e.X, e.Y + e.Height / 2, 7, 0.45f, 0.5f);
                break;
            case EnemyKind.TorpedoBoat:
                for (int k = 1; k < 8; k++)
                    canvas.Mix(e.X + (e.X < 32 ? -k - 2 : k + 2), e.Y + (k % 2), 0.8f, 0.9f, 0.94f, 0.55f - k * 0.06f);
                break;
        }
        Sprite(e.Sprite, e.X, e.Y, frame, e.Flashing);
        if (e.Kind == EnemyKind.Searchlight) canvas.Add(e.X, e.Y, 0.6f, 0.55f, 0.3f);
        if (e.Kind is EnemyKind.Nest or EnemyKind.Fortress or EnemyKind.Battery && e.AboutToFire) canvas.Add(e.X, e.Y - 2, 1, 0.7f, 0.3f);
        if (e.Shielded && tick % 20 < 10) canvas.Add(e.X, e.Y, 0.3f, 0.3f, 0.6f);
    }

    private void DrawBattleship(Enemy e)
    {
        int x0 = e.X, y0 = e.Y;
        for (int k = 0; k < 14; k++)
        {
            canvas.Mix(x0 - 10, y0 + 27 + k, 0.8f, 0.9f, 0.94f, 0.35f - k * 0.02f);
            canvas.Mix(x0 + 10, y0 + 27 + k, 0.8f, 0.9f, 0.94f, 0.35f - k * 0.02f);
        }
        for (int y = -26; y <= 26; y++)
        {
            var w = y > 18 ? Math.Max(1, (int)MathF.Round((26 - y) * 1.2f)) : y < -22 ? (int)MathF.Round((y + 26) * 2.4f) : 10;
            for (int x = -w; x <= w; x++)
            {
                var edge = Math.Abs(x) >= w - 1;
                var deck = Math.Abs(x) < 3;
                canvas.Set(x0 + x, y0 + y, edge ? 0.41f : deck ? 0.47f : 0.33f, edge ? 0.49f : deck ? 0.38f : 0.36f, edge ? 0.49f : deck ? 0.28f : 0.36f);
            }
        }
        for (int y = -4; y <= 4; y++)
        for (int x = -3; x <= 3; x++)
            canvas.Set(x0 + x, y0 + y, 0.59f, 0.63f, 0.62f);
        canvas.Set(x0, y0 - 6, 0.2f, 0.2f, 0.2f);
        if (e.Frame % 4 < 2) Smoke(x0 + 1, y0 - 8);
        if (e.Flashing)
            for (int y = -26; y <= 26; y += 2) canvas.Set(x0, y0 + y, 1.3f, 1.3f, 1.3f);
        if (!e.Shielded && tick % 20 < 10) canvas.Add(x0, y0 + 8, 0.9f, 0.2f, 0.1f);
    }

    private void DrawTransport(Friendly f)
    {
        if (f.Sunk)
        {
            if (f.SunkFor > 60) return;
            var k = 1 - f.SunkFor / 60f;
            for (int y = -3; y <= 3; y++) canvas.Mix((int)f.X, (int)f.Y + y, 0.3f, 0.3f, 0.28f, 0.7f * k);
            if (f.SunkFor % 3 == 0) Smoke(f.X, f.Y - 2);
            return;
        }
        Wake(f.X, f.Y + 5, 9, 0.35f, 0.45f);
        Sprite(AircraftArt.Transport, f.X, f.Y, 0, f.Flash > 0 && f.Flash % 2 == 0);
        if (f.Tick % 40 < 6) canvas.Add((int)f.X, (int)f.Y - 3, 1.2f, 1.1f, 0.6f);
        if (f.Health <= Friendly.Strength / 2 && f.Tick % 4 == 0) Smoke(f.X, f.Y);
    }

    private void DrawCarrier(Landing l)
    {
        int x0 = (int)MathF.Round(l.CarrierX), y0 = (int)MathF.Round(l.CarrierY);
        Wake(x0, y0 + Landing.HalfLength + 1, 16, 0.4f, 0.5f);
        for (int y = -Landing.HalfLength; y <= Landing.HalfLength; y++)
        {
            var w = y < -20 ? Math.Max(1, (int)MathF.Round((y + Landing.HalfLength) * 0.8f)) : 7;
            for (int x = -w; x <= w; x++)
                canvas.Set(x0 + x, y0 + y, Math.Abs(x) == w ? 0.41f : 0.27f, Math.Abs(x) == w ? 0.49f : 0.29f, Math.Abs(x) == w ? 0.49f : 0.28f);
        }
        for (int y = -20; y <= 26; y += 4)
        {
            canvas.Set(x0, y0 + y, 0.9f, 0.9f, 0.86f);
            canvas.Set(x0, y0 + y + 1, 0.9f, 0.9f, 0.86f);
        }
        for (int y = -4; y < 6; y++)
        {
            canvas.Set(x0 + 5, y0 + y, 0.59f, 0.63f, 0.63f);
            canvas.Set(x0 + 6, y0 + y, 0.47f, 0.51f, 0.51f);
        }
        foreach (var wy in new[] { 16, 19, 22 })
            for (int x = -5; x <= 5; x++) canvas.Mix(x0 + x, y0 + wy, 0.78f, 0.78f, 0.75f, 0.5f);
        if (l.Tick % 30 < 15)
        {
            canvas.Add(x0 - 6, y0 + Landing.HalfLength - 1, 1.2f, 0.9f, 0.3f);
            canvas.Add(x0 + 6, y0 + Landing.HalfLength - 1, 1.2f, 0.9f, 0.3f);
        }
    }

    private void DrawHazardBelow(Hazard h)
    {
        switch (h.Kind)
        {
            case HazardKind.Lava:
            {
                var r = (int)MathF.Round(h.Progress * 2.5f);
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (dx * dx + dy * dy <= r * r) canvas.Shade((int)h.ToX + dx, (int)h.ToY + dy, 0.5f);
                if (h.Progress > 0.75f && tick % 4 < 2) canvas.Add((int)h.ToX, (int)h.ToY, 0.6f, 0.15f, 0.05f);
                break;
            }
            case HazardKind.Spout:
                for (int k = 0; k < 12; k++)
                {
                    var a = tick * 0.3f + k * 0.63f;
                    var r = 1 + k * 0.35f;
                    canvas.Mix((int)MathF.Round(h.X + MathF.Cos(a) * r), (int)MathF.Round(h.Y + MathF.Sin(a) * r), 0.82f, 0.86f, 0.88f, 0.8f);
                }
                canvas.Set((int)h.X, (int)h.Y, 1f, 1f, 1f);
                break;
        }
    }

    private void DrawHazardAbove(Hazard h)
    {
        switch (h.Kind)
        {
            case HazardKind.Lava:
            {
                var (bx, by) = h.LavaBall;
                canvas.Glow(bx, by, 2.5f, 1.2f, 0.45f, 0.1f, 0.8f);
                canvas.Add((int)MathF.Round(bx), (int)MathF.Round(by), 1.4f, 0.9f, 0.3f);
                break;
            }
            case HazardKind.Flak when h.Age < Hazard.FlakFuse && h.Age % 4 < 2:
                canvas.Add((int)h.X, (int)h.Y, 1.2f, 0.2f, 0.1f);
                break;
        }
    }

    private void DrawOrdnance(Ordnance o)
    {
        if (o.Bomb)
        {
            var size = 2 - o.Age / 6;
            for (int dx = -size; dx <= size; dx++) canvas.Shade((int)o.X + dx, (int)o.Y, 0.5f);
            canvas.Set((int)o.X, (int)(o.Y - (Ordnance.BombFall - o.Age) * 0.5f), 0.2f, 0.2f, 0.2f);
            return;
        }
        canvas.Set((int)o.X, (int)o.Y, 1f, 1f, 0.95f);
        var back = o.Vy < 0 ? 1 : -1;
        for (int k = 1; k < 6; k++) canvas.Mix((int)o.X, (int)o.Y + k * back, 0.8f, 0.9f, 0.94f, 0.6f - k * 0.1f);
    }

    private void DrawCrate(Pickup p)
    {
        var (rim, mark) = p.Kind switch
        {
            Crate.Torpedo => (Color.FromArgb(230, 90, 60), Color.White),
            Crate.Wingmen => (Color.FromArgb(110, 210, 255), Color.White),
            Crate.Repair => (Color.FromArgb(120, 230, 120), Color.White),
            _ => (p.Age % 14 < 7 ? Color.Gold : Color.Orange, Color.White)
        };
        for (int x = -2; x <= 2; x++)
        for (int y = -2; y <= 2; y++)
            canvas.Set(p.X + x, p.Y + y, Math.Abs(x) == 2 || Math.Abs(y) == 2 ? rim : Color.DarkSlateBlue);
        canvas.Set(p.X - 1, p.Y, mark);
        canvas.Set(p.X, p.Y - 1, mark);
        canvas.Set(p.X + 1, p.Y, mark);
        canvas.Set(p.X, p.Y + 1, mark);
    }

    private void DrawShots()
    {
        foreach (var b in player.Bullets)
        {
            var back = b.Dy < 0 ? 1 : -1;
            if (b.High)
            {
                canvas.Add(b.X, b.Y, 0.9f, 0.95f, 0.8f);
                canvas.Mix(b.X, b.Y + back, 0.48f, 0.87f, 0.94f, 0.9f);
                canvas.Mix(b.X, b.Y + 2 * back, 0.48f, 0.87f, 0.94f, 0.6f);
            }
            else
            {
                canvas.Add(b.X, b.Y, 0.95f, 0.85f, 0.4f);
                canvas.Mix(b.X, b.Y + back, 1f, 0.7f, 0.3f, 0.7f);
            }
        }
        foreach (var b in hostileFire)
        {
            canvas.Add(b.X, b.Y - 1, 0.8f, 0.2f, 0.05f);
            canvas.Set(b.X, b.Y, 1.15f, 0.9f, 0.45f);
        }
    }

    /// <summary>Night: only lights show the sea. Searchlights, the moon path, tracers, fire and explosions.</summary>
    private void Night()
    {
        var c = canvas;
        c.BeginLight(0.3f, 0.33f, 0.44f);
        for (int y = 7; y < 64; y++)
        for (int x = 44; x < 64; x++)
            if (Noise.Hash(x, (y - terrain.Scroll) * 3) > 0.88f - (x - 44) * 0.006f) c.LightAtLeast(x, y, 0.95f);
        foreach (var e in wave.Enemies)
        {
            if (e.Kind != EnemyKind.Searchlight || e.Y < -40) continue;
            var lit = e.Lock > 0 ? 1.6f : 1.25f;
            for (float d = 2; d < 52; d += 0.7f)
            {
                var w = d * 0.15f;
                for (float s = -w; s <= w; s += 0.7f)
                {
                    int x = (int)MathF.Round(e.X + MathF.Sin(e.Angle) * d + MathF.Cos(e.Angle) * s);
                    int y = (int)MathF.Round(e.Y - MathF.Cos(e.Angle) * d + MathF.Sin(e.Angle) * s);
                    c.LightAtLeast(x, y, lit - d / 70);
                }
            }
        }
        foreach (var s in sparks) if (!s.Smoke) c.Light(s.X, s.Y, 5, 0.35f, 0.22f, 0.1f);
        foreach (var b in player.Bullets) c.Light(b.X, b.Y, 3, 0.4f, 0.35f, 0.25f);
        foreach (var h in hazards) if (h.Kind == HazardKind.Flak && h.Age >= Hazard.FlakFuse) c.Light(h.X, h.Y, 10, 1.6f, 1.1f, 0.6f);
        foreach (var e in wave.Enemies) if (!e.Airborne && e.AboutToFire) c.Light(e.X, e.Y, 6, 1f, 0.7f, 0.3f);
        foreach (var f in convoy) if (!f.Sunk && f.Tick % 40 < 6) c.Light(f.X, f.Y - 3, 5, 0.8f, 0.7f, 0.4f);
        if (phase != Phase.Crashed) c.Light(player.X, player.Y - 4, 6, 0.35f, 0.33f, 0.3f);
        c.ApplyLight();
        // Emissive: nav lights, lamps and tracers glow whatever the light map says.
        foreach (var e in wave.Enemies)
        {
            if (e.Airborne)
            {
                c.Add(e.X - 4, e.Y, tick % 20 < 10 ? 1.3f : 0.4f, 0.1f, 0.1f);
                c.Add(e.X + 4, e.Y, 0.1f, 1.2f, 0.4f);
                c.Add(e.X, e.Y - 3, 0.9f, 0.5f, 0.2f);
            }
            if (e.Kind == EnemyKind.Searchlight) c.Glow(e.X, e.Y, 2.5f, 1.3f, 1.2f, 0.8f, 0.8f);
        }
        foreach (var b in player.Bullets) c.Add(b.X, b.Y, 0.8f, 0.7f, 0.4f);
        foreach (var b in hostileFire) c.Add(b.X, b.Y, 1f, 0.35f, 0.1f);
    }

    private void Storm()
    {
        var c = canvas;
        for (int k = 0; k < 40; k++)
        {
            var x = (int)((Noise.Hash(k, tick >> 3) * 64 + tick * 1.5f + k * 7) % 64);
            var y = (k * 13 + tick * 3) % 64;
            c.Mix(x, y, 0.67f, 0.73f, 0.77f, 0.45f);
            c.Mix(x - 1, y - 1, 0.67f, 0.73f, 0.77f, 0.3f);
        }
        if (flash <= 0) return;
        var k2 = 1 + flash * 0.12f;
        var add = flash * 0.035f;
        for (int i = 0; i < c.Buf.Length; i++) c.Buf[i] = c.Buf[i] * k2 + add;
    }

    private void Hud(IDisplay display)
    {
        display.DrawRectangle(0, 0, 64, 7, Color.FromArgb(6, 23, 38), Color.FromArgb(6, 23, 38));
        scoreFont.DrawText(display, 1, 6, Color.Ivory, FinalScore.ToString("D5"));
        for (int i = 0; i < player.Torpedoes; i++)
            display.DrawLine(22 + i * 2, 4, 22 + i * 2, 2, Color.FromArgb(235, 90, 60));
        for (int i = 0; i < 3; i++)
            display.DrawLine(32 + i * 3, 4, 32 + i * 3, 2, i < player.Weapon ? Color.Gold : Color.DarkSlateGray);
        var level = (int)MathF.Round(player.Altitude * 4);
        var alt = player.High ? Color.Gold : Color.FromArgb(110, 220, 255);
        for (int y = 0; y <= 4; y++)
            display.SetPixel(42, 5 - y, y <= level ? alt : Color.FromArgb(25, 45, 55));
        for (int i = 0; i < Math.Min(3, player.Lives); i++)
        {
            int x = 47 + i * 6;
            display.DrawLine(x, 1, x, 5, Color.PaleTurquoise);
            display.DrawLine(x - 2, 2, x + 2, 2, Color.PaleTurquoise);
            display.DrawLine(x - 1, 5, x + 1, 5, Color.PaleTurquoise);
        }
        if (player.Lives > 3) display.SetPixel(63, 1, Color.Gold);
        if (player.Lives > 4) display.SetPixel(63, 3, Color.Gold);
        if (convoy.Count > 0)
            for (int i = 0; i < convoy.Count; i++)
            {
                var f = convoy[i];
                var col = f.Sunk ? Color.FromArgb(90, 30, 30) : f.Health > Friendly.Strength / 2 ? Color.FromArgb(120, 210, 120) : Color.Orange;
                display.DrawLine(1 + i * 4, 62, 3 + i * 4, 62, col);
            }
    }

    private static void Banner(IDisplay display, string title, string subtitle, int top)
    {
        display.DrawRectangle(4, top, 56, 20, Navy, Navy);
        display.DrawLine(9, top, 54, top, Color.DarkKhaki);
        display.DrawLine(9, top + 19, 54, top + 19, Color.DarkKhaki);
        TinyFont.DrawCentered(display, 32, top + 4, Color.Ivory, title);
        TinyFont.DrawCentered(display, 32, top + 12, Color.Gold, subtitle);
    }

    /// <summary>The route across the Pacific: an island per sector, the ones flown lit.</summary>
    private void DrawMap(IDisplay display, int current, bool picking)
    {
        var spots = new (int X, int Y)[] { (8, 32), (16, 22), (25, 30), (33, 18), (42, 27), (50, 15), (57, 24) };
        for (int i = 0; i + 1 < spots.Length; i++)
            for (int k = 0; k <= 8; k++)
            {
                if (k % 2 == 1) continue;
                int x = spots[i].X + (spots[i + 1].X - spots[i].X) * k / 8, y = spots[i].Y + (spots[i + 1].Y - spots[i].Y) * k / 8;
                display.SetPixel(x, y, i + 1 < (picking ? unlocked : current) ? Color.DarkKhaki : Color.FromArgb(40, 60, 70));
            }
        for (int i = 0; i < spots.Length; i++)
        {
            var reached = i + 1 <= (picking ? unlocked : current);
            var here = i + 1 == current && tick % 16 < 10;
            var col = here ? Color.White : reached ? Color.Gold : Color.FromArgb(60, 80, 90);
            display.DrawRectangle(spots[i].X - 1, spots[i].Y - 1, 3, 3, col, col);
        }
        display.SetPixel(spots[current - 1].X, spots[current - 1].Y - 3, Color.Ivory);
    }
}
