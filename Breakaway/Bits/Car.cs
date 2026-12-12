using static Breakaway.Bits.K;

namespace Breakaway.Bits;

/// <summary>A car body: how it drives and its 16×8 rear-view sprite. Stats on the pick screen are 1..5: speed, grip, hit.</summary>
public sealed record KindDef(string Name, double Top, double Steer, double Grip, double Drift, double Nitro, double Armor, double Boost, double Mass, int[] St, string[] Spr);

public sealed record PowerDef(string Name, string Key, double Rate, string Tip, double[] Col, string[] Icon);

public static class Kinds
{
    public static readonly KindDef[] All =
    {
        new("BOLT", 1, 1, 1, 1, 1, 9, VBOOST, 1, new[] { 3, 3, 3 },
            new[] { "....gwwwwwwg....", "...gggggggggg...", "..HHHHHHHHHHHH..", ".bBBBBBBBBBBBBb.", "brrrBBBBBBBBrrrb", "bBBBBDDDDDDBBBBb", ".DDDDDDDDDDDDDD.", ".KKk........kKK." }),
        new("TANK", 0.97, 0.9, 0.95, 0.9, 1, 15, VBOOST - 2, 1.6, new[] { 2, 2, 5 },
            new[] { "...gwwwwwwwwg...", "..gggggggggggg..", ".HHHHHHHHHHHHHH.", "bBBBBBBBBBBBBBBb", "brrrBBBBBBBBrrrb", "bBBBDDDDDDDDBBBb", "DDDDDDDDDDDDDDDD", "KKKk........kKKK" }),
        new("SPARK", 1, 1.15, 0.9, 1.4, 1, 6, VBOOST, 0.7, new[] { 3, 5, 1 },
            new[] { ".....gwwwwg.....", "....gggggggg....", "...HHHHHHHHHH...", "..bBBBBBBBBBBb..", "..rrBBBBBBBBrr..", "..bBBBDDDDBBBb..", "...DDDDDDDDDD...", "..KKk......kKK.." }),
        new("JET", 1, 1, 1.1, 1, 1.6, 9, VBOOST + 6, 1, new[] { 5, 2, 3 },
            new[] { "HHHHHHHHHHHHHHHH", ".b..gwwwwwwg..b.", "..HHHHHHHHHHHH..", ".bBBBBBBBBBBBBb.", "brrrBBBBBBBBrrrb", "bBBBBDDDDDDBBBBb", ".DDDDDDDDDDDDDD.", ".KKk........kKK." }),
    };

    public static readonly PowerDef[] Powers =
    {
        new("SHIELD", "shield", 1 / 14.0, "UNWRECKABLE", new double[] { 90, 220, 255 },
            new[] { ".ccccccc.", "cwwwwwwwc", "cwwcccwwc", "cwwcccwwc", ".cwwcwwc.", ".cwwwwwc.", "..cwwwc..", "...cwc...", "....c...." }),
        new("ROCKET", "rocket", 1 / 18.0, "HOMING", new double[] { 255, 120, 50 },
            new[] { "....w....", "...www...", "...wcw...", "...www...", "...www...", "..rwwwr..", ".rr.o.rr.", "....o....", "...o.o..." }),
        new("SHOCK", "shock", 1 / 16.0, "BLAST RING", new double[] { 190, 120, 255 },
            new[] { "..ccccc..", ".c.....c.", "c..ccc..c", "c.c.w.c.c", "c.cwwwc.c", "c.c.w.c.c", "c..ccc..c", ".c.....c.", "..ccccc.." }),
        new("HOVER", "hover", 1 / 15.0, "FLY GAPS", new double[] { 80, 255, 160 },
            new[] { "....w....", "...www...", "..w.w.w..", "....w....", ".ccccccc.", "ccccccccc", ".........", ".o.o.o.o.", "o.o.o.o.o" }),
    };

    public static readonly double[] P1 = { 255, 110, 30 }, P2 = { 40, 190, 255 };
    public static readonly double[][] Bots = { new double[] { 255, 215, 60 }, new double[] { 80, 240, 120 }, new double[] { 215, 215, 235 }, new double[] { 180, 110, 255 }, new double[] { 255, 90, 170 } };
}

/// <summary>What a driver (person or computer) asks of their car this tick.</summary>
public struct CarInput
{
    public double Steer;
    public bool Drift, Brake, Boost, Power;
}

public sealed class Car
{
    public int Id, Player = -1, Ki, Pi, Place, FinishPlace, Wrecks, Takedowns, Side, Route, CrSide, Chain;
    public string Name;
    public double[] Color;
    public double D, X, Y, Vy, Gvy, AirT, Speed, DDir, Charge, BoostT, Nitro = 0.3, Falling, Inv, Skill, Band = 1, Lane, FinishT,
        MsgT, Lean, Scrape, Land, Crash, Spin, SpinV, Vx, Pc = 0.5, Pa, SpinT, Gx;
    public double? ShadowY, LastTD;
    public int? FkI, CrI;
    public bool Air, Drift, Finished, Human, Brake, Boom, Splashed;
    public string Msg = "";
    public KindDef Kind = Kinds.All[0];
    public PowerDef Pw = Kinds.Powers[0];
    /// <summary>Times it fell off on its own (not wrecked first): the sim wants none from computer cars.</summary>
    public int Falls, WreckFalls;

    public Car(int id, string name, double[] color, double d, double x, double skill)
    {
        Id = id;
        Name = name;
        Color = color;
        D = d;
        X = x;
        Skill = skill;
        Lane = x;
    }

    public string[] Spr => Kind.Spr;

    public void SetKind(int ki, int pi)
    {
        Ki = ki;
        Kind = Kinds.All[ki];
        Pi = pi;
        Pw = Kinds.Powers[pi];
    }

    public int DriftTier => Charge > 2.1 ? 3 : Charge > 1.2 ? 2 : Charge > 0.5 ? 1 : 0;
    public bool Shielded => Pa > 0 && Pw.Key == "shield";
    public bool Hovering => Pa > 0 && Pw.Key == "hover";
}
