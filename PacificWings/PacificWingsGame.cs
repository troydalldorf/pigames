using System.Drawing;
using Core;
using Core.Display;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using PacificWings.Bits;

namespace PacificWings;

public sealed class PacificWingsGame : IPlayableGameElement, IHighScoreGame
{
    private enum Phase { Briefing, Flying, Crashed, Cleared }
    private sealed class Pickup
    {
        public int X, Y, Age;
    }

    private readonly record struct Burst(int X, int Y, int Start);
    private readonly Player player = new();
    private readonly Ocean ocean = new();
    private readonly List<Bullet> hostileFire = new();
    private readonly List<Pickup> supplies = new();
    private readonly List<Burst> bursts = new();
    private readonly IFont scoreFont;
    private EnemyWave wave;
    private int mission = 1, waveIndex, tick, timer = 65;
    private Phase phase = Phase.Briefing;
    private JoystickDirection direction;

    public PacificWingsGame(IFontFactory fontFactory)
    {
        scoreFont = fontFactory.GetFont(LedFontType.Font4x6);
        wave = EnemyWaveFactory.CreateWave(mission, waveIndex);
    }

    public string HighScoreKey => "pacific-wings";
    public string HighScoreTitle => "PACIFIC WINGS";
    public int FinalScore { get; private set; }
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console) => direction = console.ReadJoystick();

    public void Update()
    {
        if (State != GameOverState.None) return;
        tick++;
        ocean.Update();
        bursts.RemoveAll(b => tick - b.Start >= 14);
        if (phase != Phase.Flying)
        {
            if (--timer > 0) return;
            switch (phase)
            {
                case Phase.Crashed when player.Lives == 0:
                    State = GameOverState.EndOfGame;
                    return;
                case Phase.Crashed:
                    player.Respawn();
                    break;
                case Phase.Cleared when mission == EnemyWaveFactory.MissionCount:
                    State = GameOverState.Player1Wins;
                    return;
                case Phase.Cleared:
                    mission++;
                    waveIndex = 0;
                    wave = EnemyWaveFactory.CreateWave(mission, waveIndex);
                    phase = Phase.Briefing;
                    timer = 40;
                    return;
            }
            phase = Phase.Flying;
        }

        player.Fly(direction);
        wave.Update(player, hostileFire, EnemyDown);
        foreach (var shot in hostileFire) shot.Update();
        hostileFire.RemoveAll(b => b.Offscreen);
        MoveSupplies();
        if (player.Vulnerable && (wave.Touches(player) || hostileFire.Exists(b => player.Hitbox.Contains(b.X, b.Y))))
        {
            bursts.Add(new Burst(player.X, player.Y, tick));
            Sfx.Play(Sfx.Die);
            player.Hit();
            hostileFire.Clear();
            phase = Phase.Crashed;
            timer = 30;
            return;
        }
        if (!wave.IsComplete) return;
        if (++waveIndex < EnemyWaveFactory.WaveCount(mission))
            wave = EnemyWaveFactory.CreateWave(mission, waveIndex);
        else
        {
            FinalScore += 500 * mission;
            Sfx.Play(Sfx.BigClear);
            phase = Phase.Cleared;
            timer = 54;
            player.Bullets.Clear();
            hostileFire.Clear();
            supplies.Clear();
        }
    }

    private void EnemyDown(Enemy enemy)
    {
        FinalScore += enemy.Points;
        bursts.Add(new Burst(enemy.X, enemy.Y, tick));
        Sfx.PlayVaried(enemy.Kind == EnemyKind.Flagship ? Sfx.BigExplosion : Sfx.SmallExplosion, 0.7f);
        if (enemy.HasUpgrade)
            supplies.Add(new Pickup { X = Math.Clamp(enemy.X, 3, 60), Y = enemy.Y });
    }

    private void MoveSupplies()
    {
        for (int i = supplies.Count - 1; i >= 0; i--)
        {
            var p = supplies[i];
            p.Age++;
            if (p.Age % 2 == 0) p.Y++;
            if (Math.Abs(p.X - player.X) <= 6 && Math.Abs(p.Y - player.Y) <= 5)
            {
                player.Upgrade();
                Sfx.Play(Sfx.PowerUp);
                FinalScore += 100;
                supplies.RemoveAt(i);
            }
            else if (p.Y > 66) supplies.RemoveAt(i);
        }
    }

    public void Draw(IDisplay display)
    {
        ocean.Draw(display);
        if (phase is Phase.Flying or Phase.Crashed)
        {
            wave.Draw(display);
            foreach (var p in supplies)
            {
                var rim = p.Age % 14 < 7 ? Color.Gold : Color.Orange;
                display.DrawRectangle(p.X - 2, p.Y - 2, 5, 5, rim, Color.DarkSlateBlue);
                display.DrawLine(p.X - 1, p.Y, p.X, p.Y - 1, Color.White);
                display.DrawLine(p.X, p.Y - 1, p.X + 1, p.Y, Color.White);
                display.SetPixel(p.X, p.Y + 1, Color.White);
            }
        }
        if (phase != Phase.Crashed) player.Draw(display);
        foreach (var shot in hostileFire) shot.Draw(display, true);
        foreach (var burst in bursts)
        {
            int age = tick - burst.Start;
            int r = 1 + age / 3;
            var color = age < 4 ? Color.LightYellow : age < 9 ? Color.Orange : Color.OrangeRed;
            display.DrawCircle(burst.X, burst.Y, r, color);
            if (age < 7) display.DrawRectangle(burst.X - 1, burst.Y - 1, 3, 3, Color.Gold, Color.White);
        }
        display.DrawRectangle(0, 0, 64, 7, Color.FromArgb(6, 23, 38), Color.FromArgb(6, 23, 38));
        scoreFont.DrawText(display, 1, 6, Color.Ivory, FinalScore.ToString("D5"));
        for (int i = 0; i < 3; i++)
            display.DrawLine(32 + i * 3, 4, 32 + i * 3, 2, i < player.Weapon ? Color.Gold : Color.DarkSlateGray);
        for (int i = 0; i < player.Lives; i++)
        {
            int x = 47 + i * 6;
            display.DrawLine(x, 1, x, 5, Color.PaleTurquoise);
            display.DrawLine(x - 2, 2, x + 2, 2, Color.PaleTurquoise);
            display.DrawLine(x - 1, 5, x + 1, 5, Color.PaleTurquoise);
        }
        if (phase == Phase.Briefing)
            Banner(display, mission == 1 ? "MIDWAY 1942" : "MIDWAY", $"SORTIE {mission}");
        if (phase == Phase.Cleared)
            Banner(display, mission == EnemyWaveFactory.MissionCount ? "MIDWAY SECURE" : "SECTOR CLEAR", $"+{500 * mission}");
    }

    private static void Banner(IDisplay display, string title, string subtitle)
    {
        var navy = Color.FromArgb(11, 34, 47);
        display.DrawRectangle(4, 21, 56, 20, navy, navy);
        display.DrawLine(9, 21, 54, 21, Color.DarkKhaki);
        display.DrawLine(9, 40, 54, 40, Color.DarkKhaki);
        TinyFont.DrawCentered(display, 32, 25, Color.Ivory, title);
        TinyFont.DrawCentered(display, 32, 33, Color.Gold, subtitle);
    }
}
