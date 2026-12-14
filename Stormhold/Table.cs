using Core.Pinball;

namespace Stormhold;

/// <summary>
/// The Stormhold playfield in millimetres: 520 wide, 880 long, the plunger lane on the right
/// (x 478 to 508), the field symmetric about x 239 between the left wall and the lane divider.
/// On the 64-wide panel one LED is 8.125 mm, so the table is 64 × 109 pixels and scrolls.
/// </summary>
internal sealed class Table
{
    public const float Width = 520, Length = 880;
    public const float PxPerMm = 64f / Width;
    public static readonly int HeightPx = (int)MathF.Ceiling(Length * PxPerMm);
    public const float LaneX = 493, LaneDivider = 472, PlungerRest = 853, PlungerTravel = 35, DrainY = 905;
    public const float RolloverY = 140;
    public static readonly float[] Lanes = { 180, 240, 300 };
    public static readonly (float X, float Y) Saucer = (58, 262);
    public const float SaucerRadius = 11;
    public static readonly (float X, float Y) EyeCentre = (240, 330);
    /// <summary>
    /// The Vault: a scoop behind the ward stones. It opens when the bank is down and stays open (the stones stay
    /// down) until a ball goes in or it times out. A straight-up shot from either flipper.
    /// </summary>
    public static readonly (float X, float Y) Vault = (290, 470);
    public const float VaultRadius = 18;
    /// <summary>Kickback: the foot of the left outlane.</summary>
    public static readonly (float X0, float X1, float Y0, float Y1) KickZone = (12, 44, 760, 840);

    public readonly PinballWorld World = new();
    public readonly Capsule[] Slings = new Capsule[2];
    public readonly Capsule[] Runes = new Capsule[3];
    /// <summary>The ward stones: a bank of three drop targets in the middle, facing the flippers.</summary>
    public readonly Capsule[] Drops = new Capsule[3];
    public const int DropTag = 10;
    /// <summary>The spinner across the left lane, under the Skybridge.</summary>
    public const float SpinnerY = 330, SpinnerX0 = 14, SpinnerX1 = 100;
    /// <summary>Inlane rollovers: the left one, mirrored for the right.</summary>
    public const float InlaneY = 650, InlaneX0 = 54, InlaneX1 = 86;
    public readonly Capsule Gate;
    public readonly Rail Skybridge;
    /// <summary>
    /// The Gale loop: an orbit for the right flipper. It climbs the right side, runs round under the arch
    /// above the top lanes and lets the ball go at the top left, where it rolls down past the spinner.
    /// It lies on the playfield (no height); only its mouth and guide make it a lane.
    /// </summary>
    public readonly Rail Gale;
    public const int SkybridgeTag = 0, GaleTag = 1;
    public readonly List<(float X, float Y)> Arch = new();
    public readonly List<(float X, float Y)[]> SlingTriangles = new();

    public Table()
    {
        var w = World;
        Capsule Add(Capsule c) { w.Parts.Add(c); return c; }
        void Chain(PartKind kind, float radius, float bounce, params (float X, float Y)[] p)
        {
            for (var i = 1; i < p.Length; i++) Add(new Capsule(p[i - 1].X, p[i - 1].Y, p[i].X, p[i].Y, radius, kind, bounce));
        }

        for (var t = 180; t >= 0; t -= 10)
        {
            var a = t * MathF.PI / 180;
            Arch.Add((260 + 254 * MathF.Cos(a), 260 - 254 * MathF.Sin(a)));
        }
        Chain(PartKind.Wall, 6, 0.35f, Arch.ToArray());
        Add(new Capsule(6, 260, 6, 940, 6));
        Add(new Capsule(514, 260, 514, 940, 6));
        Add(new Capsule(LaneDivider, 300, LaneDivider, 940, 6));
        // One-way gate at the top of the plunger lane: a ball goes out, never back in.
        Gate = Add(new Capsule(LaneDivider, 300, 514, 262, 3, PartKind.Gate, 0.2f));
        // Under the far end of the arch, a rubber turns a ball that rode all the way round back into play.
        Add(new Capsule(12, 175, 58, 212, 5, PartKind.Rubber, 0.55f));
        foreach (var x in new float[] { 150, 210, 270, 330 })
            Add(new Capsule(x, 110, x, 165, 5, PartKind.Rubber, 0.5f));

        foreach (var side in new[] { 0, 1 })
        {
            float X(float x) => side == 0 ? x : 478 - x;
            Chain(PartKind.Rubber, 5, 0.35f, (X(48), 590), (X(48), 705), (X(146), 778));
            // A guide on the side wall above the outlane: a ball hugging the wall is turned back in
            // toward the inlane instead of running straight down the outlane.
            Add(new Capsule(X(12), 488, X(38), 540, 5, PartKind.Rubber, 0.4f));
            Add(new Capsule(X(90), 590, X(90), 680, 5));
            Add(new Capsule(X(90), 680, X(136), 722, 5));
            Slings[side] = Add(new Capsule(X(90), 590, X(136), 722, 5, PartKind.Sling, 0.3f, side));
            SlingTriangles.Add(new[] { (X(90), 590f), (X(90), 680f), (X(136), 722f) });
        }
        // The two posts either side of the Skybridge mouth.
        Add(new Capsule(108, 472, 108, 438, 5, PartKind.Rubber, 0.45f));
        Add(new Capsule(164, 472, 164, 438, 5, PartKind.Rubber, 0.45f));
        for (var i = 0; i < 3; i++)
            Runes[i] = Add(new Capsule(461, 380 + i * 45, 461, 410 + i * 45, 4, PartKind.Target, 0.2f, i));

        for (var i = 0; i < 3; i++)
            Drops[i] = Add(new Capsule(250 + i * 31, 505, 268 + i * 31, 505, 4, PartKind.Target, 0.25f, DropTag + i));
        foreach (var (x, y, i) in new[] { (175f, 290f, 0), (305f, 290f, 1), (240f, 370f, 2) })
            w.Bumpers.Add(new Bumper(x, y, 24, i));
        w.Flippers.Add(new Flipper(153, 790, 1));
        w.Flippers.Add(new Flipper(325, 790, -1));
        // The upper flipper, fired with the left flipper. It rests nearly upright against the left wall, below the
        // spinner, so the spinner lane stays open; a ball coming down the wall (the Gale exit drops there) can be
        // flicked back up over the top for the sky shot. Its hinge sits on the wall, so nothing wedges behind it.
        // (Resting across the lane it blocked the spinner shot and cost a fifth of the ball time in the sim.)
        w.Flippers.Add(new Flipper(20, 430, 1, 60, 10, 6, 75, -30));

        Skybridge = new Rail(new (float, float)[]
        {
            (136, 452), (126, 360), (106, 268), (104, 180), (146, 104), (240, 66), (340, 88), (402, 150),
            (436, 240), (442, 340), (432, 450), (414, 540), (409, 596),
        }, 48, SkybridgeTag) { Mouth = (113, 438, 159, 470) };
        w.Rails.Add(Skybridge);
        Gale = new Rail(new (float, float)[]
        {
            (392, 472), (418, 400), (440, 322), (452, 250), (444, 180), (408, 116), (350, 74), (260, 54), (172, 70), (118, 102),
        }, 0, GaleTag) { Mouth = (372, 455, 412, 492) };
        w.Rails.Add(Gale);
    }

    public Flipper Left => World.Flippers[0];
    public Flipper Right => World.Flippers[1];
    public Flipper Upper => World.Flippers[2];

    /// <summary>Where the top of a ball resting on the plunger is, pulled back by <paramref name="pull"/> (0 to 1).</summary>
    public static float PlungerTop(float pull) => PlungerRest + PlungerTravel * pull - PinBall.Radius;
    public static bool InLane(PinBall b) => b.X > LaneDivider && b.Y > 290;
}
