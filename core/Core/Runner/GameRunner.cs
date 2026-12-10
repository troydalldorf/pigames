using Core.Display;
using Core.Fonts;
using Core.Inputs;
using Core.Runner.RunnerElements;
using Core.Runner.State;
using Core.Scores;
using Core.Sounds;

namespace Core.Runner;

public class GameRunner : IDisposable
{
    private readonly IDisplay display;
    private readonly IFontFactory fontFactory;
    private readonly Player1Console p1Console;
    private readonly Player2Console p2Console;
    private readonly PlayableGameOverElement gameOverElement;
    private readonly PauseElement pauseElement;
    private readonly Leaderboard leaderboardElement = new();
    //private readonly SoundPlayer player = new SoundPlayer();
    // private readonly Sound winSound = new Sound("./sfx/win.mp3");
    // private readonly Sound gameOverSound = new Sound("./sfx/game-over.mp3");

    public GameRunner(IDisplay display, IFontFactory fontFactory)
    {
        this.display = display;
        this.fontFactory = fontFactory;
        p1Console = new Player1Console();
        p2Console = new Player2Console();
        this.pauseElement = new PauseElement(fontFactory);
        this.gameOverElement = new PlayableGameOverElement(fontFactory);
    }

    /// <param name="play">Who is playing, so the game-over screen only says "lose" when someone beat you.</param>
    /// <param name="title">The game's name, shown at the top of the game-over screen.</param>
    public void Run(Func<IPlayableGameElement> createGame, int? frameIntervalMs = 33, bool canPause = true, string name = "game",
        PlayStyle play = PlayStyle.Solo, string? title = null)
    {
        Console.WriteLine($"Starting {name}...");
        var playing = new RunnerState("playing", createGame(), GameState.Playing);
        var paused = new RunnerState("paused", pauseElement, GameState.Playing, pauseElement.Reset);
        var gameOver = new RunnerState("game-over", gameOverElement, GameState.Playing,
            () => gameOverElement.Begin(playing.Element, playing.Element.State, play, title));
        var exit = new RunnerState("exit", gameOverElement, GameState.Exit);
        var leaderboard = new RunnerState("leaderboard", leaderboardElement, GameState.Playing);
        
        playing
            // A finished game whose score makes its table goes to the high-score screen first.
            .AddTransition(leaderboard,
                ge => ge.State != GameOverState.None && ge is IHighScoreGame hs && Leaderboard.Qualifies(hs),
                () => leaderboardElement.Begin((IHighScoreGame)playing.Element))
            .AddTransition(gameOver, ge => ge.State != GameOverState.None)
            .AddTransition(paused, _ => canPause && p1Console.ReadButtons().IsYellowPushed());
        gameOver
            .AddTransition(playing, ge => gameOverElement.GameOverAction == GameOverAction.PlayAgain, () =>
            {
                // The finished game still reports game over, so replaying needs a new one.
                DisposeGame(playing.Element);
                playing.Element = createGame();
                WaitForButtonsReleased();
            })
            .AddTransition(exit, _ => gameOverElement.GameOverAction == GameOverAction.Exit);
        leaderboard
            .AddTransition(gameOver, _ => leaderboardElement.Done);
        paused
            .AddTransition(playing, _ => pauseElement.PauseAction == GamePauseAction.Resume, WaitForButtonsReleased)
            .AddTransition(exit, _ => pauseElement.PauseAction == GamePauseAction.Exit);
        
        Console.WriteLine($"Running {name}...");
        // Don't let the press that started the game (Green in the menu) count as a move in it.
        WaitForButtonsReleased();
        var current = playing;
        Console.WriteLine($"Running {name} with initial state, {current.Name}...");
        var timing = new FrameTiming(name);
        while (current.State != GameState.Exit)
        {
            timing.Begin();
            var lightOnPress = current.Element is not IOwnButtonLights;
            p1Console.LightButtonOnPress = lightOnPress;
            p2Console.LightButtonOnPress = lightOnPress;
            current.Element.HandleInput(p1Console);
            if (current.Element is IDuoPlayableGameElement p2GameElement)
                p2GameElement.Handle2PInput(p2Console);
            timing.Mark(FrameTiming.Input);
            current.Element.Update();
            timing.Mark(FrameTiming.Update);
            display.Clear();
            current.Element.Draw(display);
            timing.Mark(FrameTiming.Draw);
            display.Update(frameIntervalMs);
            timing.Mark(FrameTiming.Show);

            current = current.TryTransition();
            timing.Mark(FrameTiming.Transitions);
            timing.End();
        }

        Console.WriteLine($"Exiting {name}...");
        DisposeGame(playing.Element);
    }

    /// <summary>
    /// Waits (up to a second) until neither player is holding a button, so a press meant for
    /// the menu, pause or game-over screen doesn't also reach the game.
    /// </summary>
    private void WaitForButtonsReleased()
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (waited.ElapsedMilliseconds < 1000 &&
               (p1Console.ReadButtons() != Buttons.None || p2Console.ReadButtons() != Buttons.None))
        {
            Thread.Sleep(10);
        }
    }

    private void DisposeGame(IPlayableGameElement? game)
    {
        if (game is IDisposable disposable)
            disposable.Dispose();
    }

    public void Dispose()
    {
        p1Console.Dispose();
        p2Console.Dispose();
    }
}