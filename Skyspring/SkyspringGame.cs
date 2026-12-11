using System.Diagnostics;
using System.Drawing;
using Core;
using Core.Scores;
using Core.Sounds;
using Skyspring.Bits;

namespace Skyspring;

public enum SkyspringMode
{
    /// <summary>One climber, the whole screen, as high as you can go.</summary>
    Solo,
    /// <summary>Two towers side by side on the same course, one facing each seat, with fog rising. Best of three.</summary>
    Duel,
}

/// <summary>
/// Skyspring: an endless climber. Pip bounces by themselves; the stick steers, and the sides of the
/// screen wrap round. The screen only scrolls up, so dropping off the bottom ends the run. Green
/// flutters (one small mid-air hop, back each time you land), Blue burns half a tank of star fuel to
/// rocket straight up, Red flicks a pebble at the crows. Yellow pauses, as everywhere. The score is
/// the height in metres. In a duel each tower is 32 wide, a fog climbs after you both, downing a crow
/// turns your rival's next ledges to cloud, and the first to fall loses the round.
///
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class SkyspringGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    private const int IntroTicks = 70, SoloEndTicks = 170, RoundPauseTicks = 150, MatchEndTicks = 210, SabotageLedges = 3;

    private readonly SkyspringMode mode;
    private readonly Func<double> clockMs;
    private readonly Random random;
    private readonly Climber[] climbers;
    private readonly int[] wins = new int[2], cloudAttacks = new int[2];
    private readonly List<(TowerEvent Event, float X, float Y)> events = new();
    private double lastMs = double.NaN, accumulatedMs;
    private int tick, introLeft = IntroTicks;
    private int roundOverAt = -1, roundWinner = -1;

    public SkyspringGame(SkyspringMode mode = SkyspringMode.Solo, Func<double>? clockMs = null, Random? random = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.mode = mode;
        this.clockMs = clockMs;
        this.random = random ?? new Random();
        climbers = new Climber[Duel ? 2 : 1];
        NewRound();
    }

    private bool Duel => mode == SkyspringMode.Duel;

    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => "skyspring-1p";
    public string HighScoreTitle => "SKYSPRING";
    /// <summary>The height in metres. The duel has no table: a score of 0 never qualifies.</summary>
    public int FinalScore => Duel ? 0 : climbers[0].Tower.Height;

    // Read-only views, for tests and tools.
    public int Ticks => tick;
    public int Wins(int player) => wins[player];
    public Tower TowerOf(int player) => climbers[player].Tower;
    public int SabotagesReceived(int player) => cloudAttacks[player];
    public bool Running => introLeft == 0 && roundOverAt < 0 && climbers.All(c => c.Tower.Flying);

    private void NewRound()
    {
        var seed = random.Next();
        for (var i = 0; i < climbers.Length; i++)
            climbers[i] = new Climber(i, new Tower(Duel ? 32 : 64, seed, fog: Duel), seed);
        introLeft = IntroTicks;
        roundOverAt = -1;
        roundWinner = -1;
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => ReadPlayer(climbers[0], console);

    // The tower faces player 2, so their stick needs no turning round: their right is right on their tower.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Duel) ReadPlayer(climbers[1], console);
    }

    private void ReadPlayer(Climber c, IPlayerConsole console)
    {
        var stick = console.ReadJoystick();
        var buttons = console.ReadButtons();
        c.Left = stick.IsLeft();
        c.Right = stick.IsRight();
        var flutter = buttons.IsGreenPushed();
        var rocket = buttons.IsBluePushed();
        var pebble = buttons.IsRedPushed();
        if (flutter && !c.FlutterWas) c.PendingFlutter = true;
        if (rocket && !c.RocketWas) c.PendingRocket = true;
        if (pebble && !c.PebbleWas) c.PendingPebble = true;
        c.FlutterWas = flutter;
        c.RocketWas = rocket;
        c.PebbleWas = pebble;

        // Green: the flutter is ready. Blue: half a tank. Red: a pebble to throw.
        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var t = c.Tower;
        var on = t.Flying && introLeft == 0 && roundOverAt < 0;
        var lights = (Red: on && t.Pebbles.Count < Tower.MaxPebbles,
            Green: on && t.FlutterReady && t.Rocket == 0,
            Blue: on && t.Fuel >= Tower.RocketCost && t.Rocket == 0);
        if (lights == c.LightsShown && tick - c.LightsWrittenAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        c.LightsShown = lights;
        c.LightsWrittenAt = tick;
    }

    // ---------- Ticks ----------

    public void Update()
    {
        var now = clockMs();
        if (double.IsNaN(lastMs)) lastMs = now - TickMs;
        accumulatedMs += Math.Min(200, now - lastMs);
        lastMs = now;
        var ticks = (int)(accumulatedMs / TickMs);
        accumulatedMs -= ticks * TickMs;
        for (var i = 0; i < Math.Min(ticks, 8); i++) Tick();
    }

    private void Tick()
    {
        tick++;
        foreach (var c in climbers)
        {
            var input = new TowerInput { Left = c.Left, Right = c.Right, Flutter = c.PendingFlutter, Rocket = c.PendingRocket, Pebble = c.PendingPebble };
            c.PendingFlutter = c.PendingRocket = c.PendingPebble = false;
            // Held still during the intro; after a duel round only the faller keeps moving.
            var held = introLeft > 0 || (roundOverAt >= 0 && c.Tower.Flying);
            TickClimber(c, held ? null : input);
        }
        if (introLeft > 0) introLeft--;

        if (!Duel)
        {
            var c = climbers[0];
            if (c.Tower.State == PipState.Gone && ++c.GoneTicks > SoloEndTicks && State == GameOverState.None) State = GameOverState.EndOfGame;
            return;
        }
        if (roundOverAt < 0 && climbers.Any(c => !c.Tower.Flying))
        {
            roundOverAt = tick;
            roundWinner = climbers[0].Tower.Flying ? 0 : climbers[1].Tower.Flying ? 1 : -1;
            if (roundWinner >= 0) wins[roundWinner]++;
        }
        if (roundOverAt < 0) return;
        if (wins.Max() >= 2)
        {
            if (tick - roundOverAt > MatchEndTicks && State == GameOverState.None)
                State = wins[0] > wins[1] ? GameOverState.Player1Wins : GameOverState.Player2Wins;
        }
        else if (tick - roundOverAt > RoundPauseTicks) NewRound();
    }

    /// <param name="input">Null while the tower is held still.</param>
    private void TickClimber(Climber c, TowerInput? input)
    {
        c.Fx.Update();
        if (c.Shake > 0) c.Shake--;
        if (c.Flash > 0) c.Flash--;
        if (c.Banner > 0) c.Banner--;
        if (c.Warn > 0) c.Warn--;
        if (c.Squash > 0) c.Squash--;
        if (c.Trail > 0) c.Trail--;
        if (c.Bolt > 0) c.Bolt--;
        if (c.Zone < 0) EnterZone(c, 0);
        if (c.Stop > 0)
        {
            c.Stop--;
            return;
        }
        if (input == null) return;

        var t = c.Tower;
        events.Clear();
        var wasFlying = t.Flying;
        var pebbles = t.Pebbles.Count;
        t.Step(input.Value, events);
        if (wasFlying && !t.Flying) Sfx.Play(Sfx.Die);
        if (t.Pebbles.Count > pebbles) Sfx.PlayVaried(Sfx.Shoot, 0.7f);
        foreach (var (e, x, y) in events) OnEvent(c, e, x, y);

        if (t.Rocket > 0)
        {
            c.Fx.Add(t.PipX + 1 + Rand(0, 2), t.PipY + 5, Rand(-0.25f, 0.25f), Rand(0.8f, 1.3f), random.Next(2) == 0 ? Yellow : Flame, 14, 0);
            c.Shake = Math.Max(c.Shake, 1);
        }
        if (c.Trail > 0 && tick % 2 == 0) c.Fx.Add(t.PipX + 1.5f, t.PipY + 3, 0, 0, PipLight, 10, 0);
        if (c.Zone == 2 && c.Bolt == 0 && t.Flying && random.NextDouble() < 0.005)
        {
            c.Bolt = 7;
            c.BoltX = random.Next(3, t.Width - 3);
            c.Flash = 6;
            c.FlashColor = Color.White;
        }
        var zone = t.ZoneIndex;
        if (zone > c.Zone) EnterZone(c, zone);
    }

    private void OnEvent(Climber c, TowerEvent e, float x, float y)
    {
        var t = c.Tower;
        switch (e)
        {
            case TowerEvent.Bounce:
                c.Squash = 5;
                Sfx.PlayVaried(SkyspringSounds.Boing, 0.55f);
                for (var i = 0; i < 5; i++) c.Fx.Add(x + Rand(-2.5f, 2.5f), y - 0.5f, Rand(-0.4f, 0.4f), -Rand(0, 0.3f), Puff, 10 + random.Next(8), 0.02f);
                break;
            case TowerEvent.Spring:
                c.Squash = 5;
                c.Trail = 40;
                Sfx.PlayVaried(SkyspringSounds.Spring);
                c.Fx.AddRing(x, y, 12, SpringRed, Color.White);
                break;
            case TowerEvent.CloudBreak:
                Sfx.PlayVaried(Sfx.Break, 0.6f);
                var ledge = t.Ledges.FirstOrDefault(l => l.Falling && Math.Abs(l.Center - x) < 0.5f);
                var w = ledge?.W ?? 6;
                for (var i = 0; i < 10; i++) c.Fx.Add(x - w / 2f + Rand(0, w), y + Rand(0, 2), Rand(-0.3f, 0.3f), Rand(0, 0.4f), Cream, 24, 0.06f);
                break;
            case TowerEvent.Flutter:
                Sfx.PlayVaried(Sfx.Flap);
                for (var i = 0; i < 6; i++) c.Fx.Add(x, y, Rand(-0.7f, 0.7f), Rand(0, 0.6f), Feather, 16, 0.02f);
                break;
            case TowerEvent.Rocket:
                Sfx.Play(SkyspringSounds.Rocket);
                c.Fx.AddRing(x, y, 16, Cyan, Color.White);
                c.Shake = 4;
                break;
            case TowerEvent.RocketDone:
                c.Fx.Burst(random, x, y + 3, 6, Flame, 1.2f, 16);
                break;
            case TowerEvent.Star:
                Sfx.PlayVaried(Sfx.Pickup);
                c.Fx.Burst(random, x, y, 10, StarLight, 1.4f);
                break;
            case TowerEvent.RocketReady:
                Sfx.Play(SkyspringSounds.Star);
                c.Fx.Burst(random, x, y, 12, StarLight, 1.6f);
                c.Fx.Say("ROCKET", x, y - 6, Cyan);
                break;
            case TowerEvent.CrowStomped:
            case TowerEvent.CrowShot:
            case TowerEvent.CrowSmashed:
                for (var i = 0; i < 10; i++) c.Fx.Add(x, y, Rand(-0.8f, 0.8f), Rand(-0.7f, 0.7f), i % 3 == 0 ? CrowWing : CrowBody, 24);
                c.Fx.Say(e == TowerEvent.CrowStomped ? "STOMP" : e == TowerEvent.CrowShot ? "POP" : "SMASH", x, y - 6, Color.White, 36);
                if (e == TowerEvent.CrowStomped) c.Squash = 5;
                c.Shake = Math.Max(c.Shake, 3);
                Sfx.PlayVaried(e == TowerEvent.CrowShot ? Sfx.Pop : Sfx.Hit);
                if (Duel) SendClouds(c);
                break;
            case TowerEvent.Hit:
                c.Stop = 8;
                Sfx.Play(Sfx.Hurt);
                c.Shake = 12;
                c.Flash = 4;
                c.FlashColor = Color.White;
                c.Fx.Say("OUCH", x, y - 6, SpringRed);
                break;
            case TowerEvent.Fogged:
                c.Stop = 6;
                Sfx.Play(Sfx.Hurt, 0.8f);
                c.Shake = 8;
                c.Flash = 6;
                c.FlashColor = FogColor;
                c.Fx.Say("FOGGED", x, y - 8, FogLight);
                break;
        }
    }

    private void SendClouds(Climber from)
    {
        var rival = climbers[1 - from.Id];
        if (!rival.Tower.Flying || roundOverAt >= 0) return;
        if (rival.Tower.Sabotage(SabotageLedges) == 0) return;
        cloudAttacks[rival.Id]++;
        rival.Warn = 60;
        Sfx.Play(Sfx.Warning);
        from.Fx.Say("CLOUDS!", from.Tower.PipX + 2, from.Tower.PipY - 12, Cream, 40);
    }

    private void EnterZone(Climber c, int zone)
    {
        c.Zone = zone;
        c.BannerText = Tower.Zones[zone].Name;
        c.Banner = Duel ? 50 : 100;
        if (zone == 0) return;
        Sfx.Play(Sfx.LevelUp);
        c.Flash = 4;
        c.FlashColor = Color.White;
    }

    private float Rand(float min, float max) => min + (float)random.NextDouble() * (max - min);

    /// <summary>One player: their tower, their effects, their buttons.</summary>
    private class Climber
    {
        public Climber(int id, Tower tower, int seed)
        {
            Id = id;
            Tower = tower;
            var r = new Random(seed);
            for (var x = -2; x < tower.Width;)
            {
                var w = 6 + r.Next(7);
                Buildings.Add((x, w, 30 + r.Next(20)));
                x += w + 1;
            }
        }

        public int Id { get; }
        public Tower Tower { get; }
        public readonly List<(int X, int W, int Top)> Buildings = new();
        public int GoneTicks;

        // Input, latched between frames and used on the next tick.
        public bool Left, Right, PendingFlutter, PendingRocket, PendingPebble, FlutterWas, RocketWas, PebbleWas;
        public (bool Red, bool Green, bool Blue) LightsShown;
        public int LightsWrittenAt = -100;

        // Effects.
        public readonly SkyFx Fx = new();
        public int Shake, Stop, Flash, Banner, Warn, Squash, Trail, Bolt, BoltX, Zone = -1;
        public Color FlashColor = Color.White;
        public string BannerText = "";
    }
}
