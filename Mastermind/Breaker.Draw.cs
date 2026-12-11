using Core.Sounds;
using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace Mastermind;

/// <summary>How the draft row is shown.</summary>
internal enum DraftView
{
    /// <summary>The guess being edited, with its cursor.</summary>
    Edit,
    /// <summary>The secret, uncovered peg by peg from the given step.</summary>
    Secret,
    /// <summary>A code being set in secret: blanks, except the peg just changed or while peeking.</summary>
    Hidden,
    /// <summary>Nothing to edit: the player is out and waiting.</summary>
    Waiting,
}

internal sealed partial class Breaker
{
    public static readonly Color ExactPin = Color.White;
    public static readonly Color NearPin = Color.FromArgb(255, 160, 32);
    public static readonly Color Rail = Color.FromArgb(28, 46, 66);
    public static readonly Color Ink = Color.FromArgb(150, 172, 190);
    public static readonly Color Danger = Color.FromArgb(255, 48, 48);
    public static readonly Color Gold = Color.FromArgb(255, 200, 40);

    // Layout, set by the game for the seat this board is drawn in.
    public int BoardX { get; set; } = 2;
    public int BoardTop { get; set; } = 9;
    public int DraftX { get; set; } = 2;
    public int DraftY { get; set; } = 51;
    public const int DraftPitch = 7;

    public int PegPitch => V.Pegs <= 4 ? 5 : 4;
    public int RowPitch => V.Clues == ClueStyle.Spot ? 5 : 4;
    public int ClueX => BoardX + (V.Pegs - 1) * PegPitch + 4;
    public int RowY(int row) => BoardTop + row * RowPitch;
    public int DraftPegX(int i) => DraftX + i * DraftPitch;

    /// <summary>Where the k-th clue pin of a row sits: classic pins in a little block, spot marks under their peg.</summary>
    public (int X, int Y) PinAt(int row, int k)
    {
        var y = RowY(row);
        if (V.Clues == ClueStyle.Spot) return (BoardX + k * PegPitch + 1, y + 3);
        var cols = (V.Pegs + 1) / 2;
        return (ClueX + k % cols * 2, y + k / cols * 2);
    }

    /// <summary>Sparks where pins land this step: a puff of white for each exact one, amber for near.</summary>
    public void LandPins(int step)
    {
        var row = Last;
        if (row == null) return;
        for (var k = 0; k < V.Pegs; k++)
        {
            if (row.ClueAt(k) != step) continue;
            var kind = V.Clues == ClueStyle.Spot ? row.Spot[k] : row.PinKind(k);
            if (kind == MmRules.Miss) continue;
            Sfx.Play(Sfx.Tick, 0.9f, kind == MmRules.Exact ? 1.6f : 1.1f);
            var (x, y) = PinAt(Rows.Count - 1, k);
            Fx.Burst(x - 1, y - 1, 3, 2, kind == MmRules.Exact ? ExactPin : NearPin, kind == MmRules.Exact ? 4 : 2);
        }
    }

    public void DrawBoard(IDisplay d, int step, Color accent, bool editing)
    {
        for (var r = 0; r < V.Rows; r++)
        {
            var y = RowY(r);
            if (r < Rows.Count)
            {
                DrawRow(d, step, r, Rows[r]);
                continue;
            }
            var next = r == Rows.Count && editing;
            var last = r == V.Rows - 1;
            var socket = next && last ? ColorFx.Pulse(Danger, ColorFx.Dim(Danger, 0.35f), step, 5) : PegArt.Socket;
            for (var i = 0; i < V.Pegs; i++) d.SetPixel(BoardX + i * PegPitch + 1, y + 1, socket);
            if (next) d.DrawLine(BoardX - 2, y, BoardX - 2, y + 2, last ? socket : accent);
        }
    }

    private void DrawRow(IDisplay d, int step, int r, Row row)
    {
        var y = RowY(r);
        var t = step - row.At;
        var shimmer = row.Solved && step >= row.DoneAt && step - row.DoneAt < 18 && (step - row.DoneAt) / 3 % 2 == 0;
        for (var i = 0; i < V.Pegs; i++)
        {
            var x = BoardX + i * PegPitch;
            var py = y;
            // Each peg flies up from the draft, a step behind the one before.
            var flight = Math.Clamp((t - i * 0.6f) / Row.Fly, 0f, 1f);
            if (flight < 1f)
            {
                var ease = 1 - (1 - flight) * (1 - flight);
                x = (int)MathF.Round(DraftPegX(i) + 1 + (x - DraftPegX(i) - 1) * ease);
                py = (int)MathF.Round(DraftY + 1 + (y - DraftY - 1) * ease);
            }
            if (shimmer) d.DrawRectangle(x, py, 3, 3, Color.White, Color.White);
            else PegArt.Draw(d, x, py, row.Pegs[i], 3);
        }

        for (var k = 0; k < V.Pegs; k++)
        {
            var (px, py) = PinAt(r, k);
            var landed = step >= row.ClueAt(k);
            var kind = V.Clues == ClueStyle.Spot ? row.Spot[k] : row.PinKind(k);
            var fresh = landed && step - row.ClueAt(k) < 3;
            if (V.Clues == ClueStyle.Spot)
            {
                if (!landed || kind == MmRules.Miss) d.SetPixel(px, py, Rail);
                else
                {
                    var color = kind == MmRules.Exact ? ExactPin : NearPin;
                    if (kind == MmRules.Exact) d.DrawLine(px - 1, py, px + 1, py, color);
                    else d.SetPixel(px, py, color);
                    if (fresh) d.DrawLine(px - 1, py, px + 1, py, Color.White);
                }
            }
            else
            {
                var color = !landed || kind == MmRules.Miss ? Rail : kind == MmRules.Exact ? ExactPin : NearPin;
                d.SetPixel(px, py, fresh && kind != MmRules.Miss ? Color.White : color);
            }
        }
    }

    /// <summary>The big pegs at the bottom: the draft being edited, or the secret uncovered.</summary>
    public void DrawDraft(IDisplay d, int step, Color accent, DraftView view, int revealFrom = 0, bool peek = false)
    {
        for (var i = 0; i < V.Pegs; i++)
        {
            var x = DraftPegX(i);
            var y = DraftY;
            switch (view)
            {
                case DraftView.Secret:
                {
                    var at = revealFrom + i * 5;
                    if (step < at) PegArt.DrawHidden(d, x, y, 5, Rail);
                    else
                    {
                        // Each peg drops in with a white flash.
                        PegArt.Draw(d, x, y, Secret.Length > i ? Secret[i] : null, 5);
                        if (step - at < 2) d.DrawRectangle(x, y, 5, 5, Color.White);
                    }
                    break;
                }
                case DraftView.Hidden:
                {
                    var showing = peek || i == Cursor && step - TouchedAt < 12;
                    if (Draft[i] == null) PegArt.Draw(d, x, y, null, 5);
                    else if (showing) PegArt.Draw(d, x, y, Draft[i], 5);
                    else PegArt.DrawHidden(d, x, y, 5, Locked ? accent : Ink);
                    break;
                }
                case DraftView.Waiting:
                    PegArt.DrawHidden(d, x, y, 5, Rail);
                    break;
                default:
                {
                    var gap = Draft[i] == null && step - FillFlashAt < 24 && (step - FillFlashAt) / 3 % 2 == 0;
                    if (gap) d.DrawRectangle(x, y, 5, 5, NearPin);
                    else PegArt.Draw(d, x, y, Draft[i], 5);
                    break;
                }
            }
        }

        if (view is DraftView.Edit or DraftView.Hidden && !(view == DraftView.Hidden && Locked))
        {
            // The caret under the peg being edited; it jolts sideways when a press can't do anything.
            var jolt = step - BumpAt < 6 ? (step - BumpAt) % 2 == 0 ? 1 : -1 : 0;
            var x = DraftPegX(Cursor) + jolt;
            var color = step - FillFlashAt < 24 ? NearPin : step - BumpAt < 6 ? Danger : accent;
            d.DrawLine(x, DraftY + 6, x + 4, DraftY + 6, color);
        }
    }

    /// <summary>
    /// Solo's side panel: how many codes the clues still allow, a bar that fills as that number falls,
    /// and with intel on, a heat map of which colours can still sit in each slot.
    /// </summary>
    public void DrawIntel(IDisplay d, int step, Color accent, int left, int top, int width, int charges)
    {
        var row = Last;
        var landing = row != null && step < row.DoneAt;
        var count = Space.Count;
        if (row != null && landing) count = row.Before;
        else if (row != null && step < row.DoneAt + Row.CountSteps)
        {
            // Roll the number down geometrically, so a big cut reads as a big drop.
            var f = (step - row.DoneAt) / (float)Row.CountSteps;
            count = (int)MathF.Round(MathF.Exp(MathF.Log(row.Before) + (MathF.Log(Math.Max(1, row.After)) - MathF.Log(row.Before)) * f));
            if (row.After == 0) count = 0;
        }

        var right = left + width - 1;
        var text = count.ToString();
        var one = count == 1 && !landing;
        var numberColor = one ? ColorFx.Pulse(Gold, Color.White, step, 6) : Color.White;
        TinyFont.Draw(d, right + 1 - TinyFont.Width(text), top, numberColor, text);
        if (TinyFont.Width(text) + TinyFont.Width("LEFT") + 2 <= width)
            TinyFont.Draw(d, left, top, Ink, "LEFT");

        // The bar fills as the codes run out: log scale, full at one.
        var total = Space.Total;
        var fill = count <= 1 ? 1f : 1f - MathF.Log(count) / MathF.Log(total);
        var filled = (int)MathF.Round(fill * width);
        d.DrawLine(left, top + 6, right, top + 6, Rail);
        if (filled > 0) d.DrawLine(left, top + 6, left + filled - 1, top + 6, one ? Gold : accent);

        // The heat map: a row per colour, a column per slot.
        var heat = landing ? row!.HeatBefore : null;
        var gridTop = top + 9;
        var pitch = V.Colors > 6 ? 4 : 5;
        // Each slot's cells are lit against that slot's likeliest colour, so the map has contrast
        // even early on, when every colour is still about as likely as any other.
        Span<int> slotMax = stackalloc int[MmRules.MaxPegs];
        for (var s = 0; s < V.Pegs; s++)
        for (var c = 0; c < V.Colors; c++)
            slotMax[s] = Math.Max(slotMax[s], heat != null ? heat[Possibilities.HeatIndex(s, c)] : Space.Heat(s, c));
        for (var c = 0; c < V.Colors; c++)
        {
            var y = gridTop + c * pitch;
            PegArt.Draw(d, left, y, c, 3);
            for (var s = 0; s < V.Pegs; s++)
            {
                var x = left + 5 + s * 4;
                if (!Intel)
                {
                    d.SetPixel(x + 1, y + 1, PegArt.Socket);
                    continue;
                }
                var n = heat != null ? heat[Possibilities.HeatIndex(s, c)] : Space.Heat(s, c);
                var shown = heat != null ? row!.Before : Space.Count;
                if (n == 0)
                {
                    // Freshly ruled out: a red cross that fades.
                    var gone = row != null && !landing && step - row.DoneAt < 18 && row.HeatBefore[Possibilities.HeatIndex(s, c)] > 0;
                    if (gone)
                    {
                        var red = ColorFx.Dim(Danger, 1f - (step - row!.DoneAt) / 18f);
                        d.SetPixel(x, y, red); d.SetPixel(x + 2, y, red); d.SetPixel(x + 1, y + 1, red);
                        d.SetPixel(x, y + 2, red); d.SetPixel(x + 2, y + 2, red);
                    }
                    continue;
                }
                var share = shown == 0 ? 0 : n / (float)shown;
                var likely = n / (float)slotMax[s];
                var color = ColorFx.Dim(PegArt.Colors[c], 0.08f + 0.92f * likely * likely);
                d.DrawRectangle(x, y, 3, 3, color, color);
                if (share >= 1f) d.SetPixel(x + 1, y + 1, ColorFx.Twinkle(step, s * 7 + c, 30, 4) ? Color.White : color);
            }
        }
        // A tick over the slot the cursor is on, so the map lines up with the draft.
        if (Intel) d.DrawLine(left + 5 + Cursor * 4, gridTop - 2, left + 7 + Cursor * 4, gridTop - 2, accent);

        // Intel switching on sweeps down the map.
        if (Intel && step - IntelAt < 14)
        {
            var sy = gridTop + (step - IntelAt) * (V.Colors * pitch) / 14;
            d.DrawLine(left + 4, sy, right, sy, Color.FromArgb(120, 190, 255));
        }

        var hintY = gridTop + V.Colors * pitch;
        if (Intel)
        {
            if (DraftFull)
            {
                var live = DraftLive;
                TinyFont.Draw(d, left, hintY, live ? Color.FromArgb(70, 230, 110) : Danger, live ? "LIVE" : "DEAD");
            }
            else TinyFont.Draw(d, left, hintY, ColorFx.Dim(Ink, 0.6f), "SCAN");
        }
        else if (charges > 0)
        {
            TinyFont.Draw(d, left, hintY, Color.FromArgb(80, 150, 255), $"INTEL {Math.Min(charges, 9)}");
        }
    }

    public void DrawEffects(IDisplay d)
    {
        foreach (var ring in Rings) ring.Draw(d);
        Fx.Draw(d);
        Pops.Draw(d);
    }

    /// <summary>A soft wash of colour behind this seat's board, for a crack or a lockout.</summary>
    public void DrawFlash(IDisplay d, int step, int width)
    {
        var t = step - FlashFrom;
        if (t < 0 || t >= FlashSteps) return;
        var color = ColorFx.Dim(FlashColor, 0.35f * (1f - t / (float)FlashSteps));
        d.DrawRectangle(0, 0, width, 64, color, color);
    }
}
