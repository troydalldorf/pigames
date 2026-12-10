using System.Drawing;
using Core.Cards;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Blackjack;

public partial class BlackjackGame
{
    // Layout, top to bottom: bankroll and shoe (y 0-6), dealer's cards (8-20), dealer's total (22),
    // bet spots (chips sit on y 35), player's cards (38-50), player's totals (52), legend (58).
    private const int DealerY = 8;
    private const int DealerTotalY = 22;
    private const int SpotY = 35;
    private const int PlayerY = 38;
    private const int TotalY = 52;
    private const int LegendY = 58;

    private static readonly Color Gold = Color.FromArgb(255, 210, 63);
    private static readonly Color Felt = Color.FromArgb(0, 44, 22);
    private static readonly Color FeltLight = Color.FromArgb(0, 54, 28);
    private static readonly Color FeltPrint = Color.FromArgb(40, 100, 58);
    private static readonly Color SpotLine = Color.FromArgb(120, 100, 40);
    private static readonly Color Muted = Color.FromArgb(120, 130, 140);
    private static readonly Color Ink = Color.FromArgb(225, 225, 230);

    private static readonly Color[] LegendColors =
    {
        Color.FromArgb(60, 230, 90), Color.FromArgb(255, 60, 50), Color.FromArgb(70, 140, 255), Color.FromArgb(255, 210, 40),
    };

    // ---------- Layout ----------

    private (float X, float Y) HandCentre(int i) =>
        hands.Count <= 1 ? (32, PlayerY + 6) : (16 + 32 * i, PlayerY + 6);

    private (float X, float Y) SpotCentre(int i, int count) => (count <= 1 ? 32 : 16 + 32 * i, SpotY - 3);

    private int DealerOffset(int n) => n <= 1 ? 0 : Math.Min(10, (58 - CardArt.Width) / (n - 1));
    private int DealerWidth() => dealerViews.Count == 0 ? 0 : CardArt.Width + DealerOffset(dealerViews.Count) * (dealerViews.Count - 1);
    private int DealerLeft() => 31 - DealerWidth() / 2;

    private (float X, float Y) DealerTarget(int j) => (DealerLeft() + DealerOffset(dealerViews.Count) * j, DealerY);

    private (float X, float Y) HandTarget(int i, int j)
    {
        var views = handViews[i];
        var n = views.Count;
        var lastW = views[^1].Sideways ? CardArt.Height : CardArt.Width;
        var avail = hands.Count <= 1 ? 60 : 30;
        var off = n <= 1 ? 0 : Math.Min(10, (avail - lastW) / (n - 1));
        var width = off * (n - 1) + lastW;
        var (cx, _) = HandCentre(i);
        var left = (int)cx - width / 2;
        var sideways = views[j].Sideways;
        return (left + off * j, sideways ? PlayerY + 2 : PlayerY);
    }

    private void MoveCards()
    {
        for (var i = 0; i < handViews.Count; i++)
        for (var j = 0; j < handViews[i].Count; j++)
            Ease(handViews[i][j], HandTarget(i, j));
        for (var j = 0; j < dealerViews.Count; j++) Ease(dealerViews[j], DealerTarget(j));
        foreach (var v in discards) Ease(v, (-16, 18));
    }

    private static void Ease(CardView v, (float X, float Y) target)
    {
        v.X += (target.X - v.X) * 0.32f;
        v.Y += (target.Y - v.Y) * 0.32f;
        if (Math.Abs(target.X - v.X) < 0.3f) v.X = target.X;
        if (Math.Abs(target.Y - v.Y) < 0.3f) v.Y = target.Y;
    }

    private bool Shown(CardView v) => v.FlipAt >= 0 && step >= v.FlipAt + FlipSteps / 2;

    // ---------- Drawing ----------

    public void Draw(IDisplay display)
    {
        DrawFelt(display);
        flash.Draw(display);
        var d = new OffsetDisplay(display);
        shake.Apply(d);

        if (Phase == BlackjackPhase.Shuffle)
        {
            DrawShuffle(display);
            return;
        }

        if (dealerViews.Count == 0 && Phase != BlackjackPhase.Over) DrawPrint(display);
        DrawShoe(display);
        DrawBankroll(display);
        DrawSpots(d);
        DrawDealer(d);
        for (var i = 0; i < handViews.Count; i++) DrawHand(d, i);
        foreach (var v in discards) DrawCard(d, v, 1);
        DrawLegend(display);

        foreach (var r in rings) r.Draw(d);
        particles.Draw(d);
        pops.Draw(display);

        if (Phase == BlackjackPhase.Over) DrawOver(display);
    }

    // Green baize with a faint weave.
    private static void DrawFelt(IDisplay d)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, (x * 3 + y * 5) % 7 == 0 ? FeltLight : Felt);
    }

    // The table's printed arc, shown while the table is empty.
    private static void DrawPrint(IDisplay d)
    {
        DrawArc(d, "PAYS 3 TO 2", 25, FeltPrint);
        DrawArc(d, "DEALER STANDS 17", 16, ColorFx.Dim(FeltPrint, 0.75f));
    }

    private static void DrawArc(IDisplay d, string text, int y, Color color)
    {
        var width = TinyFont.Width(text);
        var left = 32 - width / 2;
        for (var k = 0; k < text.Length; k++)
        {
            var cx = left + k * TinyFont.Advance + 1 - 32f;
            var lift = (int)MathF.Round(cx * cx / 300f);
            TinyFont.Draw(d, left + k * TinyFont.Advance, y - lift, color, text[k].ToString());
        }
    }

    // The shoe, top right: a wooden box whose card edges run out as it's dealt, with the red cut card.
    private void DrawShoe(IDisplay d)
    {
        var wood = Color.FromArgb(110, 70, 30);
        for (var x = 50; x < 64; x++)
        {
            d.SetPixel(x, 0, wood);
            d.SetPixel(x, 6, wood);
        }
        for (var y = 0; y < 7; y++) d.SetPixel(63, y, wood);
        const int cols = 12;
        var filled = (int)Math.Ceiling(cols * Shoe.Remaining / (double)Shoe.Total);
        var cutCol = (int)Math.Round(cols * Shoe.CutRemaining / (double)Shoe.Total);
        for (var c = 0; c < filled; c++)
        {
            var x = 62 - c;
            for (var y = 1; y < 6; y++)
            {
                var color = c == cutCol - 1 && !Shoe.CutReached ? CardArt.Red : c % 2 == 0 ? CardArt.Face : CardArt.Edge;
                d.SetPixel(x, y, ColorFx.Dim(color, c == filled - 1 ? 1f : 0.7f));
            }
        }
    }

    private void DrawBankroll(IDisplay d)
    {
        var text = "$" + shownChips;
        var color = shownChips < Chips ? Color.White : Gold;
        TinyFont.Draw(d, 1, 1, color, text);
    }

    // Bet spots: an oval on the felt with the stake stacked on it and the amount beside it.
    private void DrawSpots(IDisplay d)
    {
        var count = Math.Max(1, hands.Count);
        for (var i = 0; i < count; i++)
        {
            var (cx, _) = SpotCentre(i, count);
            var x = (int)cx;
            if (Phase is BlackjackPhase.Bet or BlackjackPhase.Shuffle || spot[i] > 0)
            {
                for (var k = -5; k <= 5; k++)
                {
                    var dy = Math.Abs(k) >= 4 ? 0 : 1;
                    d.SetPixel(x + k, SpotY - 1 - dy, ColorFx.Dim(SpotLine, 0.6f));
                    if (dy == 1) d.SetPixel(x + k, SpotY + 1, ColorFx.Dim(SpotLine, 0.6f));
                }
            }
            if (spot[i] <= 0) continue;
            var stacks = (Chips_Count(spot[i]) + Core.Cards.Chips.MaxStack - 1) / Core.Cards.Chips.MaxStack;
            var w = stacks * 6 - 1;
            Core.Cards.Chips.DrawStack(d, x - w / 2, SpotY, spot[i]);
            var label = spot[i].ToString();
            var rightSide = count == 1 || i == 1;
            var lx = rightSide ? x + w / 2 + 3 : x - w / 2 - 3 - TinyFont.Width(label);
            var bet = Phase == BlackjackPhase.Bet && !Busy;
            TinyFont.Draw(d, lx, SpotY - 5, bet ? Color.White : ColorFx.Dim(Ink, 0.8f), label);
            if (bet)
            {
                // Arrows say the stick changes it.
                var ax = rightSide ? lx + TinyFont.Width(label) + 2 : lx - 4;
                var pulse = step / 8 % 2 == 0 ? Muted : ColorFx.Dim(Muted, 0.6f);
                d.SetPixel(ax + 1, SpotY - 7, pulse);
                d.SetPixel(ax, SpotY - 6, pulse); d.SetPixel(ax + 2, SpotY - 6, pulse);
                d.SetPixel(ax, SpotY + 0, pulse); d.SetPixel(ax + 2, SpotY + 0, pulse);
                d.SetPixel(ax + 1, SpotY + 1, pulse);
            }
        }
    }

    private static int Chips_Count(int amount) => Core.Cards.Chips.Break(amount).Count;

    private void DrawDealer(IDisplay d)
    {
        for (var j = 0; j < dealerViews.Count; j++)
        {
            var v = dealerViews[j];
            var lift = j == 1 && step < peekUntil && v.FlipAt < 0 ? 2 : 0;
            DrawCard(d, v, 1, -lift);
            if (lift > 0 && step / 3 % 2 == 0)
            {
                // A glint under the lifted corner.
                d.SetPixel((int)v.X + 1, (int)v.Y + CardArt.Height - 2, Color.White);
            }
        }
        var visible = dealerViews.Where(Shown).Select(v => v.Card).ToList();
        if (visible.Count == 0) return;
        var h = new Hand { Done = dealer.Done && visible.Count == dealer.Cards.Count };
        h.Cards.AddRange(visible);
        TinyFont.DrawCentered(d, 31, DealerTotalY, TotalColor(h), h.Describe(dealer: true));
    }

    private void DrawHand(IDisplay d, int i)
    {
        var active = Phase != BlackjackPhase.Play || hands.Count == 1 || i == Active;
        var dim = active ? 1f : 0.45f;
        foreach (var v in handViews[i]) DrawCard(d, v, dim);

        var visible = handViews[i].Where(Shown).Select(v => v.Card).ToList();
        if (visible.Count == 0) return;
        var h = new Hand { FromSplit = hands[i].FromSplit };
        h.Cards.AddRange(visible);
        var (cx, _) = HandCentre(i);
        var color = TotalColor(h);
        if (Phase == BlackjackPhase.Play && i == Active && hands.Count > 1 && step / 8 % 2 == 0)
        {
            // The hand in play has a marker under its total.
            var w = TinyFont.Width(h.Describe()) + 2;
            for (var k = 0; k < w; k++) d.SetPixel((int)cx - w / 2 + k, TotalY + 6, Gold);
        }
        var text = h.Describe();
        if (text == "BJ" && hands.Count == 1) text = "BLACKJACK";
        switch (hands[i].Result)
        {
            // Once settled, the hand says how it went.
            case HandResult.Win: (text, color) = ("WIN", Color.FromArgb(90, 255, 120)); break;
            case HandResult.Lose: (text, color) = ("LOSE", Color.FromArgb(255, 90, 80)); break;
            case HandResult.Push: (text, color) = ("PUSH", Muted); break;
        }
        TinyFont.DrawCentered(d, (int)cx, TotalY, ColorFx.Dim(color, Math.Max(dim, 0.6f)), text);
    }

    private static Color TotalColor(Hand h) =>
        h.IsBust ? Color.FromArgb(255, 70, 50) : h.Total == 21 ? Gold : Ink;

    private void DrawCard(IDisplay d, CardView v, float dim, int dy = 0)
    {
        int x = (int)MathF.Round(v.X), y = (int)MathF.Round(v.Y) + dy;
        Color? tint = v.RedUntil > step ? Color.FromArgb(200, 30, 20) : null;
        var glint = v.GlintAt >= 0 && step >= v.GlintAt && step - v.GlintAt < 22 ? step - v.GlintAt : -1;
        if (v.Sideways)
        {
            // A doubled card lies across, and turns over as it lands.
            CardArt.DrawSideways(d, x, y, v.Card, faceUp: Shown(v), dim: dim, tint: tint);
            return;
        }
        if (v.FlipAt >= 0 && step < v.FlipAt + FlipSteps && step >= v.FlipAt)
            CardArt.DrawFlip(d, x, y, v.Card, (step - v.FlipAt) / (float)FlipSteps, dim);
        else
            CardArt.Draw(d, x, y, v.Card, faceUp: v.FlipAt >= 0 && step >= v.FlipAt, dim: dim, glint: glint, tint: tint);
    }

    // The bottom line: what the buttons do right now, in their colours.
    private void DrawLegend(IDisplay d)
    {
        switch (Phase)
        {
            case BlackjackPhase.Bet when !Busy:
                TinyFont.Draw(d, 1, LegendY, Muted, "BET");
                var dealColor = step / 10 % 2 == 0 ? LegendColors[0] : ColorFx.Dim(LegendColors[0], 0.6f);
                TinyFont.Draw(d, 64 - TinyFont.Width("DEAL") - 1, LegendY, dealColor, "DEAL");
                TinyFont.DrawCentered(d, 32, LegendY, ColorFx.Dim(Muted, 0.55f), $"HAND {HandsPlayed + 1}");
                break;
            case BlackjackPhase.Play when !Busy:
                Word(d, 1, "HIT", 0, CanHit);
                Word(d, 17, "STD", 1, CanStand);
                Word(d, 33, "DBL", 2, CanDouble);
                Word(d, 49, "SPL", 3, CanSplit);
                break;
            case BlackjackPhase.Over:
                break;
            default:
                TinyFont.DrawCentered(d, 32, LegendY, ColorFx.Dim(Muted, 0.55f), $"HAND {HandsPlayed}");
                break;
        }
    }

    private static void Word(IDisplay d, int x, string text, int colour, bool on) =>
        TinyFont.Draw(d, x, LegendY, on ? LegendColors[colour] : ColorFx.Dim(LegendColors[colour], 0.18f), text);

    // The opening: two half-decks riffle together and the shoe is loaded.
    private void DrawShuffle(IDisplay d)
    {
        var t = step - phaseAt;
        TinyFont.DrawCentered(d, 32, 6, Gold, "BLACKJACK");
        DrawArc(d, "PAYS 3 TO 2", 50, FeltPrint);
        const int cards = 16;
        float lx = 12, rx = 43, cx = 27.5f, py = 24;
        var launched = Math.Clamp((t - 6) / 2, 0, cards);
        if (t < 46)
        {
            // What's left in each half.
            var leftLeft = (cards - launched + 1) / 2;
            var rightLeft = (cards - launched) / 2;
            for (var k = 0; k < Math.Min(3, leftLeft); k++) CardArt.Draw(d, (int)lx - k, (int)py - k, null, faceUp: false);
            for (var k = 0; k < Math.Min(3, rightLeft); k++) CardArt.Draw(d, (int)rx + k, (int)py - k, null, faceUp: false);
            // The centre pile.
            var landed = Math.Clamp((t - 12) / 2, 0, cards);
            for (var k = 0; k < Math.Min(4, landed); k++) CardArt.Draw(d, (int)cx - 4, (int)py - k / 2, null, faceUp: false);
            // Cards in the air.
            for (var k = 0; k < cards; k++)
            {
                var f = (t - 6 - 2 * k) / 6f;
                if (f is <= 0 or >= 1) continue;
                var from = k % 2 == 0 ? lx : rx;
                var x = from + (cx - 4 - from) * f;
                var y = py - MathF.Sin(f * MathF.PI) * 6;
                CardArt.Draw(d, (int)x, (int)y, null, faceUp: false, squash: 0.7f + 0.3f * MathF.Abs(1 - 2 * f));
            }
        }
        else
        {
            // The pile slides into the shoe.
            var f = Math.Clamp((t - 46) / 12f, 0, 1);
            f = 1 - (1 - f) * (1 - f);
            var x = cx - 4 + (ShoeX - (cx - 4)) * f;
            var y = py + (ShoeY - py) * f;
            if (f < 1) CardArt.Draw(d, (int)x, (int)y, null, faceUp: false);
            DrawShoe(d);
            TinyFont.DrawCentered(d, 32, 30, Ink, "ONE SHOE");
            TinyFont.DrawCentered(d, 32, 38, Gold, $"${StartChips} TO PLAY");
        }
    }

    private void DrawOver(IDisplay d)
    {
        var t = step - phaseAt;
        var h = Math.Min(36, t * 3);
        var top = 30 - h / 2;
        d.DrawRectangle(4, top, 56, h, Color.FromArgb(10, 10, 14), Color.FromArgb(10, 10, 14));
        for (var x = 4; x < 60; x++)
        {
            d.SetPixel(x, top, ColorFx.Dim(Gold, 0.6f));
            d.SetPixel(x, top + h - 1, ColorFx.Dim(Gold, 0.6f));
        }
        if (h < 36) return;
        var up = Chips >= StartChips;
        TinyFont.DrawCentered(d, 32, 16, up ? Gold : Color.FromArgb(255, 90, 80), overTitle);
        var money = "$" + shownChips;
        TinyFont.DrawCentered(d, 32, 25, Color.White, money, scale: money.Length <= 4 ? 2 : 1);
        var diff = Chips - StartChips;
        var sign = diff > 0 ? "+" : diff < 0 ? "-" : "";
        TinyFont.DrawCentered(d, 32, 39, diff >= 0 ? Color.FromArgb(90, 255, 120) : Color.FromArgb(255, 90, 80),
            $"{sign}{Math.Abs(diff)} IN {HandsPlayed}");
        if (t > OverMinSteps && t / 10 % 2 == 0) TinyFont.Draw(d, 64 - TinyFont.Width("OK") - 6, 45, LegendColors[0], "OK");
    }
}
