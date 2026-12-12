namespace Sunstrike.Bits;

/// <summary>What the world below is made of.</summary>
public enum Ground { Sea, Canyon, City, Ice, CloudSea }

/// <summary>Each stage's boss. All of them are <see cref="Kind.Bomber"/> things; this says which.</summary>
public enum BossType { Bomber, Gunship, Train, Battleship, Icebreaker, Fortress }

/// <summary>
/// One stage of the sortie: its waves, its boss, and how hard it shoots. The look (sky, light, fog) lives
/// in <see cref="Looks"/> so the flight model stays free of drawing.
/// </summary>
public sealed class StageDef
{
    public string Name = "", Top = "", Bottom = "", BossName = "";
    public Ground Ground;
    public BossType Boss;
    public int BossHp;
    public float FireA, FireB, Homing = 1, CloudRate = 1;
    public bool Rocks, Bergs;
    public (float At, string What, int N, float Off)[] WavesA = Array.Empty<(float, string, int, float)>();
    public (float At, string What, int N, float Off)[] WavesB = Array.Empty<(float, string, int, float)>();
}

public static class Stages
{
    public static readonly StageDef[] All =
    {
        new()
        {
            Name = "SUNSET STRAIT", Top = "SUNSET", Bottom = "STRAIT", Ground = Ground.Sea, Boss = BossType.Bomber, BossName = "BOMBER", BossHp = 44,
            FireA = 0.3f, FireB = 0.5f, Rocks = true,
            WavesA = new (float, string, int, float)[]
            {
                (1.5f, "vee", 3, 0), (6, "vee", 3, -12), (10, "pass", 3, 0), (14, "boats", 3, 0), (18.5f, "vee", 5, 0),
                (23, "cross", 4, 1), (28, "pass", 4, 0), (32, "vee", 5, 8), (37, "boats", 4, 0), (41, "cross", 4, -1),
                (45, "vee", 3, -14), (45.5f, "vee", 3, 14), (51, "pass", 5, 0), (55, "salvo", 3, 0),
            },
            WavesB = new (float, string, int, float)[]
            {
                (1.5f, "vee", 5, 0), (5.5f, "boats", 4, 0), (9, "pass", 4, 0), (12.5f, "cross", 5, 1), (16, "vee", 5, -10),
                (16.5f, "vee", 3, 12), (21, "boats", 5, 0), (25, "pass", 5, 0), (28.5f, "salvo", 4, 0), (31, "vee", 5, -12),
                (34, "vee", 5, 12), (38, "cross", 5, -1), (42, "pass", 6, 0), (46, "boats", 4, 0), (49, "vee", 5, 0),
            },
        },
        new()
        {
            Name = "STORMWALL", Top = "STORM", Bottom = "WALL", Ground = Ground.Sea, Boss = BossType.Gunship, BossName = "GUNSHIP", BossHp = 50,
            FireA = 0.35f, FireB = 0.55f, Homing = 1.1f, CloudRate = 2.2f, Rocks = true,
            WavesA = new (float, string, int, float)[]
            {
                (1.5f, "vee", 3, 0), (5.5f, "pass", 3, 0), (9, "vee", 5, -10), (13, "salvo", 2, 0), (16, "cross", 4, 1),
                (20, "vee", 5, 10), (24, "boats", 3, 0), (28, "pass", 4, 0), (32, "vee", 3, -14), (32.5f, "vee", 3, 14),
                (37, "salvo", 3, 0), (40, "cross", 5, -1), (45, "vee", 5, 0), (50, "pass", 5, 0),
            },
            WavesB = new (float, string, int, float)[]
            {
                (1.5f, "vee", 5, 0), (5, "salvo", 3, 0), (8, "pass", 5, 0), (12, "cross", 5, 1), (15, "vee", 5, -12),
                (15.5f, "vee", 5, 12), (20, "boats", 4, 0), (24, "salvo", 4, 0), (27, "vee", 5, 0), (31, "pass", 6, 0),
                (35, "cross", 5, -1), (39, "vee", 5, -10), (39.5f, "vee", 5, 10), (45, "salvo", 4, 0), (48, "vee", 5, 0),
            },
        },
        new()
        {
            Name = "RED CANYON", Top = "RED", Bottom = "CANYON", Ground = Ground.Canyon, Boss = BossType.Train, BossName = "ARMOURED TRAIN", BossHp = 40,
            FireA = 0.3f, FireB = 0.5f, CloudRate = 0,
            WavesA = new (float, string, int, float)[]
            {
                (2, "vee", 3, 0), (6, "sams", 2, 0), (10, "vee", 3, 0), (13, "arch", 1, 0), (16, "pass", 3, 0),
                (20, "sams", 3, 0), (24, "vee", 5, 0), (28, "arch", 1, 0), (31, "drones", 5, 0), (34, "sams", 4, 0),
                (38, "pass", 4, 0), (42, "vee", 5, 0), (46, "arch", 1, 0), (50, "sams", 3, 0), (53, "vee", 5, 0),
            },
            WavesB = new (float, string, int, float)[]
            {
                (1.5f, "vee", 5, 0), (5, "sams", 4, 0), (9, "arch", 1, 0), (12, "pass", 5, 0), (16, "vee", 5, 0),
                (19, "sams", 4, 0), (23, "arch", 1, 0), (26, "salvo", 3, 0), (30, "drones", 6, 0), (33, "sams", 5, 0),
                (37, "arch", 1, 0), (40, "pass", 5, 0), (44, "vee", 5, 0), (48, "sams", 4, 0),
            },
        },
        new()
        {
            Name = "NIGHT HARBOUR", Top = "NIGHT", Bottom = "HARBOUR", Ground = Ground.City, Boss = BossType.Battleship, BossName = "BATTLESHIP", BossHp = 50,
            FireA = 0.35f, FireB = 0.55f, Homing = 1.1f, CloudRate = 0.5f,
            WavesA = new (float, string, int, float)[]
            {
                (1.5f, "vee", 3, 0), (4, "lights", 3, 0), (8, "boats", 3, 0), (12, "vee", 5, -8), (16, "lights", 3, 0),
                (19, "cross", 4, 1), (23, "pass", 4, 0), (27, "boats", 4, 0), (30, "lights", 4, 0), (34, "vee", 5, 8),
                (38, "salvo", 3, 0), (42, "cross", 4, -1), (46, "lights", 3, 0), (50, "vee", 5, 0),
            },
            WavesB = new (float, string, int, float)[]
            {
                (1.5f, "lights", 3, 0), (4, "vee", 5, 0), (8, "boats", 4, 0), (12, "pass", 5, 0), (15, "lights", 4, 0),
                (19, "vee", 5, -12), (19.5f, "vee", 3, 12), (24, "boats", 5, 0), (28, "lights", 4, 0), (31, "cross", 5, 1),
                (35, "salvo", 4, 0), (39, "pass", 5, 0), (43, "lights", 4, 0), (47, "vee", 5, 0),
            },
        },
        new()
        {
            Name = "AURORA REACH", Top = "AURORA", Bottom = "REACH", Ground = Ground.Ice, Boss = BossType.Icebreaker, BossName = "ICEBREAKER", BossHp = 50,
            FireA = 0.35f, FireB = 0.55f, Homing = 1.15f, CloudRate = 0.6f, Bergs = true,
            WavesA = new (float, string, int, float)[]
            {
                (1.5f, "pass", 3, 0), (5, "vee", 3, 0), (8, "bergs", 3, 0), (12, "pass", 4, 0), (16, "drones", 5, 0),
                (20, "boats", 3, 0), (24, "pass", 4, 0), (27, "bergs", 4, 0), (31, "vee", 5, -10), (35, "pass", 5, 0),
                (39, "drones", 6, 0), (43, "bergs", 3, 0), (46, "pass", 5, 0), (51, "salvo", 3, 0),
            },
            WavesB = new (float, string, int, float)[]
            {
                (1.5f, "pass", 5, 0), (5, "drones", 6, 0), (9, "bergs", 4, 0), (12, "pass", 5, 0), (16, "vee", 5, 0),
                (20, "drones", 6, 0), (23, "pass", 6, 0), (27, "bergs", 4, 0), (30, "salvo", 4, 0), (34, "pass", 5, 0),
                (38, "drones", 7, 0), (42, "vee", 5, -10), (42.5f, "vee", 5, 10), (47, "pass", 6, 0),
            },
        },
        new()
        {
            Name = "THIN AIR", Top = "THIN", Bottom = "AIR", Ground = Ground.CloudSea, Boss = BossType.Fortress, BossName = "FORTRESS", BossHp = 70,
            FireA = 0.45f, FireB = 0.6f, Homing = 1.2f, CloudRate = 0.4f,
            WavesA = new (float, string, int, float)[]
            {
                (1.5f, "vee", 5, 0), (5, "drones", 6, 0), (9, "pass", 5, 0), (12, "salvo", 4, 0), (15, "cross", 5, 1),
                (19, "vee", 5, -12), (19.5f, "vee", 5, 12), (24, "drones", 7, 0), (28, "pass", 6, 0), (32, "salvo", 5, 0),
                (35, "cross", 5, -1), (39, "vee", 5, 0), (43, "drones", 7, 0), (47, "pass", 6, 0),
            },
            WavesB = new (float, string, int, float)[]
            {
                (1.5f, "drones", 7, 0), (4, "vee", 5, -10), (4.5f, "vee", 5, 10), (9, "salvo", 5, 0), (12, "pass", 6, 0),
                (16, "cross", 6, 1), (20, "drones", 8, 0), (24, "vee", 5, 0), (27, "salvo", 5, 0), (31, "pass", 6, 0),
                (35, "cross", 6, -1), (39, "drones", 8, 0), (43, "vee", 5, -12), (43.5f, "vee", 5, 12), (48, "salvo", 5, 0),
            },
        },
    };

    public static int Last => All.Length - 1;
}
