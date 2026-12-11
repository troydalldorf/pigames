using Core.Pinball;

namespace Stormhold;

/// <summary>
/// The parts of the picture that never change, drawn once per process at 4 × 4 samples per LED:
/// wet slate, the rune circle, every wall, rubber and slingshot body with its shadow, and the
/// Skybridge as an overlay with its own shadow, so a ball can pass under it.
/// </summary>
internal static class Art
{
    public static readonly Rgb Stone = Rgb.Hex("#3c4f60"), Rubber = Rgb.Hex("#8796a0"), SlingBody = Rgb.Hex("#1a2833");
    public static readonly Rgb Shadow = new(0, 0, 0);
    public static readonly Rgb Rail = Rgb.Hex("#9fb2bf"), Tie = Rgb.Hex("#56656f"), EyeRing = Rgb.Hex("#3a3170");
    public const float ShadowX = 5, ShadowY = 7;

    private static readonly Lazy<(SampleCanvas Base, SampleCanvas Ramp)> layers = new(Build);
    public static SampleCanvas Base => layers.Value.Base;
    public static SampleCanvas Ramp => layers.Value.Ramp;

    private static (SampleCanvas, SampleCanvas) Build()
    {
        var table = new Table();
        var c = new SampleCanvas(64, Table.HeightPx);
        var top = Rgb.Hex("#0b1218");
        var bottom = Rgb.Hex("#121d25");
        var joint = Rgb.Hex("#1a2733");
        c.Each(0, 0, Table.Width, Table.Length + 20, (k, x, y) =>
        {
            var col = top.Mix(bottom, Math.Clamp(y / Table.Length, 0, 1));
            // Slate blocks: courses 62 mm tall, joints staggered every other course.
            var course = (int)MathF.Floor(y / 62);
            var inY = y - course * 62;
            var inX = (x + (course % 2 == 1 ? 45 : 0)) % 90;
            if (inY < 2.5f || inX < 2.5f) col = col.Mix(joint, 0.6f);
            c.Put(k, col, 1);
        });
        // The storm eye: a rune circle under the bumpers.
        var (ex, ey) = Table.EyeCentre;
        c.Ring(ex, ey, 105, 5, EyeRing, 0.8f);
        for (var i = 0; i < 12; i++)
        {
            var a = i * MathF.PI / 6 + 0.13f;
            c.Capsule(ex + MathF.Cos(a) * 92, ey + MathF.Sin(a) * 92, ex + MathF.Cos(a) * 116, ey + MathF.Sin(a) * 116, 2, EyeRing, 0.7f);
        }

        // Shadows first, then the raised parts on top of them.
        var parts = table.World.Parts.Where(p => p.Kind is not PartKind.Gate and not PartKind.Sling and not PartKind.Target).ToList();
        foreach (var p in parts) c.Capsule(p.X0 + ShadowX, p.Y0 + ShadowY, p.X1 + ShadowX, p.Y1 + ShadowY, p.Radius, Shadow, 0.55f);
        foreach (var t in table.SlingTriangles)
            c.Triangle(Off(t[0]), Off(t[1]), Off(t[2]), Shadow, 0.5f);
        foreach (var b in table.World.Bumpers) c.Disc(b.X + ShadowX, b.Y + ShadowY, b.Radius, Shadow, 0.55f);
        foreach (var t in table.SlingTriangles) c.Triangle(t[0], t[1], t[2], SlingBody);
        foreach (var p in parts) c.Capsule(p.X0, p.Y0, p.X1, p.Y1, p.Radius, p.Kind == PartKind.Wall ? Stone : Rubber, 1, dome: true);
        // The bell tower: a dark hole.
        c.Disc(Table.Saucer.X, Table.Saucer.Y, 14, Rgb.Hex("#030506"));
        // The plunger lane's spring coils.
        for (var y = Table.PlungerRest + 8; y < Table.Length; y += 9)
            c.Capsule(483, y, 503, y, 1.4f, Rgb.Hex("#4a5660"));

        var ramp = new SampleCanvas(64, Table.HeightPx, alpha: true);
        DrawRail(ramp, table.Skybridge);
        return (c, ramp);

        static (float, float) Off((float X, float Y) p) => (p.X + ShadowX, p.Y + ShadowY);
    }

    private static void DrawRail(SampleCanvas c, Rail r)
    {
        // The rails' shadows fall further from them the higher they are.
        var rails = new List<(float X, float Y, float H)>[] { new(), new() };
        for (var s = 0f; s <= r.Length; s += 6)
        {
            var (x, y) = r.At(s);
            var (tx, ty) = r.Tangent(s);
            var h = r.HeightAt(s);
            rails[0].Add((x - ty * 13, y + tx * 13, h));
            rails[1].Add((x + ty * 13, y - tx * 13, h));
        }
        foreach (var rail in rails)
            for (var i = 1; i < rail.Count; i++)
            {
                var (a, b) = (rail[i - 1], rail[i]);
                c.Capsule(a.X + ShadowX + a.H * 0.35f, a.Y + ShadowY + a.H * 0.5f, b.X + ShadowX + b.H * 0.35f, b.Y + ShadowY + b.H * 0.5f, 2.2f, Shadow, 0.5f);
            }
        for (var i = 0; i < rails[0].Count; i += 7)
            c.Capsule(rails[0][i].X, rails[0][i].Y, rails[1][i].X, rails[1][i].Y, 1.3f, Tie, 0.9f);
        foreach (var rail in rails)
            for (var i = 1; i < rail.Count; i++)
                c.Capsule(rail[i - 1].X, rail[i - 1].Y, rail[i].X, rail[i].Y, 2f, Rail, 1, dome: true);
    }
}
