using System.Drawing;
using Core;
using Core.Display;
using Core.Effects;
using Core.Fonts;
using Core.Scores;
using Core.Sounds;
using PacificWings.Bits;

namespace PacificWings;

/// <summary>
/// Pacific Wings: seven sectors, flown at two heights. Midway is the original game, sortie for
/// sortie. Holding Green drops the plane to the wavetop: under the fighters, where guns reach ground
/// targets and Red launches a torpedo (or drops a bomb over land). Each later sector turns that
/// choice into a new problem: subs, storm cloud, searchlights, a convoy, a volcano, a battle fleet
/// and a run home with the scroll reversed. After each sector's boss the plane lands on the carrier.
/// </summary>
public sealed partial class PacificWingsGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights
{
    private enum Phase { Picker, Briefing, Flying, Crashed, Cleared, Landing, Map, Continue, Finale }
    private enum Crate { Weapon, Torpedo, Wingmen, Repair }

    private sealed class Pickup
    {
        public int X, Y, Age;
        public Crate Kind;
    }

    private static readonly Crate[] CrateCycle = { Crate.Weapon, Crate.Torpedo, Crate.Wingmen, Crate.Weapon, Crate.Torpedo, Crate.Repair };

    private readonly MusicLoop music = new();
    private readonly Player player = new();
    private readonly Terrain terrain = new();
    private readonly Clouds clouds = new();
    private readonly LitCanvas canvas = new();
    private readonly List<Bullet> hostileFire = new();
    private readonly List<Pickup> supplies = new();
    private readonly List<Hazard> hazards = new();
    private readonly List<Ordnance> ordnance = new();
    private readonly List<Friendly> convoy = new();
    private readonly IFont scoreFont;
    private readonly Random random = new(7);
    private EnemyWave wave;
    private Sector sector = Sector.All[0];
    private int sortie = 1, waveIndex, tick, timer = 65;
    private Phase phase = Phase.Briefing;
    private JoystickDirection direction;
    private Buttons buttons, lastButtons;
    private int sectorStartScore, crates, unlocked, choice = 1, flash, nextStrike = 80, nextSpout = 60, nextLava, torpedoCooldown;
    private int convoyStart;
    private Landing? landing;
    private Lightning? bolt;
    private Fireworks? fireworks;
    private string banner = "", subBanner = "";

    public PacificWingsGame(IFontFactory fontFactory)
    {
        scoreFont = fontFactory.GetFont(LedFontType.Font4x6);
        unlocked = SectorStore.Load();
        wave = EnemyWaveFactory.CreateWave(sector, sortie, waveIndex, convoy);
        if (unlocked > 1)
        {
            phase = Phase.Picker;
            timer = 240;
        }
        SetBanner();
    }

    public string HighScoreKey => "pacific-wings";
    public string HighScoreTitle => "PACIFIC WINGS";
    public int FinalScore { get; private set; }
    public GameOverState State { get; private set; }

    /// <summary>The sector being flown, 1 (Midway) to 7 (Iron Tide).</summary>
    public int SectorNumber => sector.Number;
    /// <summary>The score at the moment Midway was secured, or -1 before then (the sim checks the classic game against it).</summary>
    public int MidwayScore { get; private set; } = -1;
    /// <summary>How many sectors have been landed after, for the sim.</summary>
    public int SectorsCleared { get; private set; }
    public int Continues { get; private set; }
    /// <summary>Transports that reached port at the end of Convoy Lane, for the sim.</summary>
    public int ConvoyAfloat { get; private set; } = -1;
    public double MeanLevel => canvas.MeanLevel();

    public void HandleInput(IPlayerConsole console)
    {
        direction = console.ReadJoystick();
        lastButtons = buttons;
        buttons = console.ReadButtons();
        var blink = tick / 4 % 2 == 0;
        switch (phase)
        {
            case Phase.Flying:
            {
                var locked = wave.Enemies.Any(e => e.Kind == EnemyKind.Searchlight && e.Lock > 0);
                if (locked) console.LightButtons(blink, blink, blink, blink);
                else
                {
                    var canFire = !player.High && player.Torpedoes > 0;
                    console.LightButtons(canFire && (!LinedUp() || blink), true, false, false);
                }
                break;
            }
            case Phase.Continue or Phase.Picker:
                console.LightButtons(blink, blink, false, false);
                break;
            default:
                console.LightButtons(false, false, false, false);
                break;
        }
    }

    /// <summary>The sector's march, fuller on its last sortie or the last plane; bosses and the carrier have their own.</summary>
    private void PlayMusic()
    {
        if (phase == Phase.Continue) return;
        if (phase is Phase.Landing or Phase.Map or Phase.Finale) music.Play(PacificWingsMusic.Home, 0, 0.5f);
        else if (phase == Phase.Flying && wave.Enemies.Any(e => e.Boss)) music.Play(PacificWingsMusic.Boss);
        else
        {
            var number = phase == Phase.Picker ? choice : sector.Number;
            var full = phase != Phase.Picker && (sortie == sector.Sorties.Length || player.Lives <= 1);
            music.Play(PacificWingsMusic.Sectors[(number - 1) % PacificWingsMusic.Sectors.Length], full ? 1 : 0, phase == Phase.Picker ? 0.4f : 0.6f);
        }
    }

    private bool Pressed(Buttons b) => (buttons & b) != 0 && (lastButtons & b) == 0;
    private bool AnyPressed => buttons != Buttons.None && lastButtons == Buttons.None;

    public void Update()
    {
        if (State != GameOverState.None) return;
        PlayMusic();
        tick++;
        terrain.Update();
        clouds.Update(terrain.Direction);
        UpdateEffects();
        switch (phase)
        {
            case Phase.Picker:
                Picker();
                return;
            case Phase.Landing:
                Land();
                return;
            case Phase.Map:
                if (--timer <= 0) StartSector(sector.Number, false);
                return;
            case Phase.Continue:
                ContinueScreen();
                return;
            case Phase.Finale:
                fireworks?.Update();
                if (timer % 12 == 0)
                    fireworks?.Launch(12 + random.Next(40), 10 + random.Next(20));
                if (--timer <= 0) State = GameOverState.Player1Wins;
                return;
        }
        if (phase != Phase.Flying)
        {
            if (--timer > 0) return;
            switch (phase)
            {
                case Phase.Crashed when player.Lives == 0:
                    phase = Phase.Continue;
                    timer = 200;
                    return;
                case Phase.Crashed:
                    player.Respawn();
                    break;
                case Phase.Cleared when sortie == sector.Sorties.Length:
                    BeginLanding();
                    return;
                case Phase.Cleared:
                    sortie++;
                    waveIndex = 0;
                    wave = EnemyWaveFactory.CreateWave(sector, sortie, waveIndex, convoy);
                    phase = Phase.Briefing;
                    timer = 40;
                    if (sortie == sector.ReverseFrom) TurnForHome();
                    SetBanner();
                    return;
            }
            phase = Phase.Flying;
        }

        var dive = (buttons & Buttons.Green) != 0;
        player.Fly(direction, dive);
        if (sector.Storm && player.High) player.Push(MathF.Sin(tick / 70f) * 0.35f);
        var hidden = sector.Storm && player.High && flash == 0 && clouds.Storm(player.X, player.Y);
        wave.Update(player, hostileFire, EnemyDown, hidden);
        foreach (var shot in hostileFire) shot.Update();
        hostileFire.RemoveAll(b => b.Offscreen);
        MoveSupplies();
        var hurt = SectorStep();
        if (player.Vulnerable && (hurt || wave.Touches(player) || hostileFire.Exists(b => player.Hitbox.Contains(b.X, b.Y))))
        {
            var cause = hurt ? "hazard" : wave.Touches(player) ? "ram" : "shot";
            Deaths[$"{sector.Number}:{cause}"] = Deaths.GetValueOrDefault($"{sector.Number}:{cause}") + 1;
            Boom(player.X, player.Y, 16, true);
            Sfx.Play(Sfx.Die);
            player.Hit();
            hostileFire.Clear();
            phase = Phase.Crashed;
            timer = 30;
            return;
        }
        if (!wave.IsComplete) return;
        if (++waveIndex < EnemyWaveFactory.WaveCount(sector, sortie))
            wave = EnemyWaveFactory.CreateWave(sector, sortie, waveIndex, convoy);
        else
        {
            FinalScore += 500 * sector.Level(sortie);
            Sfx.Play(Sfx.BigClear);
            phase = Phase.Cleared;
            timer = 54;
            player.Bullets.Clear();
            hostileFire.Clear();
            supplies.Clear();
            hazards.Clear();
            ordnance.Clear();
            if (sector.Number == 1 && sortie == sector.Sorties.Length) MidwayScore = FinalScore;
            SetBanner();
        }
    }

    // ---------------------------------------------------------------- the sector's own rules

    /// <summary>Everything a sector adds to a step of flying. Returns true if the player was hit by it.</summary>
    private bool SectorStep()
    {
        var hurt = false;
        if (torpedoCooldown > 0) torpedoCooldown--;
        if (Pressed(Buttons.Red) && player.OnDeck && player.Torpedoes > 0 && torpedoCooldown == 0) Launch();

        foreach (var o in ordnance)
        {
            o.Update();
            if (o.Bomb)
            {
                if (!o.Done) continue;
                Boom(o.X, o.Y, 14, true);
                Sfx.Play(Sfx.Explosion, 0.7f);
                foreach (var e in wave.Enemies.ToList())
                    if (!e.Airborne && e.Layer != Layer.Deep && MathF.Abs(e.X - o.X) < 6 && MathF.Abs(e.Y - o.Y) < 6) Strike(e, 6);
                continue;
            }
            foreach (var e in wave.Enemies.ToList())
            {
                if (e.Gone || e.Airborne || e.Layer == Layer.Ground || e.Y < 7) continue;
                if (!e.Bounds.Contains((int)o.X, (int)o.Y)) continue;
                o.Done = true;
                Boom(o.X, o.Y, 12, true);
                Splash(o.X, o.Y);
                Sfx.Play(Sfx.BigExplosion, 0.7f);
                if (e.Shielded) Float(e.X, e.Y - 8, "ARMOR", Color.Silver);
                Strike(e, e.Layer == Layer.Hull ? 1 : 6);
                break;
            }
        }
        ordnance.RemoveAll(o => o.Done);

        // Convoy: torpedo boats ram it and dive bombers bomb it (shells aimed at you fly over it).
        foreach (var f in convoy) f.Update();
        if (convoy.Count > 0)
        {
            foreach (var e in wave.Enemies)
            {
                if (e.Kind != EnemyKind.TorpedoBoat || e.Gone) continue;
                var hit = convoy.FirstOrDefault(f => f.Covers(e.X, e.Y));
                if (hit == null) continue;
                hit.Damage(2, "boat");
                Boom(e.X, e.Y, 10, true);
                e.Leave();
            }
        }

        // Wingmen take a bullet each.
        for (int side = 0; side < 2; side++)
        {
            if ((player.Wingmen & (1 << side)) == 0) continue;
            int wx = player.X + (side == 0 ? -9 : 9), wy = player.Y + 2;
            var i = hostileFire.FindIndex(b => Math.Abs(b.X - wx) <= 2 && Math.Abs(b.Y - wy) <= 2);
            if (i < 0) continue;
            hostileFire.RemoveAt(i);
            player.Wingmen &= ~(1 << side);
            Boom(wx, wy, 8, false);
            Sfx.Play(Sfx.SmallExplosion);
        }

        // Searchlights: hold a high plane for a moment and the flak walks onto it.
        foreach (var e in wave.Enemies)
        {
            if (e.Kind != EnemyKind.Searchlight || e.Gone) continue;
            if (player.High && InBeam(e, player.X, player.Y))
            {
                if (e.Lock++ % 16 == 4)
                {
                    hazards.Add(new Hazard { Kind = HazardKind.Flak, X = player.X + random.Next(-4, 5), Y = player.Y + random.Next(-5, 3) });
                    Sfx.Play(Sfx.Tick, 0.5f, 0.6f);
                }
            }
            else e.Lock = 0;
        }

        // Bosses with extra tricks.
        foreach (var e in wave.Enemies)
        {
            if (e.Kind == EnemyKind.Tender && e.Y > 8 && e.Frame % 110 == 60)
                wave.Join(new Enemy(EnemyKind.Sub, AircraftArt.Submarine,
                    new Bits.Movements.Drift(e.X + random.Next(-10, 11), e.Y + 6, 0.5f, 3, random.Next(10), sub: true),
                    0.5f, sector.Level(sortie), 0, false, health: 3, interval: 46, width: 7, height: 10));
            if (e.Kind == EnemyKind.Fortress && e.Y > 8 && e.Frame % 40 == 0) LobLava(e.X, e.Y);
        }

        // Torpedo bosses must never be stuck: drop torpedoes to an empty plane.
        if (player.Torpedoes == 0 && tick % 260 == 0 && supplies.Count == 0 &&
            wave.Enemies.Any(e => e.Layer is Layer.Hull or Layer.Deep))
            supplies.Add(new Pickup { X = 10 + random.Next(44), Y = 8, Kind = Crate.Torpedo });

        // Weather and the volcano.
        if (sector.Storm)
        {
            if (flash > 0) flash--;
            if (--nextStrike <= 0)
            {
                nextStrike = 60 + random.Next(90);
                flash = 6;
                bolt = Lightning.FromSky(8 + random.Next(48), 20 + random.Next(30), random.Next());
                Sfx.Play(Sfx.BigExplosion, 0.45f, 0.45f);
            }
            if (--nextSpout <= 0)
            {
                nextSpout = 150 + random.Next(80);
                hazards.Add(new Hazard { Kind = HazardKind.Spout, X = 8 + random.Next(48), Y = -6 });
            }
        }
        if (sector.Land && --nextLava <= 0)
        {
            nextLava = 26 - Math.Min(10, sortie * 2) + random.Next(10);
            LobLava(10 + random.Next(44), 4 + random.Next(16));
        }

        var scroll = terrain.Tick % 2 == 0 ? terrain.Direction : 0;
        foreach (var h in hazards)
        {
            h.Update(scroll);
            if (h.Kind == HazardKind.Flak && h.Age == Hazard.FlakFuse)
            {
                Boom(h.X, h.Y, 8, false);
                Sfx.PlayVaried(Sfx.Explosion, 0.35f);
            }
            if (h.Kind == HazardKind.Lava && h.Done)
            {
                Boom(h.ToX, h.ToY, 8, false);
                Sfx.PlayVaried(Sfx.Thud, 0.4f);
            }
            if (player.Vulnerable && h.Hurts(player)) hurt = true;
        }
        hazards.RemoveAll(h => h.Done);

        // Smoke from anything badly hurt.
        foreach (var e in wave.Enemies)
            if (e.MaxHealth >= 4 && e.Health * 2 <= e.MaxHealth && tick % 3 == 0 && e.Y > 6)
                Smoke(e.X + random.Next(-2, 3), e.Y - 2);

        // Spray at the wavetop.
        if (!player.High && tick % 2 == 0)
            Spark(player.X + random.Next(-3, 4), player.Y + (player.Reversed ? -4 : 4), (float)(random.NextDouble() - 0.5) * 0.4f,
                player.Reversed ? -0.6f : 0.6f, 0.85f, 0.92f, 0.95f, 10, smoke: true);
        return hurt;
    }

    private bool LinedUp() =>
        wave.Enemies.Any(e => !e.Gone && !e.Airborne && e.Layer != Layer.Ground && Math.Abs(e.X - player.X) <= e.Width / 2 &&
                              (player.Reversed ? e.Y > player.Y : e.Y < player.Y));

    private void Launch()
    {
        player.Torpedoes--;
        torpedoCooldown = 14;
        if (sector.Land)
        {
            ordnance.Add(new Ordnance { X = player.X, Y = player.Y - 2, Bomb = true });
            Sfx.Play(Sfx.Launch, 0.5f, 0.7f);
        }
        else
        {
            ordnance.Add(new Ordnance { X = player.X, Y = player.Y + (player.Reversed ? 4 : -4), Vy = player.Reversed ? 1.3f : -1.3f });
            Splash(player.X, player.Y);
            Sfx.Play(Sfx.Splash, 0.6f);
        }
    }

    private void Strike(Enemy e, int damage)
    {
        if (e.Gone) return;
        e.Hit(damage);
        if (e.Gone) EnemyDown(e);
    }

    private void LobLava(float x, float y)
    {
        hazards.Add(new Hazard
        {
            Kind = HazardKind.Lava, FromX = x, FromY = y,
            ToX = Math.Clamp(player.X + random.Next(-18, 19), 4, 60), ToY = Math.Clamp(player.Y + random.Next(-16, 8), 12, 60)
        });
    }

    /// <summary>Is (x, y) inside a searchlight's beam?</summary>
    private static bool InBeam(Enemy light, float x, float y)
    {
        float dx = x - light.X, dy = y - light.Y;
        var d = MathF.Sqrt(dx * dx + dy * dy);
        if (d > 52 || d < 2) return false;
        var a = MathF.Atan2(dx, -dy);
        return MathF.Abs(a - light.Angle) < 0.15f;
    }

    // ---------------------------------------------------------------- kills and crates

    private void EnemyDown(Enemy enemy)
    {
        var points = enemy.Points;
        if (!player.High && sector.Number > 1)
        {
            points *= 2;
            Float(enemy.X, enemy.Y - 7, "X2", Color.FromArgb(120, 230, 255));
        }
        else if (enemy.Points >= 400) Float(enemy.X, enemy.Y - 7, "+" + points, Color.FromArgb(255, 230, 120));
        FinalScore += points;
        Boom(enemy.X, enemy.Y, enemy.Boss ? 40 : enemy.Kind is EnemyKind.Fighter or EnemyKind.Chaser or EnemyKind.DiveBomber ? 9 : 16, enemy.Boss || enemy.Points >= 300);
        if (!enemy.Airborne && enemy.Layer != Layer.Ground) Splash(enemy.X, enemy.Y);
        if (enemy.Boss)
        {
            for (int i = 0; i < 5; i++) Boom(enemy.X + random.Next(-8, 9), enemy.Y + random.Next(-12, 13), 12, true);
            Shake = 12;
        }
        Sfx.PlayVaried(enemy.Kind == EnemyKind.Flagship || enemy.Boss ? Sfx.BigExplosion : Sfx.SmallExplosion, 0.7f);
        if (enemy.HasUpgrade)
        {
            var kind = sector.Number == 1 ? Crate.Weapon : CrateCycle[crates++ % CrateCycle.Length];
            supplies.Add(new Pickup { X = Math.Clamp(enemy.X, 3, 60), Y = enemy.Y, Kind = kind });
        }
    }

    private void MoveSupplies()
    {
        for (int i = supplies.Count - 1; i >= 0; i--)
        {
            var p = supplies[i];
            p.Age++;
            if (p.Age % 2 == 0) p.Y += player.Reversed ? -1 : 1;
            if (Math.Abs(p.X - player.X) <= 6 && Math.Abs(p.Y - player.Y) <= 5)
            {
                Collect(p.Kind);
                FinalScore += 100;
                supplies.RemoveAt(i);
            }
            else if (p.Y > 66 || p.Y < -4) supplies.RemoveAt(i);
        }
    }

    private void Collect(Crate kind)
    {
        switch (kind)
        {
            case Crate.Weapon:
                player.Upgrade();
                Sfx.Play(Sfx.PowerUp);
                break;
            case Crate.Torpedo:
                player.Torpedoes = Math.Min(Player.MaxTorpedoes, player.Torpedoes + 2);
                Float(player.X, player.Y - 9, "TORP", Color.FromArgb(255, 120, 90));
                Sfx.Play(Sfx.Pickup);
                break;
            case Crate.Wingmen:
                player.Wingmen = 3;
                Float(player.X, player.Y - 9, "WING", Color.FromArgb(150, 230, 255));
                Sfx.Play(Sfx.Bonus);
                break;
            case Crate.Repair:
                player.Lives = Math.Min(Player.MaxLives, player.Lives + 1);
                Float(player.X, player.Y - 9, "1UP", Color.FromArgb(150, 255, 150));
                Sfx.Play(Sfx.ExtraLife);
                break;
        }
    }

    // ---------------------------------------------------------------- sector flow

    private void StartSector(int number, bool continuing)
    {
        sector = Sector.All[number - 1];
        sortie = 1;
        waveIndex = 0;
        terrain.Style = sector.Style;
        terrain.Direction = 1;
        player.Reversed = false;
        player.Respawn();
        player.Torpedoes = continuing ? Player.StartTorpedoes : Math.Max(player.Torpedoes, Player.StartTorpedoes);
        hazards.Clear();
        ordnance.Clear();
        supplies.Clear();
        hostileFire.Clear();
        player.Bullets.Clear();
        convoy.Clear();
        if (sector.Convoy)
        {
            convoy.Add(new Friendly(14, 47));
            convoy.Add(new Friendly(32, 53));
            convoy.Add(new Friendly(50, 47));
        }
        convoyStart = convoy.Count;
        sectorStartScore = FinalScore;
        flash = 0;
        bolt = null;
        wave = EnemyWaveFactory.CreateWave(sector, sortie, waveIndex, convoy);
        phase = Phase.Briefing;
        timer = 70;
        if (sector.Number > unlocked)
        {
            unlocked = sector.Number;
            SectorStore.Save(unlocked);
        }
        SetBanner();
    }

    private void TurnForHome()
    {
        terrain.Direction = -1;
        player.Reversed = true;
        player.Place(32, 16, 1);
        timer = 80;
        Sfx.Play(Sfx.LevelUp);
    }

    private void BeginLanding()
    {
        var reward = 0;
        if (sector.Convoy)
        {
            var afloat = convoy.Count(f => !f.Sunk);
            ConvoyAfloat = afloat;
            reward = afloat * 1000;
            if (afloat == convoyStart && afloat > 0) player.Lives = Math.Min(Player.MaxLives, player.Lives + 1);
            FinalScore += reward;
        }
        convoy.Clear();
        terrain.Direction = 1;
        player.Reversed = false;
        player.Place(player.X, 50, 1);
        landing = new Landing();
        phase = Phase.Landing;
        banner = "RECOVERY";
        subBanner = reward > 0 ? $"CONVOY +{reward}" : "LAND ON DECK";
        timer = 50;
    }

    private void Land()
    {
        if (timer > 0) timer--;
        var l = landing!;
        l.Update(player, direction);
        if (l.Stage == Landing.Phase.Trap && l.Steps == 1)
        {
            Sfx.Play(Sfx.Thud);
            banner = l.Grade;
            switch (l.Grade)
            {
                case "PERFECT":
                    player.Lives = Math.Min(Player.MaxLives, player.Lives + 1);
                    FinalScore += 1000;
                    subBanner = "+1 PLANE";
                    Sfx.Play(Sfx.ExtraLife);
                    break;
                case "GOOD":
                    FinalScore += 500;
                    subBanner = "+500";
                    Sfx.Play(Sfx.Score);
                    break;
                default:
                    FinalScore += 100;
                    subBanner = "+100";
                    break;
            }
            timer = 999;
        }
        if (l.Stage != Landing.Phase.Done) return;
        landing = null;
        SectorsCleared++;
        if (sector.Last)
        {
            phase = Phase.Finale;
            timer = 220;
            banner = "PACIFIC SECURE";
            subBanner = FinalScore.ToString();
            fireworks = new Fireworks(random: new Random(3));
            Sfx.Play(Sfx.Bonus);
            return;
        }
        phase = Phase.Map;
        timer = 90;
        sector = Sector.All[sector.Number];
        terrain.Style = sector.Style;
        banner = sector.Name;
        subBanner = $"SECTOR {sector.Number}";
    }

    private void ContinueScreen()
    {
        if (timer % 20 == 0) Sfx.Play(Sfx.Tick, 0.5f);
        if (AnyPressed)
        {
            Continues++;
            FinalScore = sectorStartScore;
            player.Lives = 3;
            player.Weapon = 0;
            player.Wingmen = 0;
            StartSector(sector.Number, true);
            return;
        }
        if (--timer <= 0) State = GameOverState.EndOfGame;
    }

    private void Picker()
    {
        if (direction.IsLeft() && tick % 5 == 0) choice = Math.Max(1, choice - 1);
        if (direction.IsRight() && tick % 5 == 0) choice = Math.Min(unlocked, choice + 1);
        if (AnyPressed || --timer <= 0)
        {
            Sfx.Play(Sfx.Select);
            if (choice == 1)
            {
                // Exactly the classic opening: the first wave is already built.
                phase = Phase.Briefing;
                timer = 65;
                SetBanner();
            }
            else StartSector(choice, false);
        }
    }

    private void SetBanner()
    {
        switch (phase)
        {
            case Phase.Briefing when sortie == sector.ReverseFrom:
                banner = "TURN FOR HOME";
                subBanner = "SCROLL REVERSES";
                break;
            case Phase.Briefing:
                banner = sector.Number == 1 ? (sortie == 1 ? "MIDWAY 1942" : "MIDWAY") : sector.Name;
                subBanner = $"SORTIE {sortie}";
                break;
            case Phase.Cleared:
                var last = sortie == sector.Sorties.Length;
                banner = last ? (sector.Number == 1 ? "MIDWAY SECURE" : "SECTOR SECURE") : "SECTOR CLEAR";
                subBanner = $"+{500 * sector.Level(sortie)}";
                break;
        }
    }
}

/// <summary>The furthest sector reached, so the picker can offer it. Kept beside the high scores.</summary>
internal static class SectorStore
{
    private static string File => Path.Combine(Path.GetDirectoryName(HighScoreTable.Directory)!, "pacific-wings-sector.txt");

    public static int Load()
    {
        try
        {
            return System.IO.File.Exists(File) && int.TryParse(System.IO.File.ReadAllText(File).Trim(), out var s)
                ? Math.Clamp(s, 1, Sector.All.Length)
                : 1;
        }
        catch
        {
            return 1;
        }
    }

    public static void Save(int sector)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllText(File, sector.ToString());
        }
        catch
        {
            // Only means the picker offers less next time.
        }
    }
}
