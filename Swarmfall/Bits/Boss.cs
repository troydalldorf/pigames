using System.Drawing;
using Core.Display;
using Core.Effects;

namespace Swarmfall.Bits;

/// <summary>
/// The Hive Mother, every fifth wave. A wide carapace with a row of shell segments on each side
/// that faces a player, and a glowing core behind them: break the segments in front of the core
/// to reach it. Three phases as the core weakens: bullet fans, then launching divers, then a
/// beam it warns of a second before firing. In one-player games it hangs at the top; in
/// two-player games it sits in the middle with segments facing both ends.
/// </summary>
public sealed class Boss
{
    public const int Width = 40;
    private const int SegmentWidth = 5, SegmentHeight = 4;
    private static readonly Color Body = Color.FromArgb(70, 30, 95);
    private static readonly Color BodyEdge = Color.FromArgb(150, 80, 200);
    private static readonly Color CoreColor = Color.FromArgb(255, 90, 40);

    public sealed class Segment
    {
        public int RelX, RelY, Hp, MaxHp, Flash;
        public int Facing;   // +1 faces down the screen (towards player 1), -1 up.
    }

    private readonly int bodyRelY, bodyHeight, coreRelY;
    private int step;

    public Boss(int wave, bool middle)
    {
        Middle = middle;
        var tier = wave / 5;
        CoreMaxHp = CoreHp = 24 + 10 * (tier - 1);
        var segmentHp = 3 + (tier - 1);
        if (middle)
        {
            Top = 23;
            Height = 18;
            bodyRelY = 4;
            bodyHeight = 10;
            coreRelY = 6;
            AddRow(0, -1, segmentHp);
            AddRow(14, 1, segmentHp);
        }
        else
        {
            Top = 8;
            Height = 14;
            bodyRelY = 0;
            bodyHeight = 10;
            coreRelY = 2;
            AddRow(10, 1, segmentHp);
        }
        Left = 12;
    }

    private void AddRow(int relY, int facing, int hp)
    {
        for (var i = 0; i < Width / SegmentWidth; i++)
            Segments.Add(new Segment { RelX = i * SegmentWidth, RelY = relY, Hp = hp, MaxHp = hp, Facing = facing });
    }

    public bool Middle { get; }
    public float Left { get; private set; }
    public int Top { get; }
    public int Height { get; }
    public int CoreHp { get; private set; }
    public int CoreMaxHp { get; }
    public int CoreFlash { get; private set; }
    public List<Segment> Segments { get; } = new();
    public bool Dead => CoreHp <= 0;

    /// <summary>1 while the core is healthy, 2 below two thirds, 3 below one third.</summary>
    public int Phase => CoreHp * 3 > CoreMaxHp * 2 ? 1 : CoreHp * 3 > CoreMaxHp ? 2 : 3;

    public Rectangle CoreRect => new((int)Left + 15, Top + coreRelY, 10, 6);
    public Rectangle BodyRect => new((int)Left, Top + bodyRelY, Width, bodyHeight);
    public float CoreX => Left + Width / 2f;
    public float CoreY => Top + coreRelY + 3;

    public Rectangle RectOf(Segment s) => new((int)Left + s.RelX, Top + s.RelY, SegmentWidth, SegmentHeight);

    public void Update()
    {
        step++;
        Left = 12 + MathF.Sin(step / 60f) * 10;
        if (CoreFlash > 0) CoreFlash--;
        foreach (var s in Segments) if (s.Flash > 0) s.Flash--;
    }

    public enum HitResult { Miss, Armour, Segment, SegmentBroken, Core, Killed }

    /// <summary>A shot (or a point the nova swept) at (x, y) hits the boss for <paramref name="damage"/>.</summary>
    public HitResult Hit(float x, float y, int damage = 1)
    {
        var px = (int)MathF.Floor(x);
        var py = (int)MathF.Floor(y);
        foreach (var s in Segments)
        {
            if (s.Hp <= 0 || !RectOf(s).Contains(px, py)) continue;
            s.Hp -= damage;
            s.Flash = 3;
            return s.Hp <= 0 ? HitResult.SegmentBroken : HitResult.Segment;
        }
        // Shots reaching the body in the core's columns have come through a broken segment.
        var core = CoreRect;
        if (core.Contains(px, py) || (BodyRect.Contains(px, py) && px >= core.Left && px < core.Right))
        {
            CoreHp = Math.Max(0, CoreHp - damage);
            CoreFlash = 2;
            return CoreHp <= 0 ? HitResult.Killed : HitResult.Core;
        }
        return BodyRect.Contains(px, py) ? HitResult.Armour : HitResult.Miss;
    }

    /// <summary>True if (x, y) is anywhere on the boss (for shots and the nova).</summary>
    public bool Covers(float x, float y) =>
        x >= Left && x < Left + Width && y >= Top && y < Top + Height &&
        (BodyRect.Contains((int)x, (int)y) || Segments.Any(s => s.Hp > 0 && RectOf(s).Contains((int)x, (int)y)));

    public void Draw(IDisplay d)
    {
        var body = BodyRect;
        d.DrawRectangle(body.X, body.Y, body.Width, body.Height, BodyEdge, Body);
        // Ribs across the carapace.
        for (var x = body.X + 3; x < body.Right - 1; x += 4)
            for (var y = body.Y + 1; y < body.Bottom - 1; y += 2)
                d.SetPixel(x, y, ColorFx.Dim(BodyEdge, 0.6f));

        var core = CoreRect;
        var pulse = 0.6f + 0.4f * MathF.Abs(MathF.Sin(step / 8f));
        var coreColor = CoreFlash > 0 ? Color.White : ColorFx.Dim(Phase == 3 ? Color.FromArgb(255, 40, 40) : CoreColor, pulse);
        d.DrawRectangle(core.X, core.Y, core.Width, core.Height, coreColor, coreColor);
        d.DrawRectangle(core.X + 3, core.Y + 2, 4, 2, Color.White, Color.White);

        foreach (var s in Segments)
        {
            if (s.Hp <= 0) continue;
            var r = RectOf(s);
            var health = s.Hp / (float)s.MaxHp;
            var color = s.Flash > 0 ? Color.White
                : health > 0.66f ? Color.FromArgb(120, 220, 140)
                : health > 0.33f ? Color.FromArgb(240, 200, 60)
                : Color.FromArgb(240, 90, 60);
            d.DrawRectangle(r.X, r.Y, r.Width, r.Height, color, ColorFx.Dim(color, 0.5f));
        }
    }
}
