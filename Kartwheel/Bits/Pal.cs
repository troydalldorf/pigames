namespace Kartwheel.Bits;

/// <summary>Colours packed as 0xRRGGBB ints, so the floor can be drawn into a plain int buffer.</summary>
public static class Pal
{
    /// <summary>Set on a texel that glows by itself: night and blackout leave it at full brightness.</summary>
    public const int Glow = 0x1000000;
    /// <summary>Set on a texel whose colour changes over time (lava, water, boost strips): the view works it out.</summary>
    public const int Live = 0x2000000;
    public const int RgbMask = 0xFFFFFF;

    public static int Rgb(int r, int g, int b) => Math.Clamp(r, 0, 255) << 16 | Math.Clamp(g, 0, 255) << 8 | Math.Clamp(b, 0, 255);
    public static int R(int c) => c >> 16 & 255;
    public static int G(int c) => c >> 8 & 255;
    public static int B(int c) => c & 255;

    public static int Mix(int a, int b, float t)
    {
        a &= RgbMask;
        b &= RgbMask;
        return Rgb(R(a) + (int)((R(b) - R(a)) * t), G(a) + (int)((G(b) - G(a)) * t), B(a) + (int)((B(b) - B(a)) * t));
    }

    public static int Scale(int c, float k) => Rgb((int)(R(c) * k), (int)(G(c) * k), (int)(B(c) * k));

    public static int Hex(string s) => Convert.ToInt32(s.TrimStart('#'), 16);

    public static readonly int White = Rgb(250, 246, 236);
    public static readonly int Gold = Rgb(255, 214, 60);
    public static readonly int Grey = Rgb(150, 146, 160);
    public static readonly int Dark = Rgb(14, 12, 18);
    public static readonly int Shadow = Rgb(8, 6, 8);
    public static readonly int Mint = Rgb(90, 240, 160);
    public static readonly int Orange = Rgb(255, 91, 31);
    public static readonly int Red = Rgb(255, 50, 40);
    public static readonly int Cyan = Rgb(40, 220, 255);
}
