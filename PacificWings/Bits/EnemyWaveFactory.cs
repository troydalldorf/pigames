using PacificWings.Bits.Movements;

namespace PacificWings.Bits;

internal static class EnemyWaveFactory
{
    private enum Formation { East, West, Loop, Line, Bombers, Boats, Flagship }
    private static readonly Formation[][] Missions =
    {
        new[] { Formation.East, Formation.West, Formation.Line, Formation.Bombers },
        new[] { Formation.Line, Formation.Loop, Formation.Boats, Formation.West },
        new[] { Formation.West, Formation.Bombers, Formation.East, Formation.Loop, Formation.Boats },
        new[] { Formation.Boats, Formation.Loop, Formation.Bombers, Formation.Line, Formation.East },
        new[] { Formation.Loop, Formation.West, Formation.Boats, Formation.Bombers, Formation.Flagship }
    };
    public static int MissionCount => Missions.Length;
    public static int WaveCount(int mission) => Missions[mission - 1].Length;

    public static EnemyWave CreateWave(int mission, int wave)
    {
        var formation = Missions[mission - 1][wave];
        var kind = formation switch
        {
            Formation.Bombers => EnemyKind.Bomber,
            Formation.Boats => EnemyKind.Boat,
            Formation.Flagship => EnemyKind.Flagship,
            _ => EnemyKind.Fighter
        };
        var sprite = kind switch
        {
            EnemyKind.Bomber => AircraftArt.Bomber,
            EnemyKind.Boat => AircraftArt.PatrolBoat,
            EnemyKind.Flagship => AircraftArt.Flagship,
            _ => AircraftArt.Fighter
        };
        int count = formation switch
        {
            Formation.Flagship => 1, Formation.Boats => 2, Formation.Bombers => 3,
            Formation.Line => 5, _ => 4 + mission / 2
        };
        float speed = kind switch
        {
            EnemyKind.Fighter => 0.85f + mission * 0.06f,
            EnemyKind.Bomber => 0.66f,
            _ => 0.50f
        };
        IMovementStrategyFactory route = formation switch
        {
            Formation.East => new TopLeftToBottomRight(6, sprite),
            Formation.West => new TopRightToBottomLeft(6, sprite),
            Formation.Loop => new Loop(9, sprite),
            Formation.Flagship => new FlagshipPatrol(),
            _ => new TopDown(count, (64 / count) - sprite.Width, sprite)
        };
        return new EnemyWave(new EnemyWaveInfo(kind, sprite, count, speed, route, wave % 2 == 0 && wave < WaveCount(mission) - 1), mission);
    }

    private sealed class FlagshipPatrol : IMovementStrategyFactory, IMovementStrategy
    {
        private int tick;
        public Point StartPosition => new(32, -10);
        public IMovementStrategy Create(int no) => this;

        public bool Move(Enemy ship)
        {
            tick++;
            ship.Y = Math.Min(20, -10 + tick / 3);
            ship.X = 32 + (int)(11 * Math.Sin(tick / 51.0));
            return true;
        }
    }
}
