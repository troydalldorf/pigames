using System.Drawing;
using Core.Display;
using Core.Fonts;

namespace DeadMansDice;

public partial class DeadMansDiceGame
{
    private static readonly Color Ink = Color.FromArgb(243, 236, 216), Dim = Color.FromArgb(85, 112, 106);
    private static readonly Color Red = Color.FromArgb(255, 70, 50), Green = Color.FromArgb(62, 224, 112), Blue = Color.FromArgb(74, 160, 255);
    private static readonly Color Gold = Color.FromArgb(255, 200, 60), Bone = Color.FromArgb(233, 223, 196), Pip = Color.FromArgb(38, 16, 12);
    private static readonly Color Blood = Color.FromArgb(74, 15, 20), Cup = Color.FromArgb(130, 60, 30), Band = Color.FromArgb(210, 150, 50);
    private static readonly Color Panel = Color.FromArgb(6, 14, 14), Night = Color.FromArgb(4, 16, 18);
    private static readonly Color[] SeatColor = { Green, Color.FromArgb(143, 224, 176), Color.FromArgb(255, 154, 74), Color.FromArgb(215, 155, 255) };

    private static readonly int[] FaceX = { 0, 1, 23, 45 };
    private static readonly int[] RevealOrder = { 1, 2, 3, 0 };
    private static readonly float[] WoodGrain = MakeGrain();

    private static readonly (int X, int Y)[][] Pips =
    {
        Array.Empty<(int, int)>(), Array.Empty<(int, int)>(),
        new[] { (0, 0), (2, 2) }, new[] { (0, 0), (1, 1), (2, 2) }, new[] { (0, 0), (2, 0), (0, 2), (2, 2) },
        new[] { (0, 0), (2, 0), (1, 1), (0, 2), (2, 2) }, new[] { (0, 0), (2, 0), (0, 1), (2, 1), (0, 2), (2, 2) },
    };

    private static readonly string[] BigSkull = { ".XXXXXX.", "XXXXXXXX", "X..XX..X", "X..XX..X", "XXX..XXX", ".XXXXXX.", "..XXXX..", "..X..X.." };
    private static readonly string[] SmallSkull = { "XXXXX", "X.X.X", "XXXXX", ".X.X." };

    private LitInk? ink;

    /// <summary>Lets <see cref="TinyFont"/> write onto the lit canvas.</summary>
    private sealed class LitInk : IDisplay
    {
        private readonly LitCanvas canvas;
        public LitInk(LitCanvas canvas) => this.canvas = canvas;
        public int Width => 64;
        public int Height => 64;
        public void Clear() => canvas.Clear();
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color color) => canvas.Set(x, y, color);
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) => throw new NotSupportedException();
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) => throw new NotSupportedException();
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
        {
            for (var j = 0; j < height; j++)
            for (var i = 0; i < width; i++) canvas.Set(x + i, y + j, color);
        }
    }

    // ---------- Pieces ----------

    private void Dot(int x, int y, Color c, float k = 1) => canvas.Set(x, y, c.R / 255f * k, c.G / 255f * k, c.B / 255f * k);

    private void Box(int x, int y, int w, int h, Color c, float k = 1)
    {
        for (var j = 0; j < h; j++)
        for (var i = 0; i < w; i++) Dot(x + i, y + j, c, k);
    }

    private static Color Scale(Color c, float k) =>
        Color.FromArgb((int)Math.Min(255, c.R * k), (int)Math.Min(255, c.G * k), (int)Math.Min(255, c.B * k));

    private void Text(string s, int x, int y, Color c, float k = 1, int scale = 1) => TinyFont.Draw(ink!, x, y, Scale(c, k), s, scale);
    private void Middle(string s, int y, Color c, float k = 1, int scale = 1) =>
        Text(s, (int)Math.Round((64 - TinyFont.Width(s, scale)) / 2.0, MidpointRounding.AwayFromZero), y, c, k, scale);
    private void Right(string s, int right, int y, Color c, float k = 1) => Text(s, right - TinyFont.Width(s), y, c, k);

    /// <summary>A die, 10×10 or 7×7. A one shows its skull on dark red.</summary>
    private void Die(int x, int y, int value, bool big, Color color, float k = 1)
    {
        var size = big ? 10 : 7;
        var skull = value == DiceTable.Skull;
        for (var j = 0; j < size; j++)
        for (var i = 0; i < size; i++)
        {
            // Corners are dimmed, not cut away: a dark corner runs into the pip beside it.
            var corner = i % (size - 1) == 0 && j % (size - 1) == 0;
            var edge = corner ? 0.45f : skull ? 1 : j == size - 1 ? 0.55f : i == size - 1 ? 0.7f : 1;
            Dot(x + i, y + j, skull ? Blood : color, k * edge);
        }
        if (skull)
        {
            var art = big ? BigSkull : SmallSkull;
            for (var j = 0; j < art.Length; j++)
            for (var i = 0; i < art[j].Length; i++)
                if (art[j][i] == 'X') Dot(x + 1 + i, y + (big ? 1 : 2) + j, color, k);
            return;
        }
        foreach (var (px, py) in Pips[value])
            if (big) Box(x + 1 + px * 3, y + 1 + py * 3, 2, 2, Pip);
            else Dot(x + 1 + px * 2, y + 1 + py * 2, Pip);
    }

    private static int BidWidth(int count) => TinyFont.Width(count.ToString(), 2) + 13;

    private void DrawBid(int x, int y, int count, int face, Color color, float k = 1)
    {
        Text(count.ToString(), x, y, color, k, 2);
        Die(x + BidWidth(count) - 10, y, face, true, Bone, k);
    }

    private float Flicker(int i) => 0.86f + 0.14f * MathF.Sin(time * 9 + i * 2.4f) * MathF.Sin(time * 5.3f + i);

    private static float[] MakeGrain()
    {
        var grain = new float[64 * 64];
        var speck = new Random(64);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var n = (float)speck.NextDouble() * 0.15f;
            grain[y * 64 + x] = y < 23
                ? x % 11 == 0 ? 0.35f : 0.8f + 0.2f * MathF.Sin(y * 0.7f + x / 11 * 2) + n
                : (y - 23) % 10 == 0 ? 0.4f : 0.8f + 0.2f * MathF.Sin(x * 0.35f + (y - 23) / 10 * 3) + n;
        }
        return grain;
    }

    private void Wood()
    {
        var wall = Color.FromArgb(24, 46, 48);
        var table = Color.FromArgb(62, 30, 18);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++) Dot(x, y, y < 23 ? wall : table, WoodGrain[y * 64 + x]);
        Box(0, 22, 64, 1, Color.FromArgb(120, 66, 34));
    }

    // ---------- Screens ----------

    public void Draw(IDisplay display)
    {
        ink ??= new LitInk(canvas);
        canvas.Clear();
        switch (Phase)
        {
            case DicePhase.Title: DrawTitle(); break;
            case DicePhase.Ending: DrawEnding(); break;
            case DicePhase.Reveal or DicePhase.Settled: DrawReveal(); break;
            default: DrawTable(); break;
        }
        var screen = new OffsetDisplay(display);
        shake.Apply(screen);
        canvas.Present(screen);
    }

    private void DrawTitle()
    {
        Ship();
        Box(0, 44, 64, 20, Night);
        Middle("DEAD MAN'S", 1, Ink);
        Middle("DICE", 8, Red, 1, 2);
        Middle(Level == DiceLevel.Hard ? "< HARD >" : "< EASY >", 47, Level == DiceLevel.Hard ? Red : Green);
        if (time % 1 < 0.7f) Middle("GREEN TO START", 56, Ink, 0.8f);
    }

    private void DrawEnding()
    {
        Ship();
        if (Won) fireworks.Draw(new Sparkle(canvas));
        Box(0, 44, 64, 20, Night);
        Middle(Won ? "YOU OUTLIED" : "YOUR LAST LIGHT", 47, Won ? Gold : Red);
        Middle(Won ? "THE DEAD" : "GOES OUT: " + (Place == 4 ? "4TH" : Place == 3 ? "3RD" : "2ND"), 55, Ink);
    }

    /// <summary>Fireworks paint whole pixels; here they add their light to the sky instead of replacing it.</summary>
    private sealed class Sparkle : IDisplay
    {
        private readonly LitCanvas canvas;
        public Sparkle(LitCanvas canvas) => this.canvas = canvas;
        public int Width => 64;
        public int Height => 44;
        public void Clear() { }
        public void Update(int? frameIntervalMs) { }
        public void SetPixel(int x, int y, Color c) => canvas.Add(x, y, c.R / 255f, c.G / 255f, c.B / 255f);
        public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
        public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
        public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }
    }

    private void Ship()
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++) canvas.Set(x, y, (6 + y * 0.16f) / 255f, (24 + y * 0.47f) / 255f, (34 + y * 0.41f) / 255f);
        for (var y = 0; y < 26; y++)
        for (var x = 0; x < 26; x++)
        {
            var d = MathF.Sqrt((x - 13) * (x - 13) + (y - 13) * (y - 13));
            if (d < 9) Dot(x + 35, y + 3, Color.FromArgb(214, 232, 206), 0.85f - 0.02f * (x - y));
            else if (d < 13) canvas.Add(x + 35, y + 3, 0.35f * (13 - d) / 9, 0.5f * (13 - d) / 9, 0.43f * (13 - d) / 9);
        }
        var bob = (int)MathF.Round(MathF.Sin(time * 1.1f));
        var hull = Color.FromArgb(5, 14, 16);
        Box(24, 10 + bob, 1, 27, hull);
        Box(40, 6 + bob, 1, 31, hull);
        Box(52, 13 + bob, 1, 23, hull);
        var sail = Color.FromArgb(24, 74, 70);
        foreach (var (x, y, h) in new[] { (24, 13, 9), (24, 24, 9), (40, 9, 10), (40, 21, 11), (52, 16, 8), (52, 26, 7) })
            for (var j = 0; j < h; j++)
            {
                var w = 3 + (int)MathF.Round(j * 0.55f);
                for (var i = -w; i < w; i++)
                    if (!((i * 7 + j * 5 + x) % 13 == 0 && j > h / 2))   // Torn near the foot.
                        Dot(x + i, y + bob + j, sail, 0.7f + 0.4f * (i + w) / (2 * w));
            }
        for (var j = 0; j < 8; j++) Box(12 + j, 36 + bob + j, 48 - (int)(j * 1.6f), 1, hull);
        Box(8, 35 + bob, 8, 1, hull);
        foreach (var x in new[] { 24, 32, 40, 48 })
        {
            Box(x, 39 + bob, 2, 2, Color.FromArgb(255, 190, 80), Flicker(x));
            canvas.Glow(x + 0.5f, 39.5f + bob, 4, 0.5f, 0.28f, 0.08f, Flicker(x));
        }
    }

    private void DrawTable()
    {
        Wood();
        var yourTurn = YourTurn;
        var active = Phase switch
        {
            DicePhase.Roll => -1,
            DicePhase.Said when line != "" => lineBy,
            DicePhase.Said => 0,
            DicePhase.Accuse => Result!.Caller,
            _ => Table.Turn,
        };

        for (var seat = 1; seat < DiceTable.Seats; seat++)
        {
            var telling = Phase == DicePhase.Turn && active == seat && plan is { Tell: true } && phaseTime is > 0.35f and < 0.95f;
            var dx = seat == 2 && telling ? (int)MathF.Round(MathF.Sin(phaseTime * 45)) : 0;
            var dy = active == seat ? 0 : 1;
            var dead = Table.Left(seat) == 0;
            var tell = telling && (seat != 1 || (int)(phaseTime * 9) % 2 == 0);
            var blink = !dead && (time + seat * 1.7f) % 4.3f < 0.12f;
            for (var y = 0; y < Faces.Size; y++)
            for (var x = 0; x < Faces.Size; x++)
            {
                if (Faces.Pixel(seat, x, y, tell, blink) is not { } c) continue;
                if (dead)
                {
                    var g = (c.R + c.G + c.B) / 3;
                    c = Color.FromArgb(g / 4, g * 35 / 100, g * 2 / 5);
                }
                Dot(FaceX[seat] + x + dx, y + dy, c);
            }
        }

        // Each die still owned is a candle, so the room darkens as they're lost.
        canvas.BeginLight(0.2f, 0.25f, 0.3f);
        for (var seat = 1; seat < DiceTable.Seats; seat++)
            for (var i = 0; i < Table.Left(seat); i++)
            {
                var k = 0.2f * Flicker(seat * 5 + i);
                canvas.Light(CandleX(seat, i), 18, 15, 1.5f * k, k, 0.5f * k);
            }
        var mine = 0.3f + 0.13f * Table.Left(0);
        canvas.Light(32, 50, 46, 1.2f * mine, 0.9f * mine, 0.6f * mine);
        if (active > 0) canvas.Light(FaceX[active] + 9, 8, 17, 1.1f, 1.1f, 1.05f);
        canvas.ApplyLight();

        for (var seat = 1; seat < DiceTable.Seats; seat++)
            for (var i = 0; i < Table.Left(seat); i++)
            {
                var x = CandleX(seat, i);
                Box(x, 20, 1, 2, Bone, 0.8f);
                Dot(x, 19, Color.FromArgb(255, 200, 70), Flicker(seat * 5 + i));
                Dot(x, 18, Color.FromArgb(255, 110, 30), 0.8f * Flicker(seat + i));
            }

        Box(0, 23, 64, 7, Panel);
        DrawStrip(yourTurn);

        if (yourTurn && Table.CanRaise)
        {
            var w = BidWidth(SelCount);
            var x = Table.Standing != null ? 62 - w : 32 - w / 2;
            if (Table.Standing is { } bid)
            {
                DrawBid(2, 32, bid.Count, bid.Face, Ink, 0.55f);
                Text(">", (2 + BidWidth(bid.Count) + x - 3) / 2, 35, Dim);
            }
            DrawBid(x, 32, SelCount, SelFace, Green);
            if (time % 0.6f < 0.35f)
            {
                Dot(x + w - 5, 30, Green);
                Dot(x + w - 5, 43, Green);
            }
        }
        else if (Table.Standing is { } bid)
        {
            var pop = Phase == DicePhase.Said && phaseTime < 0.12f ? -1 : 0;
            DrawBid(32 - BidWidth(bid.Count) / 2, 32 + pop, bid.Count, bid.Face, SeatColor[bid.Seat]);
        }
        if (Phase == DicePhase.Accuse && phaseTime < 0.7f && (int)(phaseTime * 10) % 2 == 0)
        {
            Box(0, 23, 64, 1, Red);
            Box(0, 29, 64, 1, Red);
        }

        DrawYourDice(yourTurn);
        if (yourTurn) DrawButtons();
        else if (Phase is DicePhase.Turn or DicePhase.Said) Middle($"YOU {Table.Left(0)} DICE", 58, Dim, 0.8f);
    }

    private static int CandleX(int seat, int i) => FaceX[seat] + 3 + i * 3;

    private void DrawStrip(bool yourTurn)
    {
        if (Phase == DicePhase.Roll) Middle($"ROUND {Table.Round}", 24, Ink);
        else if (Phase != DicePhase.Turn)
        {
            if (line != "") Middle(line, 24, lineBy == 0 ? Red : SeatColor[lineBy]);
        }
        else if (!yourTurn) Middle($"{Table.InPlay} DICE" + "...."[..(1 + (int)(time * 3) % 3)], 24, Dim);
        else if (ShowOdds)
        {
            if (Table.Standing is { } bid) Text(Percent(bid.Count, bid.Face), 2, 24, Blue);
            if (Table.CanRaise) Right(Percent(SelCount, SelFace), 62, 24, Blue);
            Middle($"{Table.InPlay}D", 24, Dim);
        }
        else Middle(Table.CanRaise ? $"{Table.InPlay} DICE. BID?" : "YOU MUST CALL", 24, Ink);
    }

    private string Percent(int count, int face) => $"{Math.Round(DiceAi.Chance(Table, 0, count, face) * 100)}%";

    private void DrawYourDice(bool yourTurn)
    {
        if (Phase == DicePhase.Roll && phaseTime < CupDownAt + 0.1f)
        {
            var shaking = phaseTime < CupDownAt;
            var cx = 32 + (shaking ? (int)MathF.Round(MathF.Sin(phaseTime * 27) * 3) : 0);
            var cy = shaking ? 44 + (int)MathF.Round(MathF.Sin(phaseTime * 34) * 1.6f) : 45;
            for (var j = 0; j < 15; j++)
            {
                var w = 26 + j / 2;
                for (var i = 0; i < w; i++)
                    Dot(cx - w / 2 + i, cy + j, j is 3 or 4 ? Band : Cup, 0.45f + 0.6f * MathF.Sin(MathF.PI * (i + 0.5f) / w));
            }
            return;
        }
        var dice = Table.Dice(0);
        var x0 = 32 - (dice.Count * 12 - 2) / 2;
        for (var i = 0; i < dice.Count; i++)
        {
            var match = yourTurn && DiceTable.Matches(dice[i], SelFace);
            Die(x0 + i * 12, 45, dice[i], true, match ? Color.FromArgb(255, 220, 120) : Bone, yourTurn && !match ? 0.5f : 0.9f);
        }
    }

    private void DrawButtons()
    {
        var x = 2;
        foreach (var (label, color, on) in new[] { ("BID", Green, CanBid), ("LIAR", Red, CanCall), ("ODDS", Blue, true) })
        {
            Box(x, 59, 2, 3, color, on ? 1 : 0.25f);
            Text(label, x + 3, 58, Ink, on ? 0.9f : 0.25f);
            x += TinyFont.Width(label) + 6;
        }
    }

    private void DrawReveal()
    {
        Wood();
        canvas.BeginLight(0.2f, 0.25f, 0.3f);
        var glow = 0.6f * Flicker(1);
        canvas.Light(32, 22, 52, 1.3f * glow, 0.9f * glow, 0.6f * glow);
        canvas.ApplyLight();

        var settled = Phase == DicePhase.Settled;
        var lift = settled ? 1 : Math.Min(1, phaseTime / 0.55f);
        var lit = matches.Take(told).ToHashSet();
        for (var row = 0; row < RevealOrder.Length; row++)
        {
            var seat = RevealOrder[row];
            var y = 1 + row * 10;
            var dice = Table.Dice(seat);
            if (seat == 0) Text("YOU", 1, y + 1, Ink);
            else
                for (var j = 0; j < Faces.Size; j += 2)
                for (var i = 0; i < Faces.Size; i += 2)
                    if (Faces.Pixel(seat, i, j) is { } c) Dot(1 + i / 2, y - 1 + j / 2, c, dice.Count > 0 ? 0.9f : 0.2f);
            for (var i = 0; i < dice.Count; i++)
            {
                var x = 15 + i * 9;
                var on = lit.Contains((seat, i));
                Die(x, y, dice[i], false, on ? Gold : Bone, on ? 1 : 0.38f);
                var cup = (int)MathF.Round(7 * (1 - lift));
                if (cup == 0) continue;
                Box(x, y, 7, cup, Cup);
                Box(x, y + cup - 1, 7, 1, Band);
            }
        }

        var bid = Table.Standing!;
        Box(0, 41, 64, 23, Panel);
        Text("BID", 2, 44, Dim);
        DrawBid(1, 51, bid.Count, bid.Face, Ink, 0.9f);
        var found = told.ToString();
        if (!settled)
        {
            Text("FOUND", 42, 44, Dim);
            Text(found, 52 - TinyFont.Width(found, 2) / 2, 51, told >= bid.Count ? Green : Gold, 1, 2);
            return;
        }
        var result = Result!;
        Right(result.Holds ? "TRUE" : "LIE!", 62, 43, result.Holds ? Green : Red);
        if (phaseTime < 1.1f)
        {
            Right("FOUND", 62, 50, Dim);
            Right(found, 62, 57, told >= bid.Count ? Green : Gold);
        }
        else
        {
            Right(DiceAi.Characters[result.Loser].Short, 62, 50, result.Loser == 0 ? Ink : SeatColor[result.Loser]);
            Right("-1 DIE", 62, 57, Red);
        }
    }
}
