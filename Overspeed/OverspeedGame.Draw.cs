using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Overspeed;

public partial class OverspeedGame
{
    // Each player's side, in their own coordinates (player 2's turned round):
    //   rows 50-62 the hand (the chosen card lifts to row 49), row 63 the cursor bar;
    //   x 57-63: cards left (rows 50-54), a stock bar (rows 56-62) and two lap dots (row 63);
    //   row 48 the tachometer; row 40 banners, with the chain count at the left.
    // The centre band (rows 16-47) holds the piles, at rows 25-37, on the real screen.
    // In RUSH, player 2's side is a scoreboard instead.

    private static readonly Color Ice = Color.FromArgb(120, 230, 255);
    private static readonly Color Magenta = SpeedArt.ChaosArt[ChaosKind.Flip].Color;

    public void Draw(IDisplay display)
    {
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        DrawBand(d);
        DrawPiles(d);
        var views = new IDisplay[] { null!, d, new RotatedDisplay(d) };
        foreach (var s in ActiveSeats()) DrawSide(views[s.Id], s);
        if (mode == OverspeedMode.Rush) DrawRushBoard(d);
        DrawFlights(d);
        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        foreach (var s in ActiveSeats())
            if (s.Bot == null) DrawMessages(views[s.Id], s);
    }

    // ---------- Centre ----------

    private void DrawBand(IDisplay d)
    {
        if (Gear == 4 && Phase != OverspeedPhase.Intro)
            for (var y = 16; y < 48; y++)
            for (var x = 0; x < 64; x++)
                if ((int)(x + Math.Abs(y - 31.5f) * 1.5f + step * 0.5f) % 8 < 2)
                    d.SetPixel(x, y, Color.FromArgb(40, 0, 4));

        var since = step - gearShiftAt;
        if (since < 72)
            for (var k = 0; k < 14; k++)
            {
                var y = 17 + (k * 7 + since) % 30;
                var x = (k * 23 + since * 3) % 90 - 20;
                for (var i = 0; i < 8; i++)
                    if (x + i is >= 0 and < 64) d.SetPixel(x + i, y, ColorFx.Dim(Color.FromArgb(150, 150, 180), 0.5f - i * 0.05f));
            }
    }

    private void DrawPiles(IDisplay d)
    {
        foreach (var p in piles)
        {
            var x0 = (int)MathF.Round(PileX(p));
            foreach (var x in new[] { x0, x0 - 64 })
            {
                if (x + SpeedArt.Width <= 0) continue;
                if (Phase == OverspeedPhase.Intro) { SpeedArt.DrawBack(d, x, PileY); continue; }
                var t = step - p.FlipAt;
                if (t < 10)
                {
                    var prog = t / 10f;
                    if (prog < 0.5f) SpeedArt.DrawBack(d, x, PileY, squash: 1 - prog * 2);
                    else SpeedArt.Draw(d, x, PileY, p.Shown, squash: prog * 2 - 1);
                    continue;
                }
                SpeedArt.Draw(d, x, PileY, p.Shown);

                if (p.WildUntil > step || p.Shown.IsChaos)
                    for (var i = -1; i <= SpeedArt.Width; i++)
                    {
                        Px(d, x + i, PileY - 1, SpeedArt.Rainbow[((i + step / 3) % 5 + 5) % 5]);
                        Px(d, x + i, PileY + SpeedArt.Height, SpeedArt.Rainbow[((i + step / 3 + 2) % 5 + 5) % 5]);
                    }
                else if (step - p.HitAt < 6)
                {
                    var c = PlayerColors[p.HitBy];
                    for (var i = -1; i <= SpeedArt.Width; i++) { Px(d, x + i, PileY - 1, c); Px(d, x + i, PileY + SpeedArt.Height, c); }
                    for (var j = 0; j < SpeedArt.Height; j++) { Px(d, x - 1, PileY + j, c); Px(d, x + SpeedArt.Width, PileY + j, c); }
                }
            }
        }
    }

    private void DrawFlights(IDisplay d)
    {
        foreach (var f in flights)
        {
            if (f.Done || step < f.At) continue;
            var t = Math.Clamp((step - f.At) / (float)f.Steps, 0, 1);
            float x1, y1;
            if (f.Pile != null)
            {
                x1 = PileX(f.Pile);
                // Fly the short way round the wrap.
                if (x1 - f.X0 > 32) x1 -= 64;
                else if (f.X0 - x1 > 32) x1 += 64;
                y1 = PileY;
            }
            else
            {
                var v = seats[f.Victim];
                x1 = SlotScreenX(v, 2);
                y1 = SlotScreenY(v, 2);
            }
            for (var k = 3; k >= 1; k--)
            {
                var tt = Math.Max(0, t - k * 0.12f);
                var c = ColorFx.Dim(PlayerColors[f.Owner], 0.7f - k * 0.18f);
                Px(d, (int)MathF.Round(f.X0 + (x1 - f.X0) * tt) + 4, (int)MathF.Round(f.Y0 + (y1 - f.Y0) * tt) + 6, c);
            }
            SpeedArt.Draw(d, (int)MathF.Round(f.X0 + (x1 - f.X0) * t), (int)MathF.Round(f.Y0 + (y1 - f.Y0) * t), f.Card);
        }
    }

    // ---------- One player's side ----------

    private void DrawSide(IDisplay v, Seat s)
    {
        var col = PlayerColors[s.Id];
        var frozen = InPlay && step < s.FrozenUntil;

        // Tachometer: fills towards the next gear; flashes at OVERSPEED.
        var g = Gear;
        var frac = g >= 4 ? 1f : Math.Clamp((Plays - GearAt[g]) / (float)(GearAt[g + 1] - GearAt[g]), 0, 1);
        var lit = (int)MathF.Round(64 * frac);
        var gc = g == 4 && step / 6 % 2 == 1 ? ColorFx.Dim(GearColors[4], 0.4f) : GearColors[g];
        for (var x = 0; x < 64; x++) v.SetPixel(x, 48, x < lit ? gc : ColorFx.Dim(GearColors[g], 0.08f));

        for (var i = 0; i < HandSize; i++)
        {
            var x = SlotX(i);
            var y = SlotY(s, i);
            if (Phase == OverspeedPhase.Intro && PhaseSteps < i * 6) continue;
            if (InPlay && i == s.Cursor && step - s.FumbleAt < 18) x += step / 2 % 2 == 0 ? 1 : -1;
            if (s.Hand[i] is { } c)
            {
                SpeedArt.Draw(v, x, y, c, frozen ? 0.45f : 1);
                if (frozen)
                    for (var j = 0; j < SpeedArt.Height; j += 2) v.SetPixel(x + (j * 3 + step / 8) % SpeedArt.Width, y + j, Ice);
            }
            else
            {
                // An empty slot: a faint outline, so the hand keeps its shape.
                var e = ColorFx.Dim(col, 0.18f);
                for (var k = 1; k < SpeedArt.Width - 1; k++) { v.SetPixel(x + k, 50, e); v.SetPixel(x + k, 62, e); }
            }
        }

        if (InPlay)
        {
            var cc = frozen ? Ice : step < s.FlippedUntil ? Magenta : col;
            if (step < s.LockUntil) cc = ColorFx.Dim(cc, 0.3f);
            for (var k = 0; k < SpeedArt.Width; k++) v.SetPixel(SlotX(s.Cursor) + k, 63, cc);
        }

        TinyFont.Draw(v, 57, 50, Color.FromArgb(200, 200, 200), Math.Min(99, s.CardsLeft).ToString("00"));
        var h = Math.Min(7, (s.Stock.Count + 3) / 4);
        for (var j = 0; j < h; j++)
        for (var k = 0; k < 4; k++)
            v.SetPixel(58 + k, 62 - j, ColorFx.Dim(col, 0.55f));
        if (mode != OverspeedMode.Rush)
            for (var k = 0; k < LapsToWin; k++)
                v.SetPixel(58 + k * 3, 63, k < s.Laps ? Color.FromArgb(255, 230, 120) : Color.FromArgb(40, 30, 30));

        if (InPlay && step - s.ChainPopAt < 36) TinyFont.Draw(v, 2, 42, col, "X" + s.ChainPop);
    }

    private void DrawMessages(IDisplay v, Seat s)
    {
        if (Phase == OverspeedPhase.Intro)
        {
            var text = mode switch
            {
                OverspeedMode.Rush => PhaseSteps < IntroSteps / 2 ? "RUSH" : "READY",
                OverspeedMode.Gauntlet when lap == 1 && PhaseSteps < IntroSteps / 2 => "VS " + CurrentRival.Name,
                _ => "LAP " + lap,
            };
            var c = mode == OverspeedMode.Gauntlet && text.StartsWith("VS") ? PlayerColors[2] : GearColors[1];
            TinyFont.DrawCentered(v, 32, 40, c, text);
            if (mode == OverspeedMode.Gauntlet && lap == 1 && rivalIndex > 0 && PhaseSteps < IntroSteps / 2)
                TinyFont.DrawCentered(v, 32, 18, Color.FromArgb(170, 170, 170), $"RIVAL {rivalIndex + 1}/{Rivals.All.Count}");
        }

        // The newest banner meant for this seat.
        for (var i = banners.Count - 1; i >= 0; i--)
        {
            var b = banners[i];
            if (b.Seat != 0 && b.Seat != s.Id) continue;
            var age = step - b.At;
            var c = age < 18 && age / 3 % 2 == 0 ? Color.White : b.Color;
            TinyFont.DrawCentered(v, 32, 40, c, b.Text);
            break;
        }

        if (Phase == OverspeedPhase.MatchOver && mode != OverspeedMode.Versus && mode != OverspeedMode.Rush)
            TinyFont.DrawCentered(v, 32, 18, Color.White, score.ToString());
    }

    private void DrawRushBoard(IDisplay d)
    {
        TinyFont.DrawCentered(d, 32, 2, Color.White, score.ToString());
        var left = RushStepsLeft / StepsPerSecond;
        var warn = left <= 15 && step / 15 % 2 == 0;
        TinyFont.DrawCentered(d, 32, 9, warn ? GearColors[4] : Color.FromArgb(180, 180, 180), $"{left / 60}:{left % 60:00}");
        if (InPlay)
        {
            var w = (int)(64f * (rushJunkAt - step) / RushJunkEvery);
            for (var x = 0; x < Math.Clamp(w, 0, 64); x++) d.SetPixel(x, 15, Color.FromArgb(150, 140, 120));
        }
    }

    private static void Px(IDisplay d, int x, int y, Color c)
    {
        if (x is >= 0 and < 64 && y is >= 0 and < 64) d.SetPixel(x, y, c);
    }
}
