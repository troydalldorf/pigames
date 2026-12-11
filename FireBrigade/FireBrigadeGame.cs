using Core;
using Core.Effects;
using Core.Scores;
using Core.Sounds;

namespace FireBrigade;

// One update per 33 ms cabinet frame. All timers stop with the runner's pause screen.
public sealed partial class FireBrigadeGame : IPlayableGameElement, IHighScoreGame
{
    private enum Scene { Title, Playing, Miss, Saved }

    private const int Floors = 3;
    private const int FlightFrames = 12;
    private const int FullPressure = 150;
    private readonly Random random = new();
    private readonly int[] fires = new int[3];
    private readonly int[] growth = new int[3];
    private readonly Particles spray = new(gravity: 0.07f, maxParticles: 90);
    private Scene scene = Scene.Title;
    private JoystickDirection previousStick;
    private int tick, sceneAge, wave = 1, misses, lane = 1, rung, pressure = FullPressure;
    private int reinforcements, nextEmber, nextLeak, leakRung, leakAge;
    private int nextShot, shotAge = -1, shotLane, shotFloor, patched;
    private int steamAge, steamLane, steamFloor, roofFireLane;
    private int repeatX, repeatY;
    private string missReason = "";

    public GameOverState State { get; private set; }
    public int FinalScore { get; private set; }
    public string HighScoreKey => "fire-brigade";
    public string HighScoreTitle => "FIRE BRIGADE";

    public void HandleInput(IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        if (scene == Scene.Title && console.ReadButtons().IsGreenPushed())
            StartCall();
        else if (scene == Scene.Playing)
        {
            int horizontal = Axis(stick.IsLeft(), stick.IsRight());
            int vertical = Axis(stick.IsDown(), stick.IsUp());
            int laneBefore = lane, rungBefore = rung;
            lane = Move(lane, horizontal, Axis(previousStick.IsLeft(), previousStick.IsRight()), ref repeatX);
            rung = Move(rung, vertical, Axis(previousStick.IsDown(), previousStick.IsUp()), ref repeatY);
            if (lane != laneBefore || rung != rungBefore) Sfx.Play(Sfx.Tick);
        }
        previousStick = stick;
    }

    private static int Axis(bool minus, bool plus) => (plus ? 1 : 0) - (minus ? 1 : 0);

    private static int Move(int position, int direction, int previous, ref int repeatAt)
    {
        if (direction == 0) return position;
        if (direction == previous && --repeatAt > 0) return position;
        repeatAt = direction == previous ? 6 : 10;
        return Math.Clamp(position + direction, 0, 2);
    }

    private void StartCall()
    {
        scene = Scene.Playing;
        sceneAge = 0;
        lane = 1;
        rung = 0;
        pressure = FullPressure;
        leakRung = patched = steamAge = 0;
        shotAge = -1;
        nextShot = 10;
        repeatX = repeatY = 10;
        spray.Clear();
        Array.Fill(fires, 1);
        fires[random.Next(3)] = 2;
        for (int i = 0; i < fires.Length; i++) growth[i] = GrowthDelay();
        reinforcements = Math.Min(12, 3 + wave);
        nextEmber = 66;
        nextLeak = 82;
    }

    private int GrowthDelay() => Math.Max(64, 128 - wave * 5) + random.Next(25);

    public void Update()
    {
        tick++;
        sceneAge++;
        spray.Update();
        switch (scene)
        {
            case Scene.Playing:
                Play();
                break;
            case Scene.Miss when sceneAge == 66:
                if (misses == 3) State = GameOverState.EndOfGame;
                else StartCall();
                break;
            case Scene.Saved:
                if (sceneAge < 56 && sceneAge % 12 == 1)
                {
                    var x = random.Next(8, 56);
                    spray.Burst(x, 15, 3, 1, Gold, 10);
                    spray.Burst(x, 15, 3, 1, Foam, 6);
                }
                if (sceneAge == 90)
                {
                    wave++;
                    StartCall();
                }
                break;
        }
    }

    private void Play()
    {
        if (patched > 0) patched--;
        if (steamAge > 0) steamAge--;
        pressure = Math.Clamp(pressure + (rung == 0 ? 3 : -1), 0, FullPressure);
        if (leakRung != 0)
        {
            if (rung == leakRung)
            {
                FinalScore += 5;
                Sfx.Play(Sfx.Pickup);
                spray.Burst(JointX(rung), JointY(rung), 2, 1, Foam, 8);
                patched = 22;
                leakRung = 0;
                nextLeak = Math.Max(70, 140 - 6 * wave) + random.Next(28);
            }
            else if (++leakAge >= LeakLimit)
            {
                Miss("HOSE BURST");
                return;
            }
        }
        else if (--nextLeak <= 0)
        {
            leakRung = random.Next(1, 3);
            if (leakRung == rung) leakRung = 3 - rung;
            leakAge = 0;
            Sfx.Play(Sfx.Alarm, 0.7f);
        }

        if (shotAge >= 0 && ++shotAge == FlightFrames)
        {
            shotAge = -1;
            if (fires[shotLane] > 0)
            {
                fires[shotLane]--;
                steamAge = 10;
                steamLane = shotLane;
                steamFloor = shotFloor;
                growth[shotLane] = GrowthDelay();
                FinalScore += 10;
                Sfx.PlayVaried(Sfx.Pop, 0.8f);
                spray.Burst(WindowX(shotLane) - 1, FloorY(shotFloor), 3, 1, Foam, 7);
                if (fires.All(height => height == 0) && reinforcements == 0)
                {
                    FinalScore += 50 * wave;
                    rung = 0;
                    Sfx.Play(Sfx.LevelUp);
                    scene = Scene.Saved;
                    sceneAge = 0;
                    return;
                }
            }
        }
        if (--nextShot <= 0 && pressure > 0)
        {
            shotLane = lane;
            shotFloor = Math.Max(1, fires[lane]);
            shotAge = 0;
            Sfx.PlayVaried(Sfx.Splash, 0.4f, 1.4f);
            nextShot = 20 + (FullPressure - pressure) / 9 + (leakRung != 0 ? 14 : 0);
        }

        for (int i = 0; i < fires.Length; i++)
        {
            if (fires[i] == 0 || --growth[i] > 0) continue;
            if (fires[i] == Floors)
            {
                roofFireLane = i;
                Miss("ROOF ON FIRE");
                return;
            }
            fires[i]++;
            growth[i] = GrowthDelay();
            if (fires[i] == Floors) Sfx.Play(Sfx.Warning, 0.7f);
        }

        if (reinforcements > 0 && (--nextEmber <= 0 || fires.All(height => height == 0)))
        {
            // Light an empty window first. A fresh ember never jumps a fire past the roof.
            int target = random.Next(3);
            int coolest = fires.Min();
            while (fires[target] != coolest) target = (target + 1) % fires.Length;
            if (fires[target] < Floors)
            {
                fires[target]++;
                growth[target] = GrowthDelay();
                reinforcements--;
                Sfx.Play(Sfx.Spawn, 0.5f);
            }
            nextEmber = Math.Max(38, 68 - wave * 3);
        }
    }

    private int LeakLimit => Math.Max(84, 150 - 6 * wave);

    private void Miss(string reason)
    {
        misses++;
        Sfx.Play(Sfx.Die);
        missReason = reason;
        scene = Scene.Miss;
        sceneAge = 0;
        shotAge = -1;
        if (leakRung != 0 && reason == "HOSE BURST")
            spray.Burst(JointX(leakRung), JointY(leakRung), 2, 2, Water, 30);
    }
}
