using System.Drawing;
using Core;
using Core.Fonts;
using Core.Effects;
using Core.Scores;
using Core.Sounds;
using DigDug.Bits;

public sealed partial class DigDugGame : IPlayableGameElement, IHighScoreGame
{
    private enum Scene { Ready, Mining, Hit, Cleared }
    private readonly List<Enemy> enemies = new();
    private readonly List<Rock> rocks = new();
    private readonly Particles debris = new(maxParticles: 72);
    private Tunnel tunnel = new();
    private Player miner = new();
    private Point entrance;
    private Scene scene;
    private int sceneTicks, frame, round, lives = 3, grace;
    private JoystickDirection stick;
    private bool pumping;
    private int nextDigSound;
    private Point hoseEnd;
    private int hoseLength;
    private Enemy? hooked;
    private const int PumpBurst = 30;
    public GameOverState State { get; private set; }
    public int FinalScore { get; private set; }
    public string HighScoreKey => "dig-dug-1p";
    public string HighScoreTitle => "DIG DUG";

    public DigDugGame() => LoadRound();
    public DigDugGame(IFontFactory fontFactory) : this() { }

    private void LoadRound()
    {
        round++;
        tunnel = new Tunnel();
        enemies.Clear();
        rocks.Clear();
        var layout = Mines.Rounds[round - 1];
        for (int y = 0; y < layout.Length; y++)
        for (int x = 0; x < layout[y].Length; x++)
        {
            char tile = layout[y][x];
            if (tile == '#') continue;
            var p = Tunnel.Center(y * Tunnel.Columns + x);
            tunnel.Carve(p);
            switch (tile)
            {
                case 'S': entrance = p; break;
                case 'P': case 'F': enemies.Add(new Enemy(p, tile == 'F')); break;
                case 'O': rocks.Add(new Rock(p)); break;
            }
        }
        Respawn();
    }

    private void Respawn()
    {
        miner = new Player { Position = entrance };
        foreach (var e in enemies) e.Reset();
        grace = 48;
        ChangeScene(Scene.Ready, 35);
    }

    private void ChangeScene(Scene next, int ticks)
    {
        scene = next;
        sceneTicks = ticks;
        hooked = null;
        hoseLength = 0;
    }

    public void HandleInput(IPlayerConsole console)
    {
        stick = console.ReadJoystick();
        pumping = console.ReadButtons().IsGreenPushed();
    }

    public void Update()
    {
        if (State != GameOverState.None) return;
        frame++;
        debris.Update();
        if (scene != Scene.Mining)
        {
            if (--sceneTicks > 0) return;
            switch (scene)
            {
                case Scene.Ready: scene = Scene.Mining; break;
                case Scene.Hit when lives == 0: State = GameOverState.EndOfGame; break;
                case Scene.Hit when enemies.Count == 0: ChangeScene(Scene.Cleared, 48); break;
                case Scene.Hit: Respawn(); break;
                case Scene.Cleared when round == Mines.Rounds.Length: State = GameOverState.Player1Wins; break;
                case Scene.Cleared: LoadRound(); break;
            }
            return;
        }
        if (grace > 0) grace--;
        if (pumping) Pump();
        else
        {
            hooked = null;
            hoseLength = 0;
            var before = miner.Position;
            miner.Move(stick, tunnel, rocks);
            if (miner.Position != before && frame >= nextDigSound)
            {
                nextDigSound = frame + 7;
                Sfx.PlayVaried(Sfx.Scrape, 0.6f);
            }
        }
        bool hit = UpdateRocks();
        foreach (var e in enemies)
        {
            if (e == hooked) continue;
            if (e.Inflation > 0) { e.Inflation--; continue; }
            if (e.Fygar && UpdateFire(e)) continue;
            e.Chase(tunnel, miner.Position, rocks, frame, round);
        }
        foreach (var e in enemies)
        {
            if (!e.Ghost && e.Inflation == 0 && Close(e.Position, miner.Position, 4)) hit = true;
            if (Flaming(e) && InFire(e, miner.Position)) hit = true;
        }
        if (hit && grace == 0)
        {
            lives--;
            Sfx.Play(Sfx.Die);
            ChangeScene(Scene.Hit, 36);
        }
        else if (enemies.Count == 0) { Sfx.Play(Sfx.LevelUp); ChangeScene(Scene.Cleared, 48); }
    }

    private static bool Close(Point a, Point b, int radius) =>
        Math.Abs(a.X - b.X) <= radius && Math.Abs(a.Y - b.Y) <= radius;

    private void Pump()
    {
        hoseLength = Math.Min(19, hoseLength + 3);
        hoseEnd = miner.Position;
        Enemy? target = null;
        for (int i = 0; i < hoseLength; i++)
        {
            var next = hoseEnd + miner.Facing;
            if (!tunnel.IsAir(next) || Rock.Blocks(rocks, next)) break;
            hoseEnd = next;
            foreach (var e in enemies)
            {
                if (hooked != null && e != hooked) continue;
                if (e.Ghost || !Close(e.Position, next, 2)) continue;
                target = e;
                break;
            }
            if (target != null) break;
        }
        hooked = target;
        if (target == null) return;
        target.FireTimer = 0;
        target.FireCooldown = 50;
        if (++target.Inflation < PumpBurst)
        {
            if (target.Inflation % 5 == 1) Sfx.Play(Sfx.Tick, 0.9f, 0.8f + target.Inflation * 0.02f);
            return;
        }
        Sfx.Play(Sfx.Pop);
        debris.Burst(target.Position.X - 2, target.Position.Y - 2, 4, 4, target.Fygar ? Color.LimeGreen : Color.OrangeRed, 14);
        FinalScore += 100 + 50 * SoilBand(target.Position.Y);
        enemies.Remove(target);
        hooked = null;
        hoseLength = 0;
    }

    private static int SoilBand(int y) => Math.Clamp((y - Tunnel.Top) / 14, 0, 3);
    private static bool Flaming(Enemy e) => e.FireTimer > 0 && e.FireTimer <= 12;

    private int FlameLength(Enemy e)
    {
        int length = 0, dx = e.Left ? -1 : 1;
        for (int i = 1; i <= 17; i++)
        {
            var p = new Point(e.Position.X + dx * i, e.Position.Y);
            if (!tunnel.IsAir(p) || Rock.Blocks(rocks, p)) break;
            length = i;
        }
        return length;
    }

    private bool InFire(Enemy e, Point p)
    {
        int ahead = (p.X - e.Position.X) * (e.Left ? -1 : 1);
        return Math.Abs(p.Y - e.Position.Y) <= 3 && ahead >= 0 && ahead <= FlameLength(e) + 2;
    }

    private bool UpdateFire(Enemy e)
    {
        if (e.FireTimer > 0) { e.FireTimer--; return true; }
        if (e.FireCooldown > 0) { e.FireCooldown--; return false; }
        if (Math.Abs(e.Position.Y - miner.Position.Y) > 3) return false;
        e.Left = miner.Position.X < e.Position.X;
        if (!InFire(e, miner.Position)) return false;
        Sfx.Play(Sfx.Alarm, 0.7f);
        e.FireTimer = 36; // 24 frames of warning, then 12 frames of flame.
        e.FireCooldown = 95;
        return true;
    }

    private bool UpdateRocks()
    {
        bool hit = false;
        for (int i = rocks.Count - 1; i >= 0; i--)
        {
            var rock = rocks[i];
            for (int step = 0; step < 2; step++)
            {
                var below = new Point(rock.Position.X, rock.Position.Y + 5);
                if (!tunnel.IsAir(below) || Rock.Blocks(rocks, below))
                {
                    if (rock.Falling)
                    {
                        debris.Shatter(rock.Position.X - 2, rock.Position.Y - 2, 5, 4, Color.Silver);
                        Sfx.Play(Sfx.Thud);
                        rocks.RemoveAt(i);
                    }
                    break;
                }
                if (!rock.Falling && ++rock.Wobble < 32) break;
                rock.Falling = true;
                rock.Position.Offset(0, 1);
                if (Close(rock.Position, miner.Position, 5)) hit = true;
                for (int j = enemies.Count - 1; j >= 0; j--)
                {
                    if (!Close(rock.Position, enemies[j].Position, 5)) continue;
                    if (hooked == enemies[j]) hooked = null;
                    enemies.RemoveAt(j);
                    Sfx.Play(Sfx.Pop, 1, 0.8f);
                    FinalScore += rock.Crushed++ == 0 ? 200 : 400;
                }
            }
        }
        return hit;
    }
}
