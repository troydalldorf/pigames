using static Designer;

/// <summary>The briefs the designer turned into GearWorks/Workshop.cs. Re-running a brief with the
/// same seed reproduces its workshop, so a bench can be retuned here and pasted back.</summary>
static class Drafts
{
    public static readonly Draft[] All =
    {
        // Hall 1: APPRENTICE. One idea each: fit, reverse, ratio, diagonal, bolts, scarce stock, sharing.
        new("FIRST MESH", "FIT ONE GEAR", 0, Parts: 1, Holes: 6, Slack: "S1 M1 L1", MaxSolutions: 1, Seed: 1),
        new("REVERSE", "EACH MESH TURNS BACK", 0, Parts: 2, Holes: 9, Slack: "S1 M1", MaxSolutions: 1, Seed: 2),
        new("SMALL IS FAST", "SPEED IS SIZE", 0, Parts: 2, Holes: 11, Slack: "M1 L1", MotorSize: 3, MachineSizes: "S", MaxSolutions: 1, Seed: 3),
        new("CORNER MESH", "M AND L MESH 6 BY 8", 0, Parts: 2, Diagonals: 1, Holes: 12, Slack: "S1 M1", MaxSolutions: 1, Seed: 4),
        new("BOLTED DOWN", "BIG GEARS HIT BOLTS", 0, Parts: 3, Bolts: 3, Holes: 14, Slack: "L1 M1", MaxSolutions: 1, Seed: 5),
        new("SHORT STOCK", "EVERY PART COUNTS", 0, Parts: 4, Diagonals: 1, Holes: 17, Slack: "", MaxSolutions: 1, Seed: 6),
        new("SHARE THE DRIVE", "ONE GEAR, TWO JOBS", 0, Parts: 3, Machines: 2, Holes: 18, Slack: "M1 S1", MaxSolutions: 1, Seed: 7),

        // Hall 2: CLOCKROOM. Bells that must stay still, stray idlers, odd loops, a second motor.
        new("QUIET BELL", "BELLS STAY STILL", 1, Parts: 3, Bells: 1, Holes: 17, Slack: "S1 L1", MaxSolutions: 1, Seed: 8),
        new("STRAY IDLERS", "ODD LOOPS LOCK", 1, Parts: 4, Idlers: 2, Holes: 19, Slack: "M1 S1", MaxSolutions: 1, Seed: 9),
        new("TWIN MOTORS", "THE CCW MOTOR", 1, Parts: 4, Machines: 2, SecondMotor: true, Holes: 21, Slack: "M1 L1", MaxSolutions: 1, Seed: 10),
        new("CROSSWIND", "SAME SPEED, OTHER WAY", 1, Parts: 5, Machines: 2, Bells: 1, Diagonals: 1, Holes: 22, Slack: "S1 M1", MaxSolutions: 1, Seed: 11),
        new("BELL TOWER", "TWO BELLS", 1, Parts: 5, Bells: 2, Bolts: 2, Holes: 24, Slack: "L1 M1", MaxSolutions: 1, Seed: 12),
        new("IDLER YARD", "USE WHAT IS BOLTED", 1, Parts: 5, Idlers: 3, Diagonals: 2, Holes: 24, Slack: "S1 L1", MaxSolutions: 1, Seed: 13),
        new("CLOCK SPRING", "THREE MACHINES", 1, Parts: 5, Machines: 3, Bells: 1, Holes: 26, Slack: "M1 S1", MaxSolutions: 1, Seed: 14),
        new("ESCAPEMENT", "THE CLOCKROOM TEST", 1, Parts: 6, Machines: 3, Bells: 2, Idlers: 1, SecondMotor: true, Diagonals: 1, Holes: 28, Slack: "M1 L1", MaxSolutions: 1, Seed: 15),

        // Hall 3: GEARBOX HALL. Compound shafts: front and rear decks, flips, two-stage ratios.
        new("TWO DECKS", "COMPOUND SHAFTS", 2, Parts: 2, Compounds: 1, Holes: 12, Slack: "M1", MaxSolutions: 1, Seed: 16),
        new("FLIP SIDE", "FLIP THE COMPOUND", 2, Parts: 3, Compounds: 1, Bolts: 2, Holes: 15, Slack: "S1", MaxSolutions: 1, Seed: 17),
        new("BACK TO FRONT", "TWO SHAFTS, TWO DECKS", 2, Parts: 3, Compounds: 2, Holes: 16, Slack: "M1", MaxSolutions: 1, Seed: 18),
        new("STEP RATIOS", "RATIOS MULTIPLY", 2, Parts: 4, Compounds: 2, Bells: 1, Holes: 20, Slack: "S1 L1", MaxSolutions: 1, Seed: 19),
        new("GEAR TRAIN", "A TWO STAGE TRAIN", 2, Parts: 5, Compounds: 2, Bells: 1, Diagonals: 1, Holes: 23, Slack: "M1 L1", MaxSolutions: 1, Seed: 20),
        new("TWO RATIOS", "FAST AND SLOW", 2, Parts: 5, Compounds: 2, Machines: 2, Holes: 24, Slack: "S1 M1", MaxSolutions: 1, Seed: 21),
        new("DECK SWITCH", "IDLERS ON TWO DECKS", 2, Parts: 6, Compounds: 2, Idlers: 2, Diagonals: 2, Holes: 27, Slack: "S1 L1", MaxSolutions: 1, Seed: 22),
        new("GEARBOX", "THE GEARBOX TEST", 2, Parts: 7, Compounds: 3, Machines: 3, Bells: 1, Holes: 30, Slack: "M1 S1", MaxSolutions: 1, Seed: 23),

        // Hall 4: FOUNDRY. Everything at once: long compound trains, bells, two motors, diagonals.
        new("FURNACE", "HEAT AND HUSH", 3, Parts: 6, Compounds: 2, Machines: 2, Bells: 2, Holes: 30, Slack: "S1 L1", MaxSolutions: 1, Tries: 2500, Seed: 24),
        new("BELLWORKS", "THREE BELLS", 3, Parts: 7, Compounds: 2, Machines: 2, Bells: 3, Holes: 34, Slack: "L1 M1", MaxSolutions: 1, Tries: 2500, Seed: 202),
        new("CROSSHEAD", "STRAY IRON", 3, Parts: 8, Compounds: 2, Machines: 3, Idlers: 2, Bolts: 3, Holes: 34, Slack: "S1 M1", MaxSolutions: 1, Tries: 2500, Seed: 28),
        new("TWIN DRIVE", "TWO MOTORS, THREE JOBS", 3, Parts: 7, Compounds: 2, Machines: 3, SecondMotor: true, Holes: 32, Slack: "M1 L1", MaxSolutions: 1, Tries: 2500, Seed: 25),
        new("ROLLING MILL", "FOUR SHAFTS", 3, Parts: 8, Compounds: 4, Machines: 2, Diagonals: 2, Holes: 32, Slack: "S1 M1", MaxSolutions: 1, Tries: 2500, Seed: 26),
        new("STEAM HAMMER", "DEEP REDUCTION", 3, Parts: 9, Compounds: 4, Machines: 2, Bells: 2, Diagonals: 1, Holes: 36, Slack: "M1 L1", MaxSolutions: 1, Tries: 2500, Seed: 29),
        new("POWER STATION", "TWO MOTORS AGAIN", 3, Parts: 9, Compounds: 3, Machines: 3, Bells: 1, SecondMotor: true, Holes: 36, Slack: "S1 M1", MaxSolutions: 1, Tries: 2500, Seed: 30),
        new("GRAND ENGINE", "THE WHOLE WORKS", 3, Parts: 10, Compounds: 4, Machines: 3, Bells: 2, Idlers: 1, Diagonals: 1, Holes: 40, Slack: "S1 M1 L1", MaxSolutions: 1, Tries: 2500, Seed: 303),
    };

    public static void Run(string[] which)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < All.Length; i++)
        {
            if (which.Length > 0 && !which.Contains((i + 1).ToString())) continue;
            var d = All[i];
            if (int.TryParse(Environment.GetEnvironmentVariable("GEARWORKS_SEED"), out int seed)) d = d with { Seed = seed };
            var spec = Build(d, Console.Out);
            Console.WriteLine(spec == null ? $"        // FAILED {d.Name}" :
                $"        new GearLevel(\"{d.Name}\", \"{d.Lesson}\", {d.Hall}, \"{spec}\"),");
            Console.Error.WriteLine($"{i + 1} {d.Name}: {sw.ElapsedMilliseconds} ms");
        }
    }
}
