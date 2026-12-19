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
    private readonly HoldToPause holdToPause;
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
        holdToPause = new HoldToPause(polled1);
        this.pauseElement = new PauseElement(fontFactory);
        this.gameOverElement = new PlayableGameOverElement(fontFactory);
    }

    /// <param name="play">Who is playing, so the game-over screen only says "lose" when someone beat you.</param>
    /// <param name="title">The game's name, shown at the top of the pause and game-over screens.</param>
    /// <param name="stepsPerSecond">
    /// For a game that moves a fixed amount each Update (one that isn't <see cref="IClockTimed"/>): how many
    /// Updates a second it gets, whatever the frame rate. Its controllers are then read in the background,
    /// as for a clock-timed game, so frames don't wait on the bus and its speed no longer depends on how
    /// long the reads take. Set it to the speed the game used to run at, measured on the cabinet.
    /// </param>
    public void Run(Func<IPlayableGameElement> createGame, int? frameIntervalMs = 33, bool canPause = true, string name = "game",
        PlayStyle play = PlayStyle.Solo, string? title = null, double? stepsPerSecond = null)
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
            // Yellow pauses at once, unless the game uses Yellow itself: then it has to be held.
            .AddTransition(paused, ge => canPause && (UsesYellow(ge) && poller.Running
                ? holdToPause.ShouldPause
                : (poller.Running ? polled1.Held : p1Console.ReadButtons()).IsYellowPushed()));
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
        var stepClock = System.Diagnostics.Stopwatch.StartNew();
        var stepper = stepsPerSecond > 0 ? new FixedStep(stepsPerSecond.Value) : null;
        long steps = 0;
        var timing = new FrameTiming(name) { Extra = PollRate(() => steps) };
        while (current.State != GameState.Exit)
        {
            timing.Begin();
            // A clock-timed game, while playing, reads the controllers from the background poller.
            var fixedStep = current == playing && stepsPerSecond > 0;
            var background = current == playing && (current.Element is IClockTimed || fixedStep);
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
                holdToPause.Reset();
                if (duo) poller.Start(polled1, polled2);
                else poller.Start(polled1);
            }
            else if (!background && poller.Running) poller.Stop();

            var holding = canPause && background && UsesYellow(current.Element);
            if (holding)
            {
                holdToPause.ActsOnPress = ((IHoldYellowToPause)current.Element).YellowActsOnPress;
                holdToPause.Update();
            }
            IPlayerConsole player1 = holding ? holdToPause : background ? polled1 : p1Console;

            if (fixedStep)
            {
                // As many steps as the clock says are due (at most a few, after a stall), each with its
                // own input, so the game runs at its own pace however fast frames come. With none due,
                // the input isn't read, and the poller keeps any tap for the next step.
                var due = stepper!.Due(stepClock.Elapsed.TotalSeconds);
                stepClock.Restart();
                for (var i = 0; i < due; i++)
                {
                    steps++;
                    current.Element.HandleInput(player1);
                    if (current.Element is IDuoPlayableGameElement duoGame) duoGame.Handle2PInput(polled2);
                    current.Element.Update();
                    if (current.Element.State != GameOverState.None) break;
                }
                timing.Mark(FrameTiming.Input);
                timing.Mark(FrameTiming.Update);
            }
            else
            {
                // Not stepping (paused, game over, or a game without a step rate): the step clock
                // starts afresh, so time spent here isn't caught up in a burst afterwards.
                stepClock.Restart();
                stepper?.Reset();
                current.Element.HandleInput(player1);
                if (current.Element is IDuoPlayableGameElement p2GameElement)
                    p2GameElement.Handle2PInput(background ? polled2 : p2Console);
                timing.Mark(FrameTiming.Input);
                current.Element.Update();
                timing.Mark(FrameTiming.Update);
            }
            display.Clear();
            current.Element.Draw(display);
            if (holding) holdToPause.Draw(display);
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

    private static bool UsesYellow(IPlayableGameElement game) => game is IHoldYellowToPause;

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

    // Reports the poller's polls per second alongside the frame timing, while it's running, and a
    // fixed-step game's steps per second.
    private Func<string> PollRate(Func<long> steps)
    {
        long lastPolls = poller.Polls, lastSteps = steps();
        var since = System.Diagnostics.Stopwatch.StartNew();
        return () =>
        {
            var seconds = Math.Max(0.001, since.Elapsed.TotalSeconds);
            var polls = poller.Polls;
            var rate = (polls - lastPolls) / seconds;
            var stepRate = (steps() - lastSteps) / seconds;
            lastPolls = polls;
            lastSteps = steps();
            since.Restart();
            return (rate > 0 ? $"; controllers polled {rate:0}/s in the background" : "") +
                   (stepRate > 0 ? $"; {stepRate:0.0} steps/s" : "");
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