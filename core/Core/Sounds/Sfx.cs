namespace Core.Sounds;

/// <summary>
/// The arcade's stock sound effects, made by <see cref="Sound"/>'s synth. Play one with
/// <c>Sfx.Play(Sfx.Coin)</c>; vary it with pitch (<c>Sfx.Play(Sfx.Bounce, pitch: 1.2f)</c>) so
/// repeated sounds don't grate, or by how hard something hit (<c>gain</c>). A game wanting its own
/// sound makes one the same way, as a static field, from <see cref="Sound.Tone"/>, <see cref="Sound.Noise"/>
/// and <see cref="Sound.Notes"/>.
/// Keep the arcade's feel: short, bright, chip-style sounds. The runner and menu already play the
/// start, pause, game-over and high-score sounds, so games shouldn't play those themselves.
/// </summary>
public static class Sfx
{
    /// <summary>Shorthand for <see cref="Audio.Play"/>.</summary>
    public static void Play(Sound? sound, float gain = 1, float pitch = 1) => Audio.Play(sound, gain, pitch);

    /// <summary>Plays a sound with a small random change of pitch, so a sound heard over and over stays lively.</summary>
    public static void PlayVaried(Sound? sound, float gain = 1, float spread = 0.08f) =>
        Audio.Play(sound, gain, 1 + (float)(Random.Shared.NextDouble() * 2 - 1) * spread);

    private static Sound T(Wave w, double from, double to, double s, float v = 0.3f, double fade = 1, double vib = 0, double vibHz = 8) =>
        Sound.Tone(w, from, to, s, v, 0.003, fade, vib, vibHz);

    private static Sound N(double s, double from, double to, float v = 0.3f, double fade = 1.5) => Sound.Noise(s, from, to, v, 0.002, fade);

    // ---- Interface: menus, cursors, choices

    /// <summary>A cursor stepping to the next item.</summary>
    public static readonly Sound Tick = T(Wave.Pulse25, 1800, 1700, 0.025, 0.16f, 2).Named("tick");
    /// <summary>A larger move: changing page, shelf or column.</summary>
    public static readonly Sound Swish = N(0.09, 9000, 2500, 0.13f, 1).With(T(Wave.Triangle, 300, 900, 0.09, 0.15f)).Named("swish");
    /// <summary>Confirming a choice.</summary>
    public static readonly Sound Select = T(Wave.Square, 660, 660, 0.05, 0.2f, 0.5).Then(T(Wave.Square, 990, 990, 0.09, 0.2f)).Named("select");
    /// <summary>Backing out or cancelling.</summary>
    public static readonly Sound Back = T(Wave.Square, 700, 700, 0.05, 0.18f, 0.5).Then(T(Wave.Square, 440, 440, 0.08, 0.18f)).Named("back");
    /// <summary>Not allowed: a dull buzz.</summary>
    public static readonly Sound Error = T(Wave.Saw, 140, 130, 0.16, 0.22f, 0.3).Named("error");
    /// <summary>A small click: placing a piece, flipping a card, toggling something.</summary>
    public static readonly Sound Click = T(Wave.Triangle, 1400, 500, 0.03, 0.28f, 2).With(N(0.015, 12000, 6000, 0.08f)).Named("click");
    /// <summary>A piece set down firmly on a board.</summary>
    public static readonly Sound Place = T(Wave.Triangle, 420, 180, 0.07, 0.35f, 2).With(N(0.03, 5000, 1500, 0.12f)).Named("place");
    /// <summary>A card dealt or a tile slid.</summary>
    public static readonly Sound Card = N(0.06, 12000, 4000, 0.14f, 2).With(T(Wave.Triangle, 900, 600, 0.03, 0.08f)).Named("card");
    /// <summary>A timer tick, for countdowns and clocks running low (use <see cref="Tock"/> alternately).</summary>
    public static readonly Sound TickTock = T(Wave.Square, 1200, 1200, 0.03, 0.18f, 2).Named("ticktock");
    public static readonly Sound Tock = T(Wave.Square, 900, 900, 0.03, 0.18f, 2).Named("tock");
    /// <summary>A countdown beat (3, 2, 1) and the "go" after it.</summary>
    public static readonly Sound Beat = T(Wave.Square, 523, 523, 0.11, 0.22f, 0.6).Named("beat");
    public static readonly Sound Go = T(Wave.Square, 1046, 1046, 0.28, 0.24f, 0.8).With(T(Wave.Square, 1568, 1568, 0.28, 0.1f, 0.8)).Named("go");

    // ---- Movement

    public static readonly Sound Jump = T(Wave.Square, 300, 700, 0.12, 0.2f, 0.8).Named("jump");
    public static readonly Sound BigJump = T(Wave.Square, 220, 880, 0.2, 0.22f, 0.7, 0.02, 14).Named("big jump");
    public static readonly Sound Land = T(Wave.Triangle, 160, 70, 0.06, 0.35f, 2).With(N(0.04, 2000, 600, 0.12f)).Named("land");
    public static readonly Sound Step = N(0.025, 3000, 1500, 0.1f, 2).Named("step");
    public static readonly Sound Flap = N(0.07, 2500, 5000, 0.14f, 1).With(T(Wave.Triangle, 250, 450, 0.06, 0.12f)).Named("flap");
    public static readonly Sound Dash = N(0.16, 3000, 9000, 0.16f, 1).With(T(Wave.Saw, 200, 600, 0.12, 0.08f)).Named("dash");
    public static readonly Sound Whoosh = N(0.22, 1500, 7000, 0.15f, 1).Named("whoosh");
    /// <summary>Climbing, digging or sliding a short way: a soft scrape.</summary>
    public static readonly Sound Scrape = N(0.05, 1800, 1200, 0.1f, 1).Named("scrape");
    public static readonly Sound Splash = N(0.3, 6000, 1200, 0.22f, 1.5).With(T(Wave.Sine, 500, 200, 0.12, 0.1f)).Named("splash");
    /// <summary>Tyres sliding.</summary>
    public static readonly Sound Skid = N(0.25, 3500, 2800, 0.12f, 0.6).With(T(Wave.Saw, 520, 480, 0.25, 0.05f, 0.6, 0.04, 30)).Named("skid");
    /// <summary>A short burst of thrust or an engine rev; replay it while the throttle is held.</summary>
    public static readonly Sound Thrust = N(0.12, 600, 500, 0.14f, 0.4).Named("thrust");
    public static readonly Sound Rev = T(Wave.Saw, 90, 180, 0.25, 0.14f, 0.5, 0.05, 25).Named("rev");

    // ---- Shooting

    public static readonly Sound Shoot = T(Wave.Square, 1400, 350, 0.09, 0.17f, 1.5).Named("shoot");
    public static readonly Sound Laser = T(Wave.Pulse25, 2200, 300, 0.14, 0.17f, 1.2).Named("laser");
    public static readonly Sound HeavyShot = N(0.12, 4000, 400, 0.25f, 1.5).With(T(Wave.Square, 500, 90, 0.12, 0.18f, 1.5)).Named("heavy shot");
    public static readonly Sound EnemyShot = T(Wave.Triangle, 900, 400, 0.1, 0.16f, 1.2).Named("enemy shot");
    /// <summary>A missile or rocket leaving.</summary>
    public static readonly Sound Launch = N(0.35, 1200, 5000, 0.17f, 0.8).With(T(Wave.Saw, 120, 400, 0.3, 0.06f)).Named("launch");

    // ---- Hits and breaks

    public static readonly Sound Hit = N(0.06, 6000, 1500, 0.26f, 2).With(T(Wave.Square, 300, 120, 0.06, 0.15f, 2)).Named("hit");
    public static readonly Sound Hurt = T(Wave.Square, 600, 150, 0.22, 0.22f, 1, 0.06, 30).Named("hurt");
    /// <summary>A small enemy popped.</summary>
    public static readonly Sound Pop = T(Wave.Square, 900, 1800, 0.05, 0.2f, 1).With(N(0.05, 9000, 3000, 0.1f)).Named("pop");
    public static readonly Sound Explosion = N(0.45, 3000, 120, 0.4f, 1.4).Named("explosion");
    public static readonly Sound BigExplosion = N(0.9, 2500, 60, 0.45f, 1.2).With(T(Wave.Sine, 90, 30, 0.6, 0.3f, 1.5)).Named("big explosion");
    public static readonly Sound SmallExplosion = N(0.2, 5000, 400, 0.3f, 1.6).Named("small explosion");
    /// <summary>Something brittle breaking: a brick, glass, a crate.</summary>
    public static readonly Sound Break = N(0.12, 10000, 2500, 0.24f, 1.6).With(T(Wave.Square, 1200, 400, 0.08, 0.1f, 2)).Named("break");
    public static readonly Sound Crash = N(0.5, 2200, 200, 0.4f, 1.2).With(T(Wave.Saw, 160, 60, 0.3, 0.12f, 1.5)).Named("crash");
    /// <summary>A heavy thud: something dropped or slammed.</summary>
    public static readonly Sound Thud = T(Wave.Sine, 120, 45, 0.18, 0.5f, 2).With(N(0.05, 1500, 300, 0.15f)).Named("thud");
    public static readonly Sound Zap = T(Wave.Saw, 2500, 150, 0.2, 0.18f, 1, 0.2, 60).With(N(0.2, 9000, 3000, 0.08f)).Named("zap");
    /// <summary>A shield or armour taking a hit.</summary>
    public static readonly Sound Clang = T(Wave.Square, 1250, 1180, 0.25, 0.14f, 2).With(T(Wave.Square, 1870, 1800, 0.25, 0.08f, 2)).With(N(0.03, 9000, 5000, 0.12f)).Named("clang");

    // ---- Balls and bats

    public static readonly Sound Bounce = T(Wave.Square, 520, 520, 0.04, 0.22f, 1).Named("bounce");
    public static readonly Sound Paddle = T(Wave.Square, 780, 780, 0.05, 0.24f, 1).Named("paddle");
    public static readonly Sound Wall = T(Wave.Square, 390, 390, 0.035, 0.18f, 1).Named("wall");
    public static readonly Sound Bumper = T(Wave.Square, 300, 900, 0.07, 0.26f, 1).With(N(0.03, 8000, 4000, 0.1f)).Named("bumper");
    public static readonly Sound Flipper = T(Wave.Triangle, 200, 120, 0.05, 0.35f, 2).With(N(0.04, 4000, 1500, 0.14f)).Named("flipper");
    /// <summary>A ball or puck lost: falling past the bat, into a pocket, out of play.</summary>
    public static readonly Sound Drain = T(Wave.Triangle, 600, 90, 0.5, 0.3f, 1).Named("drain");

    // ---- Rewards

    public static readonly Sound Coin = T(Wave.Square, 988, 988, 0.06, 0.18f, 0).Then(T(Wave.Square, 1319, 1319, 0.22, 0.18f, 1.2)).Named("coin");
    public static readonly Sound Pickup = T(Wave.Pulse25, 700, 1600, 0.09, 0.18f, 0.6).Named("pickup");
    public static readonly Sound PowerUp = Sound.Notes("C5:0.5 E5:0.5 G5:0.5 C6:0.5 E6:0.5 G6:1", 0.045, Wave.Pulse25, 0.18f, 0.4).Named("power up");
    public static readonly Sound PowerDown = Sound.Notes("G5:0.5 E5:0.5 C5:0.5 G4:1", 0.06, Wave.Pulse25, 0.17f, 0.4).Named("power down");
    public static readonly Sound ExtraLife = Sound.Notes("E6:0.5 G6:0.5 E7:0.5 C7:0.5 D7:0.5 G7:1", 0.07, Wave.Square, 0.16f, 0.5).Named("extra life");
    /// <summary>Points scored: a goal, a cleared line, a captured piece.</summary>
    public static readonly Sound Score = Sound.Notes("G5:0.5 C6:1.5", 0.07, Wave.Square, 0.18f, 0.7).Named("score");
    /// <summary>A combo or chain going up; pitch it up with the combo count.</summary>
    public static readonly Sound Combo = T(Wave.Pulse25, 880, 1320, 0.07, 0.17f, 0.8).Then(T(Wave.Pulse25, 1320, 1760, 0.09, 0.15f, 1.2)).Named("combo");
    public static readonly Sound Bonus = Sound.Notes("C6:0.5 D6:0.5 E6:0.5 G6:0.5 C7:2", 0.05, Wave.Square, 0.16f, 0.6).Echo(0.12, 0.35f, 2).Named("bonus");
    /// <summary>A line, row or set cleared.</summary>
    public static readonly Sound Clear = T(Wave.Square, 400, 1600, 0.18, 0.18f, 0.6).With(N(0.18, 3000, 10000, 0.08f, 1)).Named("clear");
    /// <summary>A big clear: four lines at once, a full board, a perfect.</summary>
    public static readonly Sound BigClear = Sound.Notes("C5:0.5 G5:0.5 C6:0.5 E6:0.5 G6:0.5 C7:2", 0.05, Wave.Square, 0.18f, 0.5)
        .With(N(0.5, 3000, 12000, 0.1f, 1)).Echo(0.1, 0.3f, 2).Named("big clear");
    /// <summary>A level or stage finished.</summary>
    public static readonly Sound LevelUp = Sound.Notes("C5 E5 G5 C6:0.5 - E5 G5 C6 E6:3", 0.085, Wave.Square, 0.17f, 0.5).Named("level up");
    /// <summary>Something matched or unlocked: a pair found, a door opened.</summary>
    public static readonly Sound Match = Sound.Notes("E6:0.5 B6:1.5", 0.06, Wave.Triangle, 0.3f, 0.8).Named("match");
    /// <summary>Something that didn't match: a wrong guess, a miss.</summary>
    public static readonly Sound Miss = Sound.Notes("Eb4:0.7 B3:1.3", 0.07, Wave.Triangle, 0.3f, 0.8).Named("miss");

    // ---- Danger and losing

    /// <summary>A life lost.</summary>
    public static readonly Sound Die = T(Wave.Square, 800, 90, 0.6, 0.22f, 0.8, 0.05, 18).Named("die");
    /// <summary>A warning: time running out, an enemy appearing, a low fuel light.</summary>
    public static readonly Sound Alarm = T(Wave.Square, 880, 880, 0.12, 0.17f, 0).Then(T(Wave.Square, 660, 660, 0.12, 0.17f, 0)).Named("alarm");
    /// <summary>Something big arriving: a boss, a wave, a storm.</summary>
    public static readonly Sound Warning = T(Wave.Saw, 110, 220, 0.4, 0.2f, 0.3, 0.03, 6).Then(T(Wave.Saw, 110, 220, 0.4, 0.2f, 0.8, 0.03, 6)).Named("warning");
    public static readonly Sound Spawn = T(Wave.Triangle, 200, 1200, 0.25, 0.18f, 0.5, 0.08, 20).Named("spawn");
    public static readonly Sound Teleport = T(Wave.Sine, 300, 2400, 0.18, 0.2f, 0.4, 0.15, 40).Named("teleport");
    public static readonly Sound Freeze = T(Wave.Triangle, 2400, 1800, 0.3, 0.14f, 1, 0.1, 50).Named("freeze");

    // ---- The console's own: the runner and menu play these, so games don't need to.

    public static class Arcade
    {
        public static readonly Sound Startup = Sound.Notes("C4:0.5 G4:0.5 C5:0.5 E5:0.5 G5:0.5 C6:3", 0.07, Wave.Pulse25, 0.17f, 0.6)
            .With(Sound.Notes("C3:6", 0.07, Wave.Triangle, 0.25f, 0.8)).Echo(0.14, 0.3f, 2).Named("startup");
        public static readonly Sound MenuMove = T(Wave.Pulse25, 1500, 1350, 0.03, 0.13f, 2).Named("menu move");
        public static readonly Sound ShelfChange = N(0.11, 8000, 2000, 0.1f, 1).With(T(Wave.Triangle, 350, 700, 0.11, 0.14f)).Named("menu shelf");
        public static readonly Sound Arm = T(Wave.Square, 880, 880, 0.05, 0.16f, 1).Named("menu arm");
        public static readonly Sound ModeChange = T(Wave.Pulse25, 1100, 1100, 0.035, 0.13f, 1.5).Named("menu mode");
        public static readonly Sound Cancel = Back;
        /// <summary>The launch zoom: a rising sweep with a sparkle, into the game.</summary>
        public static readonly Sound Launch = T(Wave.Square, 220, 1760, 0.35, 0.14f, 0.3, 0.02, 30)
            .With(N(0.35, 2000, 12000, 0.06f, 0.5))
            .Then(Sound.Notes("C6:0.5 G6:2", 0.07, Wave.Pulse25, 0.15f, 0.8)).Named("menu launch");
        public static readonly Sound Return = T(Wave.Square, 1500, 300, 0.25, 0.11f, 1).Named("menu return");
        public static readonly Sound Offer = Sound.Notes("G5:0.5 C6:0.5 E6:1.5", 0.08, Wave.Triangle, 0.28f, 0.8).Named("menu offer");

        /// <summary>A game starting, after the menu's zoom.</summary>
        public static readonly Sound GameStart = Sound.Notes("C5:0.5 C5:0.5 G5:1", 0.06, Wave.Square, 0.15f, 0.6).Named("game start");
        public static readonly Sound Pause = T(Wave.Square, 1000, 1000, 0.05, 0.16f, 0).Then(T(Wave.Square, 750, 750, 0.05, 0.16f, 0))
            .Then(T(Wave.Square, 500, 500, 0.12, 0.16f, 1)).Named("pause");
        public static readonly Sound CountBeat = Beat;
        public static readonly Sound CountGo = Go;
        public static readonly Sound Quit = T(Wave.Square, 600, 120, 0.4, 0.17f, 1).Named("quit");

        public static readonly Sound Win = Sound.Notes("C5:0.5 E5:0.5 G5:0.5 C6:1 G5:0.5 C6:3", 0.09, Wave.Pulse25, 0.18f, 0.5)
            .With(Sound.Notes("C4:2 G3:2 C4:3", 0.09, Wave.Triangle, 0.25f, 0.7)).Named("win");
        public static readonly Sound Lose = Sound.Notes("G4:1 Gb4:1 F4:1 E4:4", 0.14, Wave.Square, 0.17f, 0.5, 0.01)
            .With(Sound.Notes("C3:7", 0.14, Wave.Triangle, 0.22f, 0.7)).Named("lose");
        public static readonly Sound Over = Sound.Notes("E5:1 C5:1 A4:1 G4:3", 0.11, Wave.Pulse25, 0.16f, 0.6)
            .With(Sound.Notes("A3:3 C3:3", 0.11, Wave.Triangle, 0.22f, 0.7)).Named("game over");
        public static readonly Sound Draw = Sound.Notes("C5:1 G4:1 C5:3", 0.11, Wave.Triangle, 0.28f, 0.6).Named("draw");
        public static readonly Sound HighScore = Sound.Notes("G5:0.5 G5:0.5 G5:0.5 C6:1.5 - E6:0.5 D6:0.5 C6:0.5 G6:4", 0.075, Wave.Square, 0.17f, 0.4)
            .With(Sound.Notes("C4:2 G3:2 C4:2 E4:4", 0.075, Wave.Triangle, 0.22f, 0.7)).Echo(0.15, 0.25f, 2).Named("high score");
        public static readonly Sound Letter = T(Wave.Pulse25, 1300, 1300, 0.03, 0.14f, 1.5).Named("letter");
        public static readonly Sound Saved = Sound.Notes("C6:0.5 E6:0.5 G6:0.5 C7:2", 0.06, Wave.Square, 0.16f, 0.5).Echo(0.12, 0.3f, 2).Named("saved");
    }

    /// <summary>Every stock effect by name, for the sound test.</summary>
    public static IReadOnlyList<Sound> All() =>
        typeof(Sfx).GetFields().Concat(typeof(Arcade).GetFields())
            .Where(f => f.FieldType == typeof(Sound)).Select(f => (Sound)f.GetValue(null)!).Distinct().ToList();
}
