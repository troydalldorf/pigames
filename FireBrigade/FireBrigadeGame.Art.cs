using System.Drawing;
using Core.Display;

namespace FireBrigade;

public sealed partial class FireBrigadeGame
{
    // Muted screen-print colours behind the darker, switchable LCD figures.
    private static readonly Color Ink = Color.FromArgb(28, 42, 43), Glass = Color.FromArgb(158, 182, 154),
        Print = Color.FromArgb(111, 141, 124), Ghost = Color.FromArgb(149, 173, 148),
        Brick = Color.FromArgb(170, 143, 107),
        Mortar = Color.FromArgb(138, 114, 90), Cream = Color.FromArgb(244, 226, 169),
        Red = Color.FromArgb(208, 65, 43), Ember = Color.FromArgb(255, 114, 44),
        Gold = Color.FromArgb(255, 197, 73), Water = Color.FromArgb(49, 166, 195),
        Foam = Color.FromArgb(204, 249, 227), Blue = Color.FromArgb(49, 91, 119),
        Green = Color.FromArgb(107, 157, 77);

    private static readonly string[] Mickey =
    {
        ".KK..KK..", "KKKKKKKK.", ".KKKKKK..", "..KCCKCK.", "..KCCCKKK",
        "...KCCCK.", ".CKKKK.C.", "..KRRRKK.", "...RCCR..", "..KK..KK.", ".AAK..KAA"
    };

    private static readonly string[] Donald =
    {
        ".BBKK...", "..BBBK..", ".KCCCK..", ".KCCKCK.", "..CCAAAA",
        "..KCCAK.", ".KBBBR..", "C.BBBKCC", ".AA.AA.."
    };

    private static readonly string[] Minnie =
    {
        ".KK..KK..", "KKKRRKRR.", ".KKKRRR..", "KCKCCKK..", "KKCCCCK..",
        ".KCCCKK..", "C.KKKKC..", ".RCRCR...", "RRRCRRR..", "..K.K....", ".AA.AA..."
    };

    private static readonly string[] Goofy =
    {
        "..GGK....", ".GGGGK...", "..KKKK...", ".KKCCK...", ".KKCKCKK.",
        ".K.CCCCAK", ".K..KCCA.", "....KCC..", "..KAAAK..", ".KABBBKC.", "..BBBB..."
    };

    private static readonly string[] Engine =
    {
        "....RRRRRK...............", "...RCCCCCK...............",
        "..RKKKCCCK.....KKKKKKKKK.", ".RCKKCCCCK.....KAAAAAAAK.",
        ".RCKKCCCCK.KKKKKKKKKKKKK.", "KRRRRRRRRRKRRRRRRRRRRRRRK",
        "KARRCRKRRRKRCCCCRCCCCRCRK", "KARRCCKRRRKRRRRRRRRRRRRRK",
        "KCCRRRRRRRKAAAAAAAAAAAAAK", ".KKKKKKKKKKKKKKKKKKKKKKK.",
        "...KKKKK.........KKKKK...", "...KCKCK.........KCKCK...",
        "....KKK...........KKK...."
    };

    // Two tongues, two heights. The little dark shoulder keeps amber visible on a lit window.
    private static readonly string[][] Flames =
    {
        new[] { ".R...", ".ER.K", "REARK", "RAAER", ".EAE." },
        new[] { "...R.", "K.RE.", "REAEK", "REAAR", ".EAE." },
        new[] { "..R..", "K.ER.", "REAEK", "RAAER", ".EAE." }
    };

    private static readonly string[] Heart = { "RR.RR", "RRRRR", ".RRR.", "..R.." };

    private static void Stamp(IDisplay d, int x, int y, string[] art, Color? silhouette = null)
    {
        for (int row = 0; row < art.Length; row++)
        for (int col = 0; col < art[row].Length; col++)
        {
            var mark = art[row][col];
            if (mark == '.') continue;
            var color = mark switch
            {
                'K' => Ink, 'C' => Cream, 'R' => Red, 'E' => Ember, 'A' => Gold,
                'B' => Blue, 'G' => Green, _ => Foam
            };
            d.SetPixel(x + col, y + row, silhouette ?? color);
        }
    }

    private static void Fill(IDisplay d, int x, int y, int width, int height, Color color) =>
        d.DrawRectangle(x, y, width, height, color, color);

    private static int WindowX(int column) => 12 + column * 19;
    private static int FloorY(int floor) => 32 - (floor - 1) * 5;
    private static int JointX(int step) => 34 + step * 10;
    private static int JointY(int step) => 56 - step * 5;
}
