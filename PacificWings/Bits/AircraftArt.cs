using System.Drawing;
using Core.Display.Sprites;
using SixLabors.ImageSharp.PixelFormats;

namespace PacificWings.Bits;

internal static class AircraftArt
{
    // Sprites are authored at panel resolution. The P-38's booms and tailplane
    // stay separate even when the propellers turn edge-on.
    public static readonly SpriteAnimation Lightning = Make(
        "..p..s..p..",
        ".psp.s.psp.",
        "..m.scs.m..",
        ".sssscssss.",
        "ssmmscsmmss",
        "..m..s..m..",
        "..m.....m..",
        "..sssssss..",
        "..m.....m..");

    public static readonly SpriteAnimation Fighter = LoadFighter();

    public static readonly SpriteAnimation Bomber = Make(
        "....ggggg....",
        "......g......",
        "...m..g..m...",
        "...g..g..g...",
        ".gggggcggggg.",
        "grsgggcgggsrg",
        "...g..g..g...",
        "..ppp.s.ppp..",
        "......s......");

    public static readonly SpriteAnimation PatrolBoat = Make(
        "..www..",
        ".wmmmw.",
        ".mtttm.",
        ".mtstm.",
        ".mcccm.",
        ".msssm.",
        ".mmtmm.",
        ".mtstm.",
        "..msm..",
        "...m...");

    public static readonly SpriteAnimation Flagship = Make(
        ".w.w...w.w.",
        "..wwwwwww..",
        ".wmtttttmw.",
        ".mttsssttm.",
        ".mtmsmsmtm.",
        ".mtsststtm.",
        ".mtssssttm.",
        ".mttsstttm.",
        ".mttmmcttm.",
        ".mttmccttm.",
        ".mtmcscmtm.",
        ".mttcccttm.",
        ".mtssssttm.",
        ".mtttttttm.",
        "..mttsttm..",
        "..mtssstm..",
        "...mmsmm...",
        "....msm....",
        ".....m.....");

    public static readonly SpriteAnimation Submarine = Make(
        ".d.",
        "ddd",
        "ddd",
        "dld",
        "dld",
        "ddd",
        "ddd",
        ".d.");

    public static readonly SpriteAnimation TorpedoBoat = Make(
        ".mmm.",
        "mtttm",
        "mtstm",
        "mdddm",
        ".mmm.");

    public static readonly SpriteAnimation Transport = Make(
        "..o..",
        ".ooo.",
        "ooooo",
        "ottto",
        "ottto",
        "oolol",
        "oolol",
        "ottto",
        "ooooo",
        ".ooo.");

    public static readonly SpriteAnimation Nest = Make(
        ".ddd.",
        "dmmmd",
        "dmbmd",
        "dmmmd",
        ".ddd.");

    public static readonly SpriteAnimation Searchlight = Make(
        ".ddd.",
        "dmymd",
        "dyyyd",
        "dmymd",
        ".ddd.");

    public static readonly SpriteAnimation Tender = Make(
        "...mmm...",
        "..mdddm..",
        ".mdlllldm",
        ".mdlsldm.",
        ".mddddddm",
        ".mdtttdm.",
        ".mdtstdm.",
        ".mdtttdm.",
        ".mddddddm",
        ".mdldldm.",
        ".mdddddm.",
        ".mdldldm.",
        ".mddddddm",
        "..mdddm..",
        "...mdm...");

    public static readonly SpriteAnimation FlyingBoat = Make(
        "......lll......",
        ".......l.......",
        ".......l.......",
        "..p..p.l.p..p..",
        "llllllllllllll.",
        "lllrllsslllrlll",
        "..m..m.l.m..m..",
        ".......l.......",
        "......lsl......",
        "......lll......",
        ".......l.......");

    public static readonly SpriteAnimation Cruiser = Make(
        "....m....",
        "...mdm...",
        "..mdddm..",
        "..mdbdm..",
        ".mdddddm.",
        ".mdlllldm",
        ".mdlssldm",
        ".mdddddm.",
        ".mdbdbdm.",
        ".mdddddm.",
        ".mdbdbdm.",
        ".mdddddm.",
        "..mdddm..",
        "..mdbdm..",
        "...mdm...");

    public static readonly SpriteAnimation Fortress = Make(
        "..ddddddd..",
        ".dmmmmmmmd.",
        "dmmbbmbbmmd",
        "dmbmmmmmbmd",
        "dmmmlllmmmd",
        "dmbmlbbmbmd",
        "dmmmlllmmmd",
        "dmbmmmmmbmd",
        "dmmbbmbbmmd",
        ".dmmmmmmmd.",
        "..ddddddd..");

    public static readonly SpriteAnimation Battery = Make(
        "..ddddd..",
        ".dmmmmmd.",
        "dmmbbbmmd",
        "dmbllbmmd",
        "dmmbbbmmd",
        ".dmmmmmd.",
        "..ddddd..");

    public static readonly SpriteAnimation Turret = Make(
        ".l.",
        "lml",
        "mmm");

    /// <summary>The fighter turned to one of eight compass headings.</summary>
    public static ISprite FighterAt(int heading, int frame) => FighterHeadings[(heading + 8) % 8, frame];

    // Precompute eight compass headings once. Backward sampling keeps the
    // wings solid at 45 degrees and avoids per-pixel trigonometry on the Pi.
    private static readonly Sprite[,] FighterHeadings = RotateFighter();

    private static Sprite[,] RotateFighter()
    {
        const int size = 13;
        var headings = new Sprite[8, 2];
        for (var h = 0; h < 8; h++)
        for (var frame = 0; frame < 2; frame++)
        {
            var pixels = new Color?[size, size];
            double cos = Math.Cos(h * Math.PI / 4), sin = Math.Sin(h * Math.PI / 4);
            for (int y = -6; y <= 6; y++)
            for (int x = -6; x <= 6; x++)
            {
                int sx = (int)Math.Round(cos * x + sin * y + 4);
                int sy = (int)Math.Round(-sin * x + cos * y + 4);
                if (sx >= 0 && sx < Fighter.Width && sy >= 0 && sy < Fighter.Height)
                    pixels[x + 6, y + 6] = Fighter.GetColor(frame, sx, sy);
            }
            headings[h, frame] = new Sprite(pixels, size, size);
        }
        return headings;
    }

    public static void DrawFighter(Core.Display.IDisplay display, int x, int y, int heading, int frame) =>
        FighterHeadings[(heading + 8) % 8, frame].Draw(display, x - 6, y - 6);

    private static SpriteAnimation Make(params string[] rows)
    {
        var width = rows[0].Length;
        var frames = new Sprite[2];
        for (var frame = 0; frame < frames.Length; frame++)
        {
            var colors = new Color?[width, rows.Length];
            for (var y = 0; y < rows.Length; y++)
            for (var x = 0; x < width; x++)
            {
                colors[x, y] = rows[y][x] switch
                {
                    's' => Color.FromArgb(204, 215, 181),
                    'm' => Color.FromArgb(104, 125, 126),
                    'c' => Color.FromArgb(63, 160, 195),
                    'g' => Color.FromArgb(114, 141, 76),
                    'r' => Color.FromArgb(225, 71, 42),
                    't' => Color.FromArgb(153, 115, 80),
                    'w' => Color.FromArgb(61, 129, 151),
                    'p' when (x + frame) % 2 == 0 => Color.FromArgb(255, 206, 91),
                    'd' => Color.FromArgb(52, 60, 66),
                    'l' => Color.FromArgb(175, 182, 176),
                    'o' => Color.FromArgb(96, 116, 82),
                    'b' => Color.FromArgb(24, 28, 32),
                    'y' => Color.FromArgb(255, 236, 160),
                    _ => null
                };
            }
            frames[frame] = new Sprite(colors, width, rows.Length);
        }
        return new SpriteAnimation(width, rows.Length, frames);
    }

    private static SpriteAnimation LoadFighter()
    {
        using var stream = typeof(AircraftArt).Assembly.GetManifestResourceStream("PacificWings.pwings.png")!;
        using var sheet = SixLabors.ImageSharp.Image.Load<Rgba32>(stream);
        var frames = new Sprite[2];
        for (var i = 0; i < frames.Length; i++)
        {
            var colors = new Color?[9, 8];
            for (var y = 0; y < 8; y++)
            for (var x = 0; x < 9; x++)
            {
                var pixel = sheet[1 + i * 10 + x, 14 + y];
                if (pixel.A == 0) continue;
                // Give the existing fighter sheet a light upper surface and red wing roundels.
                colors[x, y] = pixel.B > pixel.R + 50
                    ? (pixel.G > 130 ? Color.FromArgb(220, 202, 146) : Color.FromArgb(161, 147, 116))
                    : Color.FromArgb(pixel.R, pixel.G, pixel.B);
                if (y == 5 && (x == 1 || x == 7)) colors[x, y] = Color.FromArgb(224, 59, 43);
            }
            frames[i] = new Sprite(colors, 9, 8);
        }
        return new SpriteAnimation(9, 8, frames);
    }
}
