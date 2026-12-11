using System.Drawing;
using System.Numerics;
using Core;
using Core.Effects;
using Core.Sounds;
using Core.Scores;

namespace GeometryWars;

public sealed partial class GeometryWarsGame : IPlayableGameElement, IHighScoreGame
{
    private enum Phase { Ready, Playing, Over }
    private enum Kind { Diamond, Spinner, Splitter, Shard }
    private sealed class Enemy
    {
        public readonly Kind Kind;
        public Vector2 Position;
        public Enemy(Kind kind, Vector2 position)
        {
            Kind = kind;
            Position = position;
        }
        public int Age;
    }

    private record struct Shot(Vector2 Position, Vector2 Velocity);
    private record struct Geom(Vector2 Position, int Life);
    private static readonly Vector2 Center = new(31.5f, 35);
    private readonly Random random;
    private readonly List<Enemy> enemies = new();
    private readonly List<Shot> shots = new();
    private readonly List<Geom> geoms = new();
    private readonly Particles sparks = new(gravity: 0, maxParticles: 70);
    private Vector2 ship = Center, aim = -Vector2.UnitY, stick;
    private Phase phase;
    private Buttons buttons, pressed;
    private int tick, wave, lives = 3, bombs = 2, multiplier = 1;
    private int remaining, spawnIn, shield, reload, overAge;
    private Ring? blast;

    public GeometryWarsGame() : this(new Random()) { }
    internal GeometryWarsGame(Random random) => this.random = random;

    public int FinalScore { get; private set; }
    public string HighScoreKey => "geometry-wars";
    public string HighScoreTitle => "GEOMETRY WARS";
    public GameOverState State => phase == Phase.Over && overAge >= 50
        ? GameOverState.EndOfGame : GameOverState.None;

    public void HandleInput(IPlayerConsole console)
    {
        var direction = console.ReadJoystick();
        stick = new Vector2((direction.IsRight() ? 1 : 0) - (direction.IsLeft() ? 1 : 0),
            (direction.IsDown() ? 1 : 0) - (direction.IsUp() ? 1 : 0));
        stick = Unit(stick);
        var next = console.ReadButtons();
        pressed |= next & ~buttons;
        buttons = next;
    }

    public void Update()
    {
        tick++;
        sparks.Update();
        blast?.Update();
        if (phase == Phase.Ready)
        {
            if (pressed.IsGreenPushed())
            {
                phase = Phase.Playing;
                NextWave();
            }
        }
        else if (phase == Phase.Over) overAge++;
        else PlayFrame();
        pressed = Buttons.None;
    }

    private void NextWave()
    {
        wave++;
        if (wave > 1) Sfx.Play(Sfx.LevelUp);
        remaining = Math.Min(8 + wave * 3, 40);
        spawnIn = 0;
        if (wave > 1) bombs = Math.Min(3, bombs + 1);
    }

    private void PlayFrame()
    {
        if (shield > 0) shield--;
        ship = Vector2.Clamp(ship + stick * 1.15f, new(4, 11), new(59, 59));

        if (remaining > 0 && --spawnIn <= 0)
        {
            Spawn();
            remaining--;
            spawnIn = Math.Max(9, 28 - wave * 2);
        }

        if (pressed.IsRedPushed() && bombs > 0)
        {
            bombs--;
            Sfx.Play(Sfx.BigExplosion, 0.8f);
            blast = new Ring(ship.X, ship.Y, 4, 84) { Color = Color.White, AltColor = Gold };
            foreach (var enemy in enemies) Explode(enemy.Position, Tint(enemy.Kind), 4);
            enemies.Clear();
        }

        if (!buttons.IsBluePushed())
        {
            var target = enemies.MinBy(e => Vector2.DistanceSquared(ship, e.Position));
            if (target != null) aim = Unit(target.Position - ship);
            else if (stick != Vector2.Zero) aim = stick;
        }
        if (reload > 0) reload--;
        if (buttons.IsGreenPushed() && reload == 0)
        {
            shots.Add(new Shot(ship + aim * 3, aim * 2.4f));
            reload = 4;
            Sfx.PlayVaried(Sfx.Laser, 0.4f);
        }
        MoveShots();
        MoveEnemies();
        CollectGeoms();
        if (phase == Phase.Playing && remaining == 0 && enemies.Count == 0) NextWave();
    }

    private void Spawn()
    {
        int edge = random.Next(4);
        float t = random.NextSingle();
        var pos = edge switch
        {
            0 => new Vector2(4 + t * 55, 11), 1 => new Vector2(4 + t * 55, 59),
            2 => new Vector2(4, 11 + t * 48), _ => new Vector2(59, 11 + t * 48)
        };
        if (Vector2.DistanceSquared(ship, pos) < 18 * 18) pos = Center * 2 - pos;
        var kind = (Kind)random.Next(Math.Min(wave + 1, 3));
        enemies.Add(new Enemy(kind, pos));
    }

    private void MoveShots()
    {
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            var shot = shots[i];
            shot.Position += shot.Velocity;
            int hit = enemies.FindIndex(e => e.Age >= 12 &&
                Vector2.DistanceSquared(e.Position, shot.Position) < 9);
            if (hit >= 0)
            {
                var enemy = enemies[hit];
                enemies.RemoveAt(hit);
                Explode(enemy.Position, Tint(enemy.Kind), 6);
                if (enemy.Kind == Kind.Splitter) Sfx.PlayVaried(Sfx.SmallExplosion, 0.7f); else Sfx.PlayVaried(Sfx.Pop, 0.7f);
                FinalScore += (enemy.Kind == Kind.Splitter ? 50 : 25) * multiplier;
                if (enemy.Kind != Kind.Shard) geoms.Add(new Geom(enemy.Position, 150));
                if (enemy.Kind == Kind.Splitter)
                    for (int side = -1; side <= 1; side += 2)
                        {
                            var pos = enemy.Position + new Vector2(side * 2, 0);
                            enemies.Add(new Enemy(Kind.Shard, Vector2.Clamp(pos, new(3, 10), new(60, 60))));
                        }
            }
            if (hit >= 0 || shot.Position.X is < 1 or > 62 || shot.Position.Y is < 8 or > 62)
                shots.RemoveAt(i);
            else shots[i] = shot;
        }
    }

    private void MoveEnemies()
    {
        foreach (var enemy in enemies)
        {
            if (++enemy.Age < 12) continue;
            var heading = Unit(ship - enemy.Position);
            if (enemy.Kind == Kind.Spinner)
                heading += new Vector2(-heading.Y, heading.X) * MathF.Sin(enemy.Age * 0.1f);
            float speed = enemy.Kind == Kind.Shard ? 0.94f : enemy.Kind == Kind.Splitter ? 0.36f : 0.52f;
            enemy.Position = Vector2.Clamp(enemy.Position + heading * (speed + Math.Min(0.25f, wave * 0.02f)),
                new(3, 10), new(60, 60));
            if (shield == 0 && Vector2.DistanceSquared(ship, enemy.Position) < 10)
            {
                Explode(ship, Hull, 24);
                Sfx.Play(Sfx.Die);
                enemies.Clear();
                shots.Clear();
                geoms.Clear();
                multiplier = 1;
                if (--lives == 0) phase = Phase.Over;
                else
                {
                    ship = Center;
                    shield = 65;
                    spawnIn = 15;
                }
                return;
            }
        }
    }

    private void CollectGeoms()
    {
        for (int i = geoms.Count - 1; i >= 0; i--)
        {
            var geom = geoms[i];
            float distance = Vector2.DistanceSquared(ship, geom.Position);
            if (distance < 9)
            {
                multiplier = Math.Min(9, multiplier + 1);
                Sfx.Play(Sfx.Pickup, 0.6f, 1 + multiplier * 0.06f);
                geoms.RemoveAt(i);
                continue;
            }
            if (distance < 64) geom.Position += Unit(ship - geom.Position) * 0.9f;
            if (--geom.Life == 0) geoms.RemoveAt(i);
            else geoms[i] = geom;
        }
    }

    private static Vector2 Unit(Vector2 direction) =>
        direction.LengthSquared() > 0.0001f ? Vector2.Normalize(direction) : Vector2.Zero;

    private void Explode(Vector2 at, Color color, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float a = random.NextSingle() * MathF.Tau;
            float v = 0.4f + random.NextSingle();
            sparks.Add(at.X, at.Y, v * MathF.Cos(a), v * MathF.Sin(a), color, random.Next(8, 16));
        }
    }
}
