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
    private readonly PolledConsole polled1, polled2;
    private readonly InputPoller poller = new();
    private readonly PlayableGameOverElement gameOverElement;
    private readonly PauseElement pauseElement;
    private readonly Leaderboard leaderboardElement = new();

    /// <summary>Called when a game finishes: its name, and how long it was played.</summary>
    public event Action<string, TimeSpan>? Played;

    public GameRunner(IDisplay display, IFontFactory fontFactory)
    {
        this.display = display;
        this.fontFactory = fontFactory;
        p1Console = new Player1Console();
        p2Console = new Player2Console();
        polled1 = new PolledConsole(p1Console);
        polled2 = new PolledConsole(p2Console);
        this.pauseElement = new PauseElement(fontFactory);
        this.gameOverElement = new PlayableGameOverElement(fontFactory);
    }

    /// <param name="play">Who is playing, so the game-over screen only says "lose" when someone beat you.</param>
    /// <param name="title">The game's name, shown at the top of the pause and game-over screens.</param>
    public void Run(Func<IPlayableGameElement> createGame, int? frameIntervalMs = 33, bool canPause = true, string name = "game",
        PlayStyle play = PlayStyle.Solo, string? title = null)
    {
        Console.WriteLine($"Starting {name}...");
        var playing = new RunnerState("playing", createGame(), GameState.Playing);
        var paused = new RunnerState("paused", pauseElement, GameState.Playing, () =>
        {
            Sfx.Play(Sfx.Arcade.Pause);
            pauseElement.Begin(playing.Element, title);
        });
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
            .AddTransition(paused, _ => canPause && (poller.Running ? polled1.Held : p1Console.ReadButtons()).IsYellowPushed());
        gameOver
            .AddTransition(playing, ge => gameOverElement.GameOverAction == GameOverAction.PlayAgain, () =>
            {
                // The finished game still reports game over, so replaying needs a new one.
                DisposeGame(playing.Element);
                playing.Element = createGame();
                WaitForButtonsReleased();
                if (canPause) Sfx.Play(Sfx.Arcade.GameStart);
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
        // The menu runs here too (it can't pause); only real games get the start jingle.
        if (canPause) Sfx.Play(Sfx.Arcade.GameStart);
        var started = System.Diagnostics.Stopwatch.StartNew();
        var timing = new FrameTiming(name) { Extra = PollRate() };
        while (current.State != GameState.Exit)
        {
            timing.Begin();
            // A clock-timed game, while playing, reads the controllers from the background poller.
            var background = current == playing && current.Element is IClockTimed;
            var lightOnPress = current.Element is not IOwnButtonLights;
            // While polling, only the poller writes lights: the real consoles mustn't light on their reads too.
            p1Console.LightButtonOnPress = lightOnPress && !background;
            p2Console.LightButtonOnPress = lightOnPress && !background;
            polled1.LightButtonOnPress = lightOnPress;
            polled2.LightButtonOnPress = lightOnPress;
            var duo = current.Element is IDuoPlayableGameElement;
            if (background && !poller.Running)
            {
                polled1.Reset();
                polled2.Reset();
                if (duo) poller.Start(polled1, polled2);
                else poller.Start(polled1);
            }
            else if (!background && poller.Running) poller.Stop();

            current.Element.HandleInput(background ? polled1 : p1Console);
            if (current.Element is IDuoPlayableGameElement p2GameElement)
                p2GameElement.Handle2PInput(background ? polled2 : p2Console);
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

        poller.Stop();
        Console.WriteLine($"Exiting {name}... (played {started.Elapsed.TotalSeconds:0}s)");
        Played?.Invoke(name, started.Elapsed);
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

    // Reports the poller's polls per second alongside the frame timing, while it's running.
    private Func<string> PollRate()
    {
        long lastPolls = poller.Polls;
        var since = System.Diagnostics.Stopwatch.StartNew();
        return () =>
        {
            var polls = poller.Polls;
            var rate = (polls - lastPolls) / Math.Max(0.001, since.Elapsed.TotalSeconds);
            lastPolls = polls;
            since.Restart();
            return rate > 0 ? $"; controllers polled {rate:0}/s in the background" : "";
        };
    }

    private void DisposeGame(IPlayableGameElement? game)
    {
        if (game is IDisposable disposable)
            disposable.Dispose();
    }

    public void Dispose()
    {
        poller.Dispose();
        p1Console.Dispose();
        p2Console.Dispose();
    }
}