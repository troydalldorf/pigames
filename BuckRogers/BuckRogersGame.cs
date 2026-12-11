using System.Drawing;
using Core;
using Core.Scores;
using Core.Sounds;

public sealed partial class BuckRogersGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights
{
    private enum Stage { Title, Pylons, Saucers, MotherShip, Victory, Lost }
    private const int GateGoal = 12, SaucerGoal = 10;
    private const int FullTank = 1350;
    private const float GateHalfWidth = 10;
    private static readonly int[] Lanes = { 0, -12, -19, -6, 10, 19, 6, -8 };
    private readonly List<Contact> contacts = new();
    private readonly int[] engineArmor = { 3, 3, 3, 3 };
    private Stage stage;
    private int frame, stageAge, spawned, remaining, fuel, lives = 3;
    private int shield, reload, beamTime, burstTime;
    private float shipX, altitude = 11, travel, spawnIn;
    private Point beamEnd, burst;
    private JoystickDirection stick;
    private bool fire, boost;

    public int FinalScore { get; private set; }
    public string HighScoreKey => "buck-rogers-1p";
    public string HighScoreTitle => "BUCK ROGERS";
    public GameOverState State { get; private set; }

    // X and altitude are in near-plane pixels. Progress runs from the horizon to the pilot.
    private sealed class Contact
    {
        public float X, Altitude, Progress, StartX, StartAltitude, TargetX, TargetAltitude;
        public int Age, Pattern;
        public bool Hopper;
    }

    public void HandleInput(IPlayerConsole console)
    {
        stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        fire = buttons.IsGreenPushed();
        boost = buttons.IsBluePushed();
        if (stage == Stage.Title && fire) Enter(Stage.Pylons);
        console.LightButtons(false, true, stage is Stage.Pylons or Stage.Saucers, true);
    }

    private void Enter(Stage next)
    {
        stage = next;
        stageAge = spawned = beamTime = 0;
        spawnIn = 0;
        contacts.Clear();
        remaining = next switch { Stage.Pylons => GateGoal, Stage.Saucers => SaucerGoal,
            Stage.MotherShip => engineArmor.Length, _ => 0 };
        fuel = FullTank;
    }

    public void Update()
    {
        frame++;
        stageAge++;
        if (burstTime > 0) burstTime--;
        if (stage == Stage.Title) return;
        if (stage is Stage.Lost or Stage.Victory)
        {
            if (stageAge >= 60)
                State = stage == Stage.Victory ? GameOverState.Player1Wins : GameOverState.EndOfGame;
            return;
        }

        if (shield > 0) shield--;
        if (reload > 0) reload--;
        if (beamTime > 0) beamTime--;
        int dx = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
        int dy = (stick.IsUp() ? 1 : 0) - (stick.IsDown() ? 1 : 0);
        shipX = Math.Clamp(shipX + dx * 1.15f, -25, 25);
        altitude = Math.Clamp(altitude + dy * 0.85f, 5, 25);

        float speed = boost && stage != Stage.MotherShip ? 1.6f : 1;
        travel += speed;
        if (--fuel == 0)
        {
            Hit(force: true);
            fuel = FullTank;
            if (stage == Stage.Lost) return;
        }
        spawnIn -= speed;
        if (spawnIn <= 0) Spawn();
        MoveContacts(speed);
        if (stage == Stage.Lost) return;
        if (fire && reload == 0) FireLaser();
        if (remaining != 0) return;

        FinalScore += fuel / 5;
        Sfx.Play(Sfx.LevelUp);
        Enter(stage switch { Stage.Pylons => Stage.Saucers, Stage.Saucers => Stage.MotherShip, _ => Stage.Victory });
    }

    private float BossX => 16 * MathF.Sin(stageAge * 0.025f);
    private float BossAltitude => 16 + 6 * MathF.Sin(stageAge * 0.041f);
    private const float BossScale = 0.64f;
    private float EngineX(int i) => BossX + (i % 2 == 0 ? -8 : 8);
    private float EngineAltitude(int i) => BossAltitude + (i < 2 ? 5 : -5);

    private void Spawn()
    {
        var c = new Contact { StartX = Lanes[spawned % Lanes.Length], Pattern = spawned++ };
        if (stage == Stage.MotherShip)
        {
            c.StartX = BossX;
            c.StartAltitude = BossAltitude;
            c.TargetX = shipX;
            c.TargetAltitude = altitude;
            spawnIn = 52;
        }
        else
        {
            c.StartAltitude = stage == Stage.Pylons ? 0 : 9 + c.Pattern % 3 * 5;
            spawnIn = stage == Stage.Pylons ? 43 : 35;
        }
        contacts.Add(c);
        if (stage == Stage.Pylons && remaining <= GateGoal - 3 && c.Pattern % 2 == 0)
            contacts.Add(new Contact { Hopper = true, StartX = c.StartX + 3, Pattern = c.Pattern });
    }

    private void MoveContacts(float speed)
    {
        // Oldest objects reach the pilot first. Leave immediately if a hit clears the stage.
        for (int i = 0; i < contacts.Count;)
        {
            var c = contacts[i];
            c.Age++;
            c.Progress += stage == Stage.MotherShip ? 0.021f : speed * 0.012f;
            c.X = c.StartX;
            c.Altitude = c.StartAltitude;
            if (c.Hopper)
                c.Altitude = 3 + 13 * Math.Abs(MathF.Sin(c.Age * 0.065f + c.Pattern));
            else if (stage == Stage.Saucers)
            {
                c.X += 5 * MathF.Sin(c.Age * 0.07f + c.Pattern);
                c.Altitude += 2 * MathF.Sin(c.Age * 0.1f);
            }
            else if (stage == Stage.MotherShip)
            {
                c.X += (c.TargetX - c.X) * c.Progress;
                c.Altitude += (c.TargetAltitude - c.Altitude) * c.Progress;
            }

            if (c.Progress < 1) { i++; continue; }
            contacts.RemoveAt(i);
            float gap = Math.Abs(shipX - c.X);
            bool gate = stage == Stage.Pylons && !c.Hopper;
            if (gate && gap < GateHalfWidth - 2)
            {
                remaining--;
                FinalScore += 100;
                Sfx.Play(Sfx.Coin, 0.6f);
                if (remaining == 0) return;
            }
            else if (gate ? Math.Abs(gap - GateHalfWidth) <= 2 :
                     gap <= 4 && Math.Abs(altitude - c.Altitude) <= 4)
            {
                Hit();
                if (stage == Stage.Lost) return;
            }
        }
    }

    private void Hit(bool force = false)
    {
        if (!force && shield > 0) return;
        burst = Project(shipX, altitude, 1);
        burstTime = 14;
        Sfx.Play(Sfx.Hurt);
        if (--lives == 0) Enter(Stage.Lost);
        else shield = 60;
    }

    private bool InSights(float x, float height, float radius) =>
        Math.Abs(shipX - x) <= radius && Math.Abs(altitude - height) <= radius;

    private void FireLaser()
    {
        reload = 6;
        beamTime = 3;
        beamEnd = Project(shipX, altitude, 0.13f);
        Sfx.PlayVaried(Sfx.Laser, 0.5f);
        if (stage != Stage.MotherShip)
        {
            // Contacts are nearest first. A bolt stops at the first aligned enemy.
            int index = contacts.FindIndex(c => (c.Hopper || stage == Stage.Saucers) && InSights(c.X, c.Altitude, 5));
            if (index < 0) return;
            var c = contacts[index];
            beamEnd = Project(c.X, c.Altitude, Scale(c));
            contacts.RemoveAt(index);
            FinalScore += c.Hopper ? 75 : 200;
            Sfx.PlayVaried(Sfx.Explosion, 0.6f);
            if (!c.Hopper) remaining--;
        }
        else
        {
            int engine = -1;
            for (int i = 0; i < engineArmor.Length; i++)
            {
                if (engineArmor[i] == 0 || !InSights(EngineX(i), EngineAltitude(i), 4.5f)) continue;
                engine = i;
                break;
            }
            if (engine < 0) return;
            beamEnd = Project(EngineX(engine), EngineAltitude(engine), BossScale);
            if (--engineArmor[engine] == 0) { remaining--; Sfx.Play(Sfx.BigExplosion, 0.8f); }
            else Sfx.PlayVaried(Sfx.Clang, 0.6f);
            FinalScore += 75;
        }
        burst = beamEnd;
        burstTime = 8;
    }
}
