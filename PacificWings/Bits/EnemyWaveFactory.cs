using PacificWings.Bits.Movements;

namespace PacificWings.Bits;

internal static class EnemyWaveFactory
{
    /// <summary>Midway's five sorties, kept for the sim and anything that counts them.</summary>
    public static int MissionCount => Sector.All[0].Sorties.Length;

    public static int WaveCount(Sector sector, int sortie) => sector.Sorties[sortie - 1].Length;

    /// <summary>
    /// Builds one wave. Midway's formations are built exactly as before (the classic game);
    /// <paramref name="convoy"/> gives dive bombers and torpedo boats their targets.
    /// </summary>
    public static EnemyWave CreateWave(Sector sector, int sortie, int wave, IReadOnlyList<Friendly> convoy)
    {
        var formation = sector.Sorties[sortie - 1][wave];
        var mission = sector.Level(sortie);
        var last = wave == WaveCount(sector, sortie) - 1;
        var supply = wave % 2 == 0 && !last;
        var random = new Random(sector.Number * 1000 + sortie * 37 + wave);
        switch (formation)
        {
            case Formation.East or Formation.West or Formation.Loop or Formation.Line
                or Formation.Bombers or Formation.Boats or Formation.Flagship:
                return Classic(formation, mission, supply);
        }

        var result = new EnemyWave();
        switch (formation)
        {
            case Formation.Subs:
                for (int i = 0; i < 3; i++)
                    result.Add(new Enemy(EnemyKind.Sub, AircraftArt.Submarine,
                        new Drift(10 + random.Next(44), -8 - i * 16, 0.5f, 3, i * 1.3f, sub: true),
                        0.5f, mission, i, supply && i == 1, health: 3, interval: 46, width: 7, height: 10));
                break;
            case Formation.TorpedoBoats:
            {
                var targets = convoy.Where(f => !f.Sunk).ToList();
                for (int i = 0; i < 3; i++)
                {
                    var y = targets.Count > 0 ? targets[i % targets.Count].Y : 24 + i * 9;
                    result.Add(new Enemy(EnemyKind.TorpedoBoat, AircraftArt.TorpedoBoat,
                        new DelayedRoute(new Crossing(i % 2 == 0, y, 0.42f + 0.04f * mission, 0), i * 45),
                        0.5f, mission, i, supply && i == 1, health: 3, interval: 70, width: 9, height: 7));
                }
                break;
            }
            case Formation.DiveBombers:
            {
                var targets = convoy.Where(f => !f.Sunk).ToList();
                for (int i = 0; i < 3; i++)
                    result.Add(new Enemy(EnemyKind.DiveBomber, AircraftArt.Fighter,
                        new DelayedRoute(new DiveAttack(8 + random.Next(48)), i * 28),
                        0.8f, mission, i, supply && i == 1, health: 2, interval: 90)
                    {
                        Target = targets.Count > 0 ? targets[(i + sortie) % targets.Count] : null
                    });
                break;
            }
            case Formation.Lights:
                for (int i = 0; i < 2; i++)
                    result.Add(new Enemy(EnemyKind.Searchlight, AircraftArt.Searchlight,
                        new Drift(i == 0 ? 10 + random.Next(10) : 44 + random.Next(10), -6 - i * 26, 0.5f, 0, i * 2.1f),
                        0, mission, i, supply && i == 0, health: 3, width: 9, height: 7));
                break;
            case Formation.Nests:
                for (int i = 0; i < 3; i++)
                    result.Add(new Enemy(EnemyKind.Nest, AircraftArt.Nest,
                        new Drift(8 + i * 22 + random.Next(6), -6 - i * 12, 0.5f),
                        0, mission, i, supply && i == 1, health: 3, interval: 58, width: 9, height: 7));
                break;
            case Formation.Chasers:
                for (int i = 0; i < 5; i++)
                    result.Add(new Enemy(EnemyKind.Chaser, AircraftArt.Fighter,
                        new Climb(10 + random.Next(44), i * 9, i * 1.7f),
                        0.95f, mission, i, supply && i == 2, health: 1, interval: 80));
                break;
            case Formation.Tender:
                result.Add(new Enemy(EnemyKind.Tender, AircraftArt.Tender, new Patrol(18, 12, 60), 0.3f, mission, 0, false,
                    health: 4, interval: 60));
                break;
            case Formation.FlyingBoat:
                result.Add(new Enemy(EnemyKind.FlyingBoat, AircraftArt.FlyingBoat, new Circle(32, 24, 12), 0.6f, mission, 0, false,
                    health: 40, interval: 40));
                break;
            case Formation.Cruiser:
                result.Add(new Enemy(EnemyKind.Cruiser, AircraftArt.Cruiser, new Patrol(17, 20, 70), 0.4f, mission, 0, false,
                    health: 36, interval: 42));
                break;
            case Formation.Fortress:
                result.Add(new Enemy(EnemyKind.Fortress, AircraftArt.Fortress, new Patrol(18, 7, 80, 0.3f), 0, mission, 0, false,
                    health: 34, interval: 40));
                break;
            case Formation.Battery:
            {
                var battery = new Enemy(EnemyKind.Battery, AircraftArt.Battery, new Patrol(17, 4, 90, 0.4f), 0, mission, 0, false,
                    health: 30, interval: 46) { Shielded = true };
                result.Add(battery);
                var spots = new[] { (-15, 4), (15, 4), (0, 9) };
                for (int i = 0; i < spots.Length; i++)
                    result.Add(new Enemy(EnemyKind.Searchlight, AircraftArt.Searchlight,
                        new Mounted(battery, spots[i].Item1, spots[i].Item2, i * 2.1f), 0, mission, i, false, health: 3, width: 9, height: 7)
                    {
                        Parent = battery
                    });
                break;
            }
            case Formation.Battleship:
            {
                var ship = new Enemy(EnemyKind.Battleship, AircraftArt.Turret, new Patrol(24, 5, 110, 0.25f), 0, mission, 0, false,
                    health: 4, interval: 9999, width: 22, height: 52) { Shielded = true };
                result.Add(ship);
                var spots = new[] { (-5, -15), (5, -15), (0, 11), (0, 18) };
                for (int i = 0; i < spots.Length; i++)
                    result.Add(new Enemy(EnemyKind.Turret, AircraftArt.Turret,
                        new Mounted(ship, spots[i].Item1, spots[i].Item2), 0, mission, i, false, health: 6, interval: 56, width: 9, height: 7)
                    {
                        Parent = ship
                    });
                break;
            }
        }
        return result;
    }

    private static EnemyWave Classic(Formation formation, int mission, bool supply)
    {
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
        return new EnemyWave(new EnemyWaveInfo(kind, sprite, count, speed, route, supply), mission);
    }

    /// <summary>Holds an enemy off screen for a few steps, so a formation arrives one by one.</summary>
    private sealed class DelayedRoute : IMovementStrategy
    {
        private readonly IMovementStrategy inner;
        private int wait;

        public DelayedRoute(IMovementStrategy inner, int wait) => (this.inner, this.wait) = (inner, wait);

        public Point StartPosition => inner.StartPosition;

        public bool Move(Enemy ship)
        {
            if (wait-- > 0) return true;
            return inner.Move(ship);
        }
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
