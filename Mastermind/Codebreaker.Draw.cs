using System.Drawing;
using Core;
using Core.Display;
using Core.Fonts;
using MastermindGame.Bits;

namespace Mastermind;

internal sealed partial class Codebreaker
{
    private static readonly Color Aqua = Color.FromArgb(48, 218, 210);
    private static readonly Color Pink = Color.FromArgb(255, 104, 170);
    private static readonly Color Rail = Color.FromArgb(30, 53, 72);
    private static readonly Color Socket = Color.FromArgb(70, 89, 104);
    private static readonly Color Ink = Color.FromArgb(178, 202, 216);
    private static readonly Color Exact = Color.White;
    private static readonly Color Misplaced = Color.FromArgb(255, 166, 52);
    private static readonly Color Send = Color.FromArgb(83, 239, 120);
    private static readonly Color Help = Color.FromArgb(100, 174, 255);

    // Three-pixel silhouettes stay distinct even in the ten-row history.
    private static readonly string[] Shapes =
    {
        "111101111", // white ring
        "010111010", // yellow cross
        "010111111", // orange triangle
        "111111111", // red block
        "101010101", // green X
        "111010111", // purple hourglass
    };

    public void Draw(IDisplay d, Code secret, GameOverState result, int seat)
    {
        var accent = seat == 2 ? Pink : Aqua;
        bool reveal = result != GameOverState.None;
        string heading = seat == 2 ? "P2" : "P1";
        if (reveal)
        {
            heading = result switch
            {
                GameOverState.Draw => "DRAW",
                GameOverState.EndOfGame => "LOCKED",
                _ when seat == 0 => "CRACKED",
                GameOverState.Player1Wins => "P1 WINS",
                _ => "P2 WINS"
            };
        }
        TinyFont.Draw(d, 1, 1, accent, heading);
        if (!reveal)
        {
            var attempt = $"{Math.Min(history.Count + 1, Attempts)}/{Attempts}";
            TinyFont.Draw(d, 31 - TinyFont.Width(attempt), 1, Ink, attempt);
        }
        d.DrawLine(0, 7, 30, 7, Rail);
        d.DrawLine(31, 0, 31, 63, Rail);

        if (!reveal && help && !Full)
        {
            DrawHelp(d);
            return;
        }

        if (history.Count == 0 && !reveal) DrawWelcome(d, seat, accent);
        else DrawHistory(d, accent, !reveal && !Full);
        d.DrawLine(0, 49, 30, 49, Rail);

        if (Full && !reveal)
        {
            TinyFont.DrawCentered(d, 15, 52, Ink, "OUT");
            TinyFont.DrawCentered(d, 15, 59, accent, "WAITING");
            return;
        }

        for (int i = 0; i < Pegs; i++)
        {
            int x = 2 + 7 * i;
            DrawPeg(d, x, 52, reveal ? secret[i] : draft[i], 5);
            if (!reveal && i == cursor)
                d.DrawRectangle(x - 1, 51, 7, 7, fillPrompt ? Misplaced : accent);
        }
        var (prompt, color) = (reveal, fillPrompt, seat) switch
        {
            (true, _, _) => ("SECRET", accent),
            (_, true, _) => ("FILL 4", Misplaced),
            (_, _, 0) when draft[cursor] is { } peg => (peg.ToString(), draft[cursor].ToColor()),
            (_, _, 0) => ("SET PEG", Ink),
            _ when draft.AnyNull() => ("B HELP", Help),
            _ => ("G SEND", Send)
        };
        TinyFont.DrawCentered(d, 15, 59, color, prompt);
    }

    private static void DrawWelcome(IDisplay d, int seat, Color accent)
    {
        TinyFont.DrawCentered(d, 15, 10, accent, seat == 0 ? "CRACK 4" : "1ST WINS");
        for (int i = 0; i < Shapes.Length; i++)
            DrawPeg(d, 2 + 5 * i, 18, (CodeValue)i, 3);
        TinyFont.DrawCentered(d, 15, 24, Ink, seat == 0 ? "4 PEGS" : "ONE KEY");
        TinyFont.DrawCentered(d, 15, 33, Ink, "<> SLOT");
        TinyFont.DrawCentered(d, 15, 41, Ink, "^V PEG");
    }

    private void DrawHistory(IDisplay d, Color accent, bool editing)
    {
        long sinceSubmit = Environment.TickCount64 - submittedAt;
        for (int row = 0; row < Attempts; row++)
        {
            var guess = row < history.Count ? history[row] : null;
            int y = 9 + row * 4;
            for (int i = 0; i < Pegs; i++)
            {
                int x = 2 + i * 5;
                if (guess != null) DrawPeg(d, x, y, guess[i], 3);
                else d.SetPixel(x + 1, y + 1, Rail);
            }
            if (guess != null)
            {
                for (int i = 0; i < Pegs; i++)
                {
                    int x = 22 + i * 2;
                    if (i < guess.CorrectColorAndPosition) d.DrawLine(x, y, x, y + 2, Exact);
                    else if (i < guess.CorrectColorAndPosition + guess.CorrectColorOnly)
                        d.SetPixel(x, y + 1, Misplaced);
                    else d.SetPixel(x, y + 1, Rail);
                }
            }
            if (guess != null && row == history.Count - 1 && sinceSubmit < 850)
            {
                int end = (int)Math.Min(29, sinceSubmit / 9);
                d.DrawLine(1, y + 3, 1 + end, y + 3, accent);
            }
            if (row == history.Count && editing) d.DrawLine(0, y, 0, y + 2, accent);
        }
    }

    private static void DrawHelp(IDisplay d)
    {
        TinyFont.Draw(d, 1, 10, Ink, "<> SLOT");
        TinyFont.Draw(d, 1, 17, Ink, "^V PEG");
        TinyFont.Draw(d, 1, 24, Send, "G SEND");
        TinyFont.Draw(d, 1, 31, Pink, "R ERASE");
        d.DrawLine(2, 39, 2, 41, Exact);
        TinyFont.Draw(d, 6, 38, Exact, "EXACT");
        d.SetPixel(2, 47, Misplaced);
        TinyFont.Draw(d, 6, 45, Misplaced, "COLOR");
        TinyFont.Draw(d, 0, 52, Ink, "REUSE OK");
        TinyFont.Draw(d, 1, 59, Help, "B BACK");
    }

    public void DrawSoloGuide(IDisplay d, bool reveal)
    {
        TinyFont.Draw(d, 35, 1, Aqua, "MASTER");
        TinyFont.Draw(d, 35, 8, Aqua, "MIND");
        d.DrawLine(34, 15, 62, 15, Rail);
        d.DrawLine(35, 19, 35, 21, Exact);
        TinyFont.Draw(d, 40, 18, Exact, "RIGHT");
        TinyFont.Draw(d, 40, 24, Exact, "SPOT");
        d.SetPixel(35, 34, Misplaced);
        TinyFont.Draw(d, 40, 32, Misplaced, "COLOR");
        TinyFont.Draw(d, 40, 38, Misplaced, "ONLY");
        if (history.Count > 0)
        {
            var last = history[^1];
            TinyFont.Draw(d, 34, 24, Exact, last.CorrectColorAndPosition.ToString());
            TinyFont.Draw(d, 34, 38, Misplaced, last.CorrectColorOnly.ToString());
        }
        d.DrawLine(34, 45, 62, 45, Rail);
        if (reveal)
        {
            TinyFont.Draw(d, 35, 49, Ink, "TRIES");
            TinyFont.Draw(d, 35, 57, Aqua, $"{history.Count}/{Attempts}");
            return;
        }
        TinyFont.Draw(d, 35, 47, Send, "G SEND");
        TinyFont.Draw(d, 35, 53, Pink, "R ERASE");
        TinyFont.Draw(d, 35, 59, Help, help ? "B BACK" : "B HELP");
    }

    private static void DrawPeg(IDisplay d, int x, int y, CodeValue? value, int size)
    {
        if (value == null)
        {
            d.DrawLine(x + 1, y + size / 2, x + size - 2, y + size / 2, Socket);
            return;
        }
        var mask = Shapes[(int)value];
        var color = value.ToColor();
        for (int py = 0; py < size; py++)
        for (int px = 0; px < size; px++)
        {
            // For a 5x5 peg, expand each outer cell to two pixels and keep the middle cell narrow.
            int my = (py * 2 + 1) * 3 / (size * 2);
            int mx = (px * 2 + 1) * 3 / (size * 2);
            if (mask[my * 3 + mx] == '1') d.SetPixel(x + px, y + py, color);
        }
    }
}
