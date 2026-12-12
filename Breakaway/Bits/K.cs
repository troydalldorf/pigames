namespace Breakaway.Bits;

/// <summary>The prototype's constants and little maths helpers (prototype.js, top of file).</summary>
public static class K
{
    public const int W = 64, SEG = 4, LAPS = 3, DRAW = 100;
    public const double ROADW = 5.5, G = 32, VMAX = 50, VBOOST = 68, DT = 1.0 / 60, CURVE = 0.02, THICK = 1.4;

    public static double Clamp(double v, double a, double b) => v < a ? a : v > b ? b : v;
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double Hash(double n)
    {
        var s = Math.Sin(n * 127.1 + 311.7) * 43758.5453;
        return s - Math.Floor(s);
    }

    /// <summary>A car's world x: lane position times half the road, plus its side of a fork.</summary>
    public static double CX(Car c) => c.X * ROADW + c.Gx;

    public static double VNoise(double x, double y)
    {
        double xi = Math.Floor(x), yi = Math.Floor(y), fx = x - xi, fy = y - yi;
        double a = Hash(xi * 12.9 + yi * 78.2), b = Hash((xi + 1) * 12.9 + yi * 78.2), c = Hash(xi * 12.9 + (yi + 1) * 78.2), d = Hash((xi + 1) * 12.9 + (yi + 1) * 78.2);
        double sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy);
        return Lerp(Lerp(a, b, sx), Lerp(c, d, sx), sy);
    }

    /// <summary>JavaScript's Math.round: halves go up.</summary>
    public static int Rnd(double v) => (int)Math.Floor(v + 0.5);

    /// <summary>JS-style positive modulo for doubles.</summary>
    public static double Wrap(double v, double m) => (v % m + m) % m;
}
