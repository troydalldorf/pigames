using System.Diagnostics;
using Core;
using Core.Sounds;
using Core.Inputs;
using Core.Scores;
using Emberhold.Bits;

namespace Emberhold;

public enum EmberholdMode { Solo, Coop }
public enum Phase { Select, Play, Tally, Over, Won }

/// <summary>
/// Emberhold: an original side-scrolling fantasy brawler. Hild (hammer and shield) and Corwen (hook-blades)
/// fight along a road with depth; the screen locks at each wave until it's beaten. Riders come in on war
/// beasts: knock the rider off, jump on and ride it. Beaten foes drop embers, and Red spends every ember
/// held on a spell whose power grows with how many you carried. Three stages so far: Ember Road (a burning
/// village), Saltwind (cliffs in a gale that shoves everyone) and Fenmire (a bog lit only by lanterns).
/// Stick walks (double-tap to dash). Blue attacks, Green jumps, Red casts. Yellow pauses, as everywhere.
///
/// Co-op splits the panel into two 64x32 views of the same fight. Player 2's half is turned round to face
/// the far seat, so both players see it the right way up and their sticks need no turning.
/// Runs in fixed 60-per-second ticks timed by a clock, so its speed doesn't depend on the frame rate.
/// </summary>
public partial class EmberholdGame : IDuoPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    public const int TicksPerSecond = 60;
    private const double TickMs = 1000.0 / TicksPerSecond;
    public const int EndTicks = 420, TallyTicks = 240, MaxEmbers = 8;

    private readonly Func<double> clockMs;
    private readonly Random rng;
    private readonly Dictionary<string, int> events = new();
    private double lastMs = double.NaN, accumulatedMs;
    private readonly MusicLoop music = new();
    private int tick, phaseT, nid = 1;
    private Pad selectPad, selectWas;

    public EmberholdGame(EmberholdMode mode = EmberholdMode.Solo, Func<double>? clockMs = null, int? seed = null, int startStage = 1, HeroKind? hero = null)
    {
        if (clockMs == null)
        {
            var stopwatch = Stopwatch.StartNew();
            clockMs = () => stopwatch.Elapsed.TotalMilliseconds;
        }
        this.clockMs = clockMs;
        Mode = mode;
        rng = new Random(seed ?? Environment.TickCount);
        Zmax = mode == EmberholdMode.Coop ? 19 : 21;
        StageNumber = Math.Clamp(startStage, 1, Stage.Count);
        Stage = Stage.Get(StageNumber);
        if (mode == EmberholdMode.Coop) Begin(HeroKind.Hild, HeroKind.Corwen);
        else if (hero != null) Begin(hero.Value);
        else Phase = Phase.Select;
    }

    public EmberholdMode Mode { get; }
    public GameOverState State { get; private set; } = GameOverState.None;
    public string HighScoreKey => Mode == EmberholdMode.Coop ? "emberhold-coop" : "emberhold-1p";
    public string HighScoreTitle => Mode == EmberholdMode.Coop ? "EMBERHOLD CO-OP" : "EMBERHOLD";
    public int FinalScore => Heroes.Sum(h => h.Score);

    // Read-only views, for tests and tools.
    public Phase Phase { get; private set; }
    public Stage Stage { get; private set; }
    public int StageNumber { get; private set; }
    public float Zmax { get; }
    public List<Hero> Heroes { get; } = new();
    public List<Foe> Foes { get; } = new();
    public List<Mount> Mounts { get; } = new();
    public List<Item> Items { get; } = new();
    public List<Haz> Hazards { get; } = new();
    public float Cam { get; private set; }
    /// <summary>The wave the screen is locked on, or -1 while walking.</summary>
    public int Lock { get; private set; } = -1;
    public int WaveIndex { get; private set; }
    public int Kills { get; private set; }
    public int Ticks => tick;
    public int StageTicks { get; private set; }
    public HeroKind Choice { get; private set; } = HeroKind.Hild;
    /// <summary>Seconds each stage took, in order.</summary>
    public List<float> StageSeconds { get; } = new();
    /// <summary>How often something happened: CAST1..3, DEATH, HIT, KILL, RIDE, DASH, IMP, GUST, BOSS1..3, CLEAR1..3.</summary>
    public int Count(string what) => events.GetValueOrDefault(what);
    private void Note(string what)
    {
        events[what] = Count(what) + 1;
        switch (what)
        {
            case "DASH": Sfx.Play(Sfx.Dash); break;
            case "RIDE": Sfx.Play(Sfx.Land); Sfx.Play(Sfx.Pickup, 0.8f); break;
            case "HIT": Sfx.Play(Sfx.Hurt); break;
            case "DEATH": Sfx.Play(Sfx.Die); break;
            case "IMP": Sfx.Play(Sfx.Pop); break;
            case "KILL": Sfx.PlayVaried(Sfx.SmallExplosion, 0.8f); break;
            case "GUST": Sfx.Play(Sfx.Whoosh, 0.7f); break;
            case "BOSS1": case "BOSS2": case "BOSS3": Sfx.Play(Sfx.Warning); break;
            case "CAST1": case "CAST2": case "CAST3": Sfx.Play(EmberholdSounds.Charge, pitch: 0.9f + 0.1f * (what[^1] - '0')); break;
            case "CLEAR1": case "CLEAR2": case "CLEAR3": Sfx.Play(Sfx.LevelUp); break;
        }
    }

    private void Begin(params HeroKind[] kinds)
    {
        for (var i = 0; i < kinds.Length; i++)
            Heroes.Add(new Hero { Id = nid++, Seat = i, Kind = kinds[i], Hp = Spec(kinds[i]).Hp });
        LoadStage(StageNumber);
    }

    private void LoadStage(int n)
    {
        StageNumber = n;
        Stage = Stage.Get(n);
        Cam = 0;
        Lock = -1;
        WaveIndex = 0;
        StageTicks = 0;
        pending.Clear();
        Foes.Clear();
        Mounts.Clear();
        Items.Clear();
        Hazards.Clear();
        sparks.Clear();
        spell = null;
        freeze = 0;
        gustPhase = 0;
        gustT = 420;
        gustDir = 0;
        foreach (var h in Heroes)
        {
            if (!h.Alive) continue;
            h.X = 12 + h.Seat * 8;
            h.Z = 7 + h.Seat * 7;
            h.Y = h.Vx = h.Vy = h.Vz = 0;
            h.St = Act.Idle;
            h.Ride = null;
            h.Hp = Spec(h.Kind).Hp;
            h.Inv = 90;
            h.Face = 1;
        }
        Phase = Phase.Play;
        Banner(Stage.Name, 150);
    }

    // ---------- Input ----------

    public void HandleInput(IPlayerConsole console) => Read(console, 0);

    // Player 2's view is turned round to face them, so their stick is used as it comes.
    public void Handle2PInput(IPlayerConsole console)
    {
        if (Mode == EmberholdMode.Coop) Read(console, 1);
    }

    private void Read(IPlayerConsole console, int seat)
    {
        var stick = console.ReadJoystick();
        var b = console.ReadButtons();
        var pad = new Pad(stick.IsLeft(), stick.IsRight(), stick.IsUp(), stick.IsDown(), b.IsBluePushed(), b.IsGreenPushed(), b.IsRedPushed());
        if (Phase == Phase.Select)
        {
            if (seat == 0) selectPad = pad;
            console.LightButtons(red: false, green: true, blue: true, yellow: false);
            return;
        }
        if (seat >= Heroes.Count) return;
        var h = Heroes[seat];
        h.In = pad;

        // Blue: attack. Green: can jump. Red: lit while there are embers, blinking at full power.
        // Written only when they change (each write is a slow I2C transfer), or every half second.
        var on = Phase == Phase.Play && h.Alive;
        var free = on && h.St is Act.Idle or Act.Walk or Act.Atk;
        var full = h.Embers >= 6 && (tick / 15) % 2 == 0;
        var lights = (Red: free && h.Embers > 0 && !full, Green: free || Phase is Phase.Over or Phase.Won && phaseT > 90, Blue: on);
        if (lights == h.LightsShown && tick - h.LightsAt < TicksPerSecond / 2) return;
        console.LightButtons(red: lights.Red, green: lights.Green, blue: lights.Blue, yellow: false);
        h.LightsShown = lights;
        h.LightsAt = tick;
    }

    /// <summary>Sets a player's controls directly, for the sim and its bot.</summary>
    public void SetPad(int seat, Pad pad)
    {
        if (Phase == Phase.Select && seat == 0) selectPad = pad;
        else if (seat < Heroes.Count) Heroes[seat].In = pad;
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
        for (var i = 0; i < Math.Min(ticks, 10); i++) Step();
        PlayMusic();
    }

    /// <summary>The stage's march, quicker while the screen is locked on a fight; the boss has its own, faster once it's half beaten.</summary>
    private void PlayMusic()
    {
        if (Phase == Phase.Select) music.Play(EmberholdMusic.Stages[StageNumber - 1], 0, 0.35f);
        if (Phase != Phase.Play) return;
        if (Foes.FirstOrDefault(f => f.Boss && f.In) is { } boss) music.Play(EmberholdMusic.Boss, boss.Hp * 2 < boss.MaxHp ? 1 : 0);
        else music.Play(EmberholdMusic.Stages[StageNumber - 1], Lock >= 0 ? 1 : 0);
    }

    /// <summary>One 60th of a second of play.</summary>
    public void Step()
    {
        tick++;
        var edges = new Pad[Heroes.Count];
        foreach (var h in Heroes)
        {
            edges[h.Seat] = Pad.Edges(h.In, h.Was);
            h.Was = h.In;
        }
        switch (Phase)
        {
            case Phase.Select:
            {
                var e = Pad.Edges(selectPad, selectWas);
                selectWas = selectPad;
                if (e.L || e.R)
                {
                    Choice = Choice == HeroKind.Hild ? HeroKind.Corwen : HeroKind.Hild;
                    Sfx.Play(Sfx.Tick);
                }
                if (e.A || e.J)
                {
                    Sfx.Play(Sfx.Select);
                    Begin(Choice);
                }
                break;
            }
            case Phase.Play:
                PlayTick(edges);
                break;
            case Phase.Tally:
                UpdateSparks();
                if (++phaseT < TallyTicks) break;
                if (StageNumber < Stage.Count) LoadStage(StageNumber + 1);
                else { Phase = Phase.Won; phaseT = 0; }
                break;
            default:
                UpdateSparks();
                phaseT++;
                var pressed = edges.Any(e => e.A || e.J);
                if (State == GameOverState.None && (phaseT > EndTicks || phaseT > 90 && pressed))
                    State = Phase == Phase.Won ? (Mode == EmberholdMode.Coop ? GameOverState.TeamWins : GameOverState.Player1Wins) : GameOverState.EndOfGame;
                break;
        }
    }

    private void PlayTick(Pad[] edges)
    {
        UpdateSparks();
        if (bannerLeft > 0) bannerLeft--;
        if (goLeft > 0) goLeft--;
        if (freeze > 0)
        {
            freeze--;
            SpellStep();
            return;
        }
        StageTicks++;
        foreach (var h in Heroes) HeroStep(h, edges[h.Seat]);
        SpawnStep();
        for (var i = 0; i < Foes.Count; i++) FoeStep(Foes[i]);
        foreach (var m in Mounts)
        {
            if (m.Rider != null) continue;
            m.Moving = false;
            if (m.Flash > 0) m.Flash--;
            m.X = Math.Clamp(m.X, Cam - 12, Cam + 76);
        }
        GustStep();
        HazStep();
        ItemStep();
        Foes.RemoveAll(f => f.Gone);
        CamStep();
        if (!Heroes.Any(h => h.Alive))
        {
            Phase = Phase.Over;
            phaseT = 0;
        }
    }

    // ---------- Waves and the camera ----------

    private readonly List<(Spawn S, int At)> pending = new();

    private void SpawnStep()
    {
        for (var i = pending.Count - 1; i >= 0; i--)
        {
            if (pending[i].At > tick) continue;
            var s = pending[i].S;
            pending.RemoveAt(i);
            SpawnNow(s.Kind, s.Side, s.Mount);
        }
    }

    private void Queue(FoeKind k, int side, int delay, MountKind? m = null) => pending.Add((new Spawn(k, side, delay, m), tick + delay));

    private Foe NewFoe(FoeKind k, float x, float z, int face)
    {
        var f = new Foe { Id = nid++, Kind = k, X = x, Z = z, Face = face, Hp = FoeHp(k), Cd = 40 + Rand(0, 60), Hang = Rand(0, 10), Zo = Rand(-4, 4) };
        f.MaxHp = f.Hp;
        return f;
    }

    private Foe SpawnNow(FoeKind k, int side, MountKind? mk = null)
    {
        float x = side > 0 ? Cam + 72 : Cam - 8, z = 2 + Rand(0, Zmax - 4);
        if (k == FoeKind.Imp) x = side > 0 ? Cam + 70 : Cam - 6;
        var f = NewFoe(k, x, z, -side);
        if (mk != null)
        {
            var m = new Mount { Id = nid++, Kind = mk.Value, X = x, Z = z, Face = -side, Rider = f };
            Mounts.Add(m);
            f.Ride = m;
        }
        if (f.Boss) Note("BOSS" + StageNumber);
        Foes.Add(f);
        return f;
    }

    private void CamStep()
    {
        var alive = Heroes.Where(h => h.Alive).ToList();
        if (Lock < 0 && alive.Count > 0)
        {
            var wave = WaveIndex < Stage.Waves.Length ? Stage.Waves[WaveIndex] : null;
            float mx = alive.Max(h => h.X), mn = alive.Min(h => h.X);
            var t = Math.Min(Math.Min(mx - 34, mn - 3), wave?.At ?? Stage.Length - 64);
            if (t > Cam) Cam = Math.Min(t, Cam + 1.2f);
            if (wave != null && Cam >= wave.At)
            {
                Cam = wave.At;
                Lock = WaveIndex;
                foreach (var s in wave.Spawns) Queue(s.Kind, s.Side, s.Delay, s.Mount);
                if (wave.Banner != null) Banner(wave.Banner, 120);
            }
        }
        else if (Lock >= 0 && pending.Count == 0 && !Foes.Any(f => f.Kind != FoeKind.Imp))
        {
            Lock = -1;
            WaveIndex++;
            if (WaveIndex < Stage.Waves.Length) goLeft = 150;
            else ClearStage();
        }
    }

    private void ClearStage()
    {
        Note("CLEAR" + StageNumber);
        var secs = StageTicks / (float)TicksPerSecond;
        StageSeconds.Add(secs);
        TimeBonus = Math.Max(0, 3000 - (int)(secs * 15)) / 10 * 10;
        foreach (var h in Heroes.Where(h => h.Alive)) h.Score += TimeBonus;
        Phase = Phase.Tally;
        phaseT = 0;
    }

    /// <summary>The time bonus given for the last stage cleared.</summary>
    public int TimeBonus { get; private set; }

    private float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);
}
