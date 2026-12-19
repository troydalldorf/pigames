using System.Drawing;
using Emberhold;
using Blackjack;
using Blindside;
using Blitz;
using BomberMan;
using Boomtown;
using Breachline;
using Breakout;
using Brinepop;
using Checkers;
using Cinderdeep;
using Chess;
using ConnectFour;
using DragonEgg;
using Core;
using Core.Fonts;
using Counterfire;
using Crossdeck;
using Delvebound;
using HotPass;
using Fingerboard;
using FireBrigade;
using FlappyBird;
using Frontline;
using GeometryWars;
using Jaywalker;
using Lanternfall;
using LastOrders;
using Loosestone;
using Skyspring;
using Shatterbelt;
using Slingwake;
using Topple;
using WreckingRun;
using Tidecoil;
using Skyburst;
using Brinkrun;
using LunarLander;
using Minesweeper;
using MoonbootMechanic;
using Othello;
using Ninefold;
using Patchbay;
using Shunt;
using Turnover;
using Hearthstead;
using Recall;
using Rivetrun;
using Morris;
using Runback;
using PacMan;
using PacificWings;
using Poker;
using DeadMansDice;
using Pong;
using Rallyquake;
using RallyX;
using RicochetTanks;
using RootBeerTapper;
using Round42;
using Kartwheel;
using Breakaway;
using Scaffold;
using Snake;
using Overspeed;
using SpikeRush;
using SalvoRush;
using Stacker;
using Swarmfall;
using Tetris;
using Threadlight;
using Tinmarch;
using TicTacToe;
using Undercut;
using Stormhold;
using Sunstrike;
using Starfall;
using Lifeline;
using LaserLab;
using GearWorks;

namespace All;

public enum Shelf { Recent, New, MostPlayed, Shooters, Action, Platform, BatAndBall, DriveAndFly, Puzzle, Tabletop, System }

public sealed record ShelfInfo(Shelf Id, string Title, Color Colour);

/// <summary>
/// One way to play a game: its chip label ("1P", "CO-OP"), how to make it, its frame interval, and
/// who plays it, which tells the game-over screen whether an ending is a win, a loss or just over.
/// </summary>
/// <param name="StepsPerSecond">
/// For a game that moves a fixed amount per Update: the Updates per second it gets (see GameRunner.Run).
/// Null for clock-timed games, and for frame-counted ones not measured yet.
/// </param>
public sealed record GameMode(string Label, Func<IPlayableGameElement> Create, int DisplayInterval = 33, PlayStyle Play = PlayStyle.Solo,
    double? StepsPerSecond = null);

/// <summary>A game in the menu, on one shelf, with one or more modes. The name keys its icon.</summary>
public sealed record GameEntry(string Name, Shelf Shelf, IReadOnlyList<GameMode> Modes);

public static class Catalog
{
    public static readonly IReadOnlyList<ShelfInfo> Shelves = new ShelfInfo[]
    {
        new(Shelf.Recent, "RECENT", Color.FromArgb(190, 178, 230)),
        new(Shelf.New, "NEW", Color.FromArgb(120, 235, 200)),
        new(Shelf.MostPlayed, "TOP PLAYS", Color.FromArgb(255, 196, 120)),
        new(Shelf.Shooters, "SHOOTERS", Color.FromArgb(63, 169, 255)),
        new(Shelf.Action, "ACTION", Color.FromArgb(255, 138, 42)),
        new(Shelf.Platform, "PLATFORM", Color.FromArgb(255, 77, 125)),
        new(Shelf.BatAndBall, "BAT & BALL", Color.FromArgb(34, 211, 166)),
        new(Shelf.DriveAndFly, "DRIVE & FLY", Color.FromArgb(255, 210, 63)),
        new(Shelf.Puzzle, "PUZZLE", Color.FromArgb(183, 123, 255)),
        new(Shelf.Tabletop, "TABLETOP", Color.FromArgb(143, 209, 79)),
        new(Shelf.System, "SYSTEM", Color.FromArgb(150, 170, 190)),
    };

    /// <summary>Shelves the menu fills itself (Recent, New, Top Plays, System), which no game is filed under.</summary>
    public static bool IsMenuShelf(Shelf s) => s is Shelf.Recent or Shelf.New or Shelf.MostPlayed or Shelf.System;

    /// <summary>How many of the newest games the NEW shelf shows.</summary>
    public const int NewCount = 7;

    /// <summary>The settings tile on the SYSTEM shelf. Green opens the settings screen instead of a game.</summary>
    public const string SettingsName = "Settings";

    private static GameEntry Game(string name, Shelf shelf, params GameMode[] modes) =>
        new(name, shelf, modes.Select(m => m.Play == Infer ? m with { Play = PlayOf(m.Label, shelf) } : m).ToArray());

    // Marks a mode whose play style should be read from its label once its shelf is known.
    private const PlayStyle Infer = (PlayStyle)(-1);

    private static GameMode M(string label, Func<IPlayableGameElement> create, int interval = 33, PlayStyle play = Infer,
        double? steps = null) =>
        new(label, create, interval, play, steps);

    /// <summary>
    /// Who plays a mode, read from its label: two players are rivals unless it says co-op, and a
    /// tabletop game for one is played against the computer. Pass play to M() when that's wrong.
    /// </summary>
    public static PlayStyle PlayOf(string label, Shelf shelf) => label switch
    {
        "CO-OP" => PlayStyle.Coop,
        "2P" or "RACE" or "RELAY" => PlayStyle.Versus,
        "CPU" => PlayStyle.VsComputer,
        "1P" when shelf == Shelf.Tabletop => PlayStyle.VsComputer,
        _ => PlayStyle.Solo,
    };

    // steps: games that move a fixed amount per Update run that many Updates a second (GameRunner.Run).
    // Each was measured on the cabinet from its frame log (2026-12-11), so it plays at the speed it always
    // has; raise one to speed that game up. Flappy Bird and Root Beer Tapper aren't measured yet.
    /// <summary>Every game in the arcade, in the order they appear on their shelves.</summary>
    public static IReadOnlyList<GameEntry> Build(IFontFactory fonts) => new[]
    {
        Game("Shatterbelt", Shelf.Shooters, M("1P", () => new ShatterbeltGame()), M("CO-OP", () => new ShatterbeltGame(ShatterbeltMode.Coop)), M("2P", () => new ShatterbeltGame(ShatterbeltMode.Duel))),
        Game("Swarmfall", Shelf.Shooters, M("1P", () => new SwarmfallGame()), M("CO-OP", () => new SwarmfallGame(SwarmfallMode.Coop)), M("2P", () => new SwarmfallGame(SwarmfallMode.Versus))),
        Game("Geometry Wars", Shelf.Shooters, M("1P", () => new GeometryWarsGame(), steps: 12.5)),
        Game("Slingwake", Shelf.Shooters, M("1P", () => new SlingwakeGame()), M("CO-OP", () => new SlingwakeGame(SlingwakeMode.Coop)), M("2P", () => new SlingwakeGame(SlingwakeMode.Versus))),
        Game("Shred Trials", Shelf.Shooters, M("1P", () => new SlingwakeGame(SlingwakeMode.Trials))),
        Game("Pacific Wings", Shelf.Shooters, M("1P", () => new PacificWingsGame(fonts), steps: 20.2)),
        Game("Sunstrike", Shelf.Shooters, M("1P", () => new SunstrikeGame())),
        Game("Starfall", Shelf.Shooters, M("1P", () => new StarfallGame())),
        Game("Counterfire", Shelf.Shooters, M("1P", () => new CounterfireGame()), M("CPU", () => new CounterfireGame(CounterfireMode.Cpu)), M("2P", () => new CounterfireGame(CounterfireMode.Versus))),
        Game("Buck Rogers", Shelf.Shooters, M("1P", () => new BuckRogersGame(), steps: 18.8)),
        Game("Round 42", Shelf.Shooters, M("1P", () => new Round42Game())),
        Game("Blindside", Shelf.Shooters, M("2P", () => new BlindsideGame())),
        Game("Ricochet Tanks", Shelf.Shooters, M("2P", () => new RicochetTanksGame())),
        Game("Wrecking Run", Shelf.Shooters, M("1P", () => new WreckingRunGame()), M("CO-OP", () => new WreckingRunGame(WreckingRunMode.Coop))),
        Game("Breachline", Shelf.Shooters, M("1P", () => new BreachlineGame()), M("CO-OP", () => new BreachlineGame(BreachlineMode.Coop)), M("2P", () => new BreachlineGame(BreachlineMode.Firefight))),

        Game("Bomber Man", Shelf.Action, M("1P", () => new BombermanGame(solo: true), play: PlayStyle.VsComputer), M("2P", () => new BombermanGame(fonts))),
        Game("Dig Dug", Shelf.Action, M("1P", () => new DigDugGame(), steps: 12.0)),
        Game("Topple", Shelf.Action, M("1P", () => new ToppleGame())),
        Game("Loosestone", Shelf.Action, M("1P", () => new LoosestoneGame()), M("RACE", () => new LoosestoneGame(LoosestoneMode.Race))),
        Game("Pac-Man", Shelf.Action, M("2P", () => new PacManGame(), steps: 20.8)),
        Game("Metro Rush", Shelf.Action, M("1P", () => new MetroRush.MetroRushGame(), 25)),
        Game("Brinkrun", Shelf.Action, M("1P", () => new BrinkrunGame()), M("RACE", () => new BrinkrunGame(BrinkrunMode.Race))),
        Game("Fire Brigade", Shelf.Action, M("1P", () => new FireBrigadeGame(), steps: 19.9)),
        Game("Root Beer Tapper", Shelf.Action, M("1P", () => new RootBeerTapperGame())),
        Game("Snake", Shelf.Action, M("1P", () => new SnakePlayableGame()), M("2P", () => new SnakeGame2P())),
        Game("Threadlight", Shelf.Action, M("1P", () => new ThreadlightGame()), M("RACE", () => new ThreadlightGame(ThreadlightMode.Race)), M("TAG", () => new ThreadlightGame(ThreadlightMode.Hunt), play: PlayStyle.Versus)),
        Game("Delvebound", Shelf.Action, M("1P", () => new DelveboundGame()), M("CO-OP", () => new DelveboundGame(DelveboundMode.Coop))),
        Game("Hot Pass", Shelf.Action, M("1P", () => new HotPassGame()), M("CO-OP", () => new HotPassGame(HotPassMode.Coop)), M("2P", () => new HotPassGame(HotPassMode.Versus))),
        Game("Emberhold", Shelf.Action, M("1P", () => new EmberholdGame()), M("CO-OP", () => new EmberholdGame(EmberholdMode.Coop))),
        // Opens on its own picker: the Mix, Gold Rush, Paintball or Hide and Seek, against the computer or a split panel.
        Game("Hearthstead", Shelf.Action, M("1P", () => new HearthsteadGame(), play: PlayStyle.VsComputer), M("2P", () => new HearthsteadGame(HearthsteadMode.Versus))),
        Game("Night Raid", Shelf.Action, M("1P", () => new HearthsteadGame(HearthsteadMode.Raid)), M("CO-OP", () => new HearthsteadGame(HearthsteadMode.RaidTogether))),
        Game("Skyburst", Shelf.Action, M("1P", () => new SkyburstGame()), M("2P", () => new SkyburstGame(SkyburstMode.Duel))),
        Game("Jaywalker", Shelf.Action, M("1P", () => new JaywalkerGame()), M("2P", () => new JaywalkerGame(JaywalkerMode.Crossfire))),

        Game("Spike Rush", Shelf.Platform, M("1P", () => new SpikeRushGame()), M("2P", () => new SpikeRushGame(SpikeRushMode.Duel))),
        Game("Moonboot", Shelf.Platform, M("1P", () => new MoonbootGame(), steps: 12.1)),
        Game("Brinepop", Shelf.Platform, M("1P", () => new BrinepopGame()), M("CO-OP", () => new BrinepopGame(BrinepopMode.Coop))),
        Game("Lanternfall", Shelf.Platform, M("1P", () => new LanternfallGame()), M("RELAY", () => new LanternfallGame(LanternfallMode.Relay))),
        Game("Cinderdeep", Shelf.Platform, M("1P", () => new CinderdeepGame()), M("RACE", () => new CinderdeepGame(CinderdeepMode.Race))),
        Game("Scaffold", Shelf.Platform, M("1P", () => new ScaffoldGame()), M("2P", () => new ScaffoldGame(versus: true))),
        Game("Skyspring", Shelf.Platform, M("1P", () => new SkyspringGame()), M("2P", () => new SkyspringGame(SkyspringMode.Duel))),
        Game("Rivetrun", Shelf.Platform, M("1P", () => new RivetrunGame())),

        Game("Breakout", Shelf.BatAndBall, M("1P", () => new BreakoutGame(BreakoutMode.Solo)), M("2P", () => new BreakoutGame(BreakoutMode.Versus)), M("CO-OP", () => new BreakoutGame(BreakoutMode.Coop))),
        Game("Pulse Pong", Shelf.BatAndBall, M("2P", () => new PongPlayableGame())),
        Game("Rallyquake", Shelf.BatAndBall, M("1P", () => new RallyquakeGame()), M("2P", () => new RallyquakeGame(RallyquakeMode.Versus))),
        Game("Stormhold", Shelf.BatAndBall, M("1P", () => new StormholdGame()), M("2P", () => new StormholdGame(players: 2))),
        Game("Dragon Egg", Shelf.BatAndBall, M("1P", () => new DragonEggGame()), M("CO-OP", () => new DragonEggGame(coop: true))),

        // 2P's track list ends with the battle bowl, so four ways to play fit in three chips.
        Game("Kartwheel", Shelf.DriveAndFly, M("GP", () => new KartwheelGame(), play: PlayStyle.Solo), M("TIME", () => new KartwheelGame(KartwheelMode.TimeTrial), play: PlayStyle.Solo),
            M("2P", () => new KartwheelGame(KartwheelMode.Versus))),
        Game("Breakaway", Shelf.DriveAndFly, M("1P", () => new BreakawayGame(), play: PlayStyle.Solo), M("2P", () => new BreakawayGame(BreakawayMode.Versus))),
        Game("Undercut", Shelf.DriveAndFly, M("1P", () => new UndercutGame()), M("2P", () => new UndercutGame(UndercutMode.Versus)), M("CO-OP", () => new UndercutGame(UndercutMode.Coop))),
        Game("Lifeline", Shelf.DriveAndFly, M("1P", () => new LifelineGame())),
        Game("Rally-X", Shelf.DriveAndFly, M("1P", () => new RallyXGame(), steps: 12.1)),
        Game("Lunar Lander", Shelf.DriveAndFly, M("1P", () => new LunarLanderGame()), M("2P", () => new LunarLanderGame(LunarLanderMode.Versus))),
        Game("Flappy Bird", Shelf.DriveAndFly, M("1P", () => new FlappyBirdGame(fonts), 50)),
        Game("Blitz", Shelf.DriveAndFly, M("1P", () => new BlitzGame())),

        Game("Tetris", Shelf.Puzzle, M("1P", () => new TetrisGame()), M("BLITZ", () => new TetrisGame(TetrisMode.Blitz)), M("2P", () => new DuoTetrisGame())),
        Game("Last Orders", Shelf.Puzzle, M("1P", () => new LastOrdersGame())),
        Game("Stacker", Shelf.Puzzle, M("1P", () => new StackerGame()), M("2P", () => new StackerGame(StackerMode.Duel))),
        Game("Mine Sweeper", Shelf.Puzzle, M("1P", () => new MinesweeperGame()), M("2P", () => new MinesweeperGame(MinesweeperMode.Hunt))),
        // 1P opens on Patchbay's own picker (Ladder or Surge); 2P is Race; CLAIM shares one board.
        Game("Tinmarch", Shelf.Puzzle, M("1P", () => new TinmarchGame()), M("CO-OP", () => new TinmarchGame(TinmarchMode.Coop))),
        Game("Gear Works", Shelf.Puzzle, M("1P", () => new GearWorksGame(), steps: GearWorksGame.StepsPerSecond),
            M("CO-OP", () => new GearWorksGame(coop: true), steps: GearWorksGame.StepsPerSecond)),
        Game("Laser Lab", Shelf.Puzzle, M("1P", () => new LaserLabGame(), steps: LaserLabGame.StepsPerSecond),
            M("CO-OP", () => new LaserLabGame(coop: true), steps: LaserLabGame.StepsPerSecond)),
        Game("Patchbay", Shelf.Puzzle, M("1P", () => new PatchbayGame()), M("2P", () => new PatchbayGame(PatchbayMode.Race)),
            M("CLAIM", () => new PatchbayGame(PatchbayMode.Claim), play: PlayStyle.Versus)),
        // 1P opens on Shunt's own picker (Shift rooms or Night Run); CO-OP shares one room; 2P is the duel, a race on a split yard.
        Game("Shunt", Shelf.Puzzle, M("1P", () => new ShuntGame()), M("CO-OP", () => new ShuntGame(ShuntMode.Coop)),
            M("2P", () => new ShuntGame(ShuntMode.Duel), play: PlayStyle.Versus)),
        // 1P opens on its own kitchen and room picker; RACE is the same room on two halves, each facing its seat.
        Game("Turnover", Shelf.Puzzle, M("1P", () => new TurnoverGame()), M("RACE", () => new TurnoverGame(race: true), play: PlayStyle.Versus)),
        Game("Tidecoil", Shelf.Puzzle, M("1P", () => new TidecoilGame()), M("2P", () => new TidecoilGame(TidecoilMode.Duel))),
        // 1P is Rush; DROP is the endless clearing game; 2P is Claim, both players on one board.
        Game("Ninefold", Shelf.Puzzle, M("1P", () => new NinefoldGame()), M("DROP", () => new NinefoldGame(NinefoldMode.Drop)),
            M("2P", () => new NinefoldGame(NinefoldMode.Claim))),
        Game("Master Mind", Shelf.Puzzle, M("1P", () => new Mastermind.MastermindGame()), M("2P", () => new Mastermind.MastermindGame(players: 2))),
        Game("Pairs", Shelf.Puzzle, M("1P", () => new PairsGame()), M("CPU", () => new PairsGame(PairsMode.VsComputer)), M("2P", () => new PairsGame(PairsMode.Versus))),
        Game("Echo", Shelf.Puzzle, M("1P", () => new EchoGame()), M("2P", () => new EchoGame(EchoMode.Chain))),
        Game("Glimpse", Shelf.Puzzle, M("1P", () => new GlimpseGame()), M("2P", () => new GlimpseGame(GlimpseMode.Race))),

        Game("Crossdeck", Shelf.Tabletop, M("CO-OP", () => new CrossdeckGame()), M("1P", () => new CrossdeckGame(CrossdeckMode.Solo), play: PlayStyle.Solo)),
        Game("Boomtown", Shelf.Tabletop, M("1P", () => new BoomtownGame(BoomtownMode.VsComputer)), M("2P", () => new BoomtownGame())),
        Game("Runback", Shelf.Tabletop, M("1P", () => new RunbackGame(RunbackMode.VsComputer)), M("2P", () => new RunbackGame())),
        Game("Chess", Shelf.Tabletop, M("1P", () => new ChessGame(ChessMode.Classic1P)), M("2P", () => new ChessGame(ChessMode.Classic2P)),
            M("MATE", () => new MateRushGame())),
        Game("Chess Rush", Shelf.Tabletop, M("1P", () => new ChessGame(ChessMode.Rush1P)), M("2P", () => new ChessGame(ChessMode.Rush2P))),
        Game("Frontline", Shelf.Tabletop, M("1P", () => new FrontlineGame(FrontlineMode.VsComputer)), M("2P", () => new FrontlineGame())),
        Game("Fingerboard", Shelf.Tabletop, M("1P", () => new FingerboardGame(FingerboardMode.VsComputer)), M("2P", () => new FingerboardGame()),
            M("RUSH", () => new FingerboardGame(FingerboardMode.Rush), play: PlayStyle.Versus)),
        Game("Trick Shots", Shelf.Tabletop, M("1P", () => new FingerboardGame(FingerboardMode.Tricks), play: PlayStyle.Solo)),
        Game("Checkers", Shelf.Tabletop, M("1P", () => new CheckersGame(CheckersMode.VsComputer)), M("2P", () => new CheckersGame())),
        Game("Morris", Shelf.Tabletop, M("1P", () => new MorrisGame(MorrisMode.VsComputer)), M("2P", () => new MorrisGame())),
        Game("Othello", Shelf.Tabletop, M("1P", () => new OthelloGame(OthelloMode.VsComputer)), M("2P", () => new OthelloGame())),
        Game("Connect Four", Shelf.Tabletop, M("1P", () => new ConnectFourGame(solo: true), steps: 19.8), M("2P", () => new ConnectFourGame(), steps: 19.8)),
        Game("Salvo Rush", Shelf.Tabletop, M("1P", () => new SalvoRushGame(SalvoMode.VsComputer)), M("2P", () => new SalvoRushGame())),
        Game("Tic Tac Toe", Shelf.Tabletop, M("1P", () => new TicTacToeGame(TicTacToeMode.VsComputer)), M("2P", () => new TicTacToeGame())),
        Game("Blackjack", Shelf.Tabletop, M("1P", () => new BlackjackGame(), play: PlayStyle.Solo)),
        // 1P only: four hidden hands of dice can't share one screen with a second player. EASY or HARD is picked on its title.
        Game("Dead Man's Dice", Shelf.Tabletop, M("1P", () => new DeadMansDiceGame())),
        Game("Poker", Shelf.Tabletop, M("TEXAS", () => new HoldemGame()), M("DRAW", () => new VideoPokerGame())),
        Game("Overspeed", Shelf.Tabletop, M("1P", () => new OverspeedGame(OverspeedMode.Gauntlet)), M("2P", () => new OverspeedGame()),
            M("RUSH", () => new OverspeedGame(OverspeedMode.Rush), play: PlayStyle.Solo)),
    };
}
