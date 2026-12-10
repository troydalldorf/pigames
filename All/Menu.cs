using System.Diagnostics;
using System.Drawing;
using Asteroids;
using Blitz;
using BomberMan;
using Breakout;
using Brinepop;
using Checkers;
using Cinderdeep;
using Chess;
using ConnectFour;
using Core;
using Core.Display;
using Core.Fonts;
using Core.Runner;
using Core.Sounds;
using FireBrigade;
using FlappyBird;
using GeometryWars;
using Jaywalker;
using Lanternfall;
using LunarLander;
using MemoryCard;
using Minesweeper;
using MoonbootMechanic;
using Othello;
using PacMan;
using PacificWings;
using Undercut;
using Pong;
using Rallyquake;
using RallyX;
using RicochetTanks;
using RootBeerTapper;
using Round42;
using Snake;
using SpikeRush;
using Swarmfall;
using Speed;
using Stacker;
using Tetris;
using TicTacToe;

namespace All;

public class Menu : IPlayableGameElement
{
    private readonly GameRunner runner;
    private readonly IFontFactory fontFactory;
    private readonly IFont font;
    private int cursor;
    private readonly Stopwatch stopwatch = new();
    private readonly Random random = new();
    private readonly SoundPlayer soundPlayer = new();
    private readonly Sound selectSound = new Sound("./sfx/select.mp3");

    private const int Offset = 6;
    private const int ItemHeight = 6;
    private const int ItemsPerPage = 64/ItemHeight;

    // Stick: one move per push, then auto-repeat only after a longer hold.
    private const int RepeatDelayMs = 350;
    private const int RepeatIntervalMs = 120;
    // Green must read pressed this many frames in a row, so one glitched read can't start a game.
    private const int GreenConfirmReads = 2;

    private JoystickDirection heldDirection = JoystickDirection.None;
    private long nextRepeatAt;
    private bool stickNeedsRelease; // After a game, a stick still held must be let go first.
    private int greenReads;
    private bool greenArmed; // Set once Green has been seen released, so a held Green never launches.

    private readonly GameItem[] items;

    public Menu(GameRunner runner, IFontFactory fontFactory)
    {
        this.fontFactory = fontFactory;
        this.runner = runner;
        this.font = fontFactory.GetFont(LedFontType.FontTomThumb);
        stopwatch.Start();
        this.items = new GameItem[]
        {
            new("Asteroid", () => new AsteroidsGame(this.fontFactory)),
            new("Astro Chicken 1P", () => new AstroChicken.SoloAstroChicken()),
            new("Astro Chicken 2P", () => new AstroChicken.AstroChicken()),
            new("Blitz", () => new BlitzGame()),
            new("Bomber Man 1P", () => new BombermanGame(solo: true)),
            new("Bomber Man 2P", () => new BombermanGame(fontFactory)),
            new("Breakout 1P", () => new BreakoutGame(BreakoutMode.Solo)),
            new("Breakout 2P", () => new BreakoutGame(BreakoutMode.Versus)),
            new("Breakout Co-op", () => new BreakoutGame(BreakoutMode.Coop)),
            new("Brinepop 1P", () => new BrinepopGame()),
            new("Brinepop Co-op", () => new BrinepopGame(BrinepopMode.Coop)),
            new("Buck Rogers 1P", () => new BuckRogersGame()),
            new("Connect Four 1P", () => new ConnectFourGame(solo: true)),
            new("Connect Four 2P", () => new ConnectFourGame()),
            new("Checkers 1P", () => new CheckersGame(CheckersMode.VsComputer)),
            new("Checkers 2P", () => new CheckersGame()),
            new("Cinderdeep 1P", () => new CinderdeepGame()),
            new("Cinderdeep 2P", () => new CinderdeepGame(CinderdeepMode.Race)),
            new("Chess", () => new ChessGame()),
            new("Dig Dug 1P", () => new DigDugGame()),
            new("Fire Brigade 1P", () => new FireBrigadeGame()),
            new("Flappy Bird", () => new FlappyBirdGame(fontFactory), 50),
            new("Geometry Wars 1P", () => new GeometryWarsGame()),
            new("Jaywalker 1P", () => new JaywalkerGame()),
            new("Jaywalker 2P", () => new JaywalkerGame(JaywalkerMode.Crossfire)),
            new("Lanternfall 1P", () => new LanternfallGame()),
            new("Lanternfall 2P", () => new LanternfallGame(LanternfallMode.Relay)),
            new("Lunar Lander 1P", () => new LunarLanderGame(fontFactory)),
            new("Othello 1P", () => new OthelloGame(OthelloMode.VsComputer)),
            new("Othello 2P", () => new OthelloGame()),
            new("Master Mind 1P", () => new Mastermind.MastermindGame(fontFactory)),
            new("Master Mind 2P", () => new Mastermind.DuoMastermindGame(fontFactory)),
            new("Maze 1/2P", () => new MazeGame(this.fontFactory)),
            new("Memory", () => new MemoryCardGame()),
            new("Metro Rush 1P", () => new MetroRush.MetroRushGame(), 25),
            new("Mine Sweeper", () => new MinesweeperGame(fontFactory)),
            new("Moonboot 1P", () => new MoonbootGame()),
            new("Pulse Pong 2P", () => new PongPlayableGame()),
            new("Rallyquake 1P", () => new RallyquakeGame()),
            new("Rallyquake 2P", () => new RallyquakeGame(RallyquakeMode.Versus)),
            new("Pac-Man 2P", () => new PacManGame()),
            new("Pacific Wings 1P", () => new PacificWingsGame(fontFactory)),
            new("Undercut 1P", () => new UndercutGame()),
            new("Undercut 2P", () => new UndercutGame(UndercutMode.Versus)),
            new("Undercut Co-op", () => new UndercutGame(UndercutMode.Coop)),
            new("Rally-X 1P", () => new RallyXGame()),
            new("Ricochet Tanks 2P", () => new RicochetTanksGame()),
            new("Root Beer Tapper", () => new RootBeerTapperGame()),
            new("Round 42 1P", () => new Round42Game()),
            new("Snake 1P", () => new SnakePlayableGame()),
            new("Snake 2P", () => new SnakeGame2P()),
            new("Swarmfall 1P", () => new SwarmfallGame()),
            new("Swarmfall Co-op", () => new SwarmfallGame(SwarmfallMode.Coop)),
            new("Swarmfall 2P", () => new SwarmfallGame(SwarmfallMode.Versus)),
            new("Spike Rush 1P", () => new SpikeRushGame()),
            new("Spike Rush 2P", () => new SpikeRushGame(SpikeRushMode.Duel)),
            new("Speed 2P", () => new SpeedGame(fontFactory)),
            new("Stacker 1P", () => new StackerGame()),
            new("Stacker 2P", () => new StackerGame(StackerMode.Duel)),
            new("Tic Tac Toe 2P", () => new TicTacToeGame(fontFactory)),
            new("Tetris 1P", () => new TetrisGame()),
            new("Tetris Blitz", () => new TetrisGame(TetrisMode.Blitz)),
            new("Tetris 2P", () => new DuoTetrisGame()),
        };
    }

    public void HandleInput(IPlayerConsole console)
    {
        var buttons = console.ReadButtons();

        // Green first, against the item currently drawn, and nothing else this frame.
        if (buttons.IsGreenPushed())
        {
            greenReads++;
            if (greenArmed && greenReads == GreenConfirmReads)
            {
                LaunchSelected();
                return;
            }
        }
        else
        {
            greenReads = 0;
            greenArmed = true;
            MoveCursor(console.ReadJoystick());
        }

        var r = random.Next(0, 4);
        console.LightButtons(r == 0, r == 1, r == 2, r == 3);
    }

    private void MoveCursor(JoystickDirection stick)
    {
        var direction = stick.IsDown() ? JoystickDirection.Down
            : stick.IsUp() ? JoystickDirection.Up
            : JoystickDirection.None;
        var now = stopwatch.ElapsedMilliseconds;

        if (direction == JoystickDirection.None)
        {
            heldDirection = JoystickDirection.None;
            stickNeedsRelease = false;
            return;
        }
        if (stickNeedsRelease) return;

        if (direction != heldDirection)
        {
            // New push: move once, then wait before repeating.
            heldDirection = direction;
            nextRepeatAt = now + RepeatDelayMs;
        }
        else if (now >= nextRepeatAt)
        {
            nextRepeatAt = now + RepeatIntervalMs;
        }
        else
        {
            return;
        }

        cursor += direction == JoystickDirection.Down ? 1 : -1;
        if (cursor < 0) cursor = items.Length - 1;
        if (cursor >= items.Length) cursor = 0;
    }

    private void LaunchSelected()
    {
        var (name, game, displayInterval) = items[cursor];
        //soundPlayer.Play(selectSound);
        runner.Run(game, displayInterval, name:name);

        // Back from the game: ignore anything still held until it's released.
        greenArmed = false;
        greenReads = 0;
        heldDirection = JoystickDirection.None;
        stickNeedsRelease = true;
    }

    public void Update()
    {
    }

    public void Draw(IDisplay display)
    {
        display.DrawRectangle(0, 0, 64, 64, Color.Blue);
        var page = cursor / ItemsPerPage;
        for (var i=0; i < ItemsPerPage; i++)
        {
            var itemNo = page * ItemsPerPage + i;
            if (itemNo >= items.Length) break; 
            var item = items[itemNo];
            const int x = 1;
            var y = Offset + i * ItemHeight;
            if (cursor == itemNo)
            {
                display.DrawRectangle(x, y-5, 64, ItemHeight, Color.LightSkyBlue, Color.LightSkyBlue);
                font.DrawText(display, x, y, Color.Black, item.Name);
            }
            else
            {
                font.DrawText(display, x, y, Color.LightSkyBlue, item.Name);
            }
        }
    }

    public GameOverState State => GameOverState.None;
}