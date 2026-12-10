using Core;
using Core.Scores;
using MetroRush;

var storage = Directory.CreateTempSubdirectory("metro-rush-sim-");
Environment.SetEnvironmentVariable("PIGAMES_DATA", storage.FullName);
try
{
    Check(OpeningRun(jump: true, slide: true, late: true) == 451 / 6 + 45 + 150 + 40,
        "The tutorial pays three normal coins, two full stunt trails and a near miss.");
    Check(OpeningRun(true, true, true) - OpeningRun(true, true, false) == 40,
        "An early lane change is safe and a late lane change earns 40 extra.");
    Check(OpeningRun(true, false, true) < OpeningRun(true, true, true),
        "Standing up under the first gate costs points.");
    Check(OpeningRun(false, true, true) < OpeningRun(true, true, true),
        "Running into the first barrier costs points.");

    var pilot = new Pilot();
    // Choose a whole route through each encounter and drive it with real stick edges.
    // Every marked stunt should yield all three coins, even at the fastest station.
    var rows = Course.Marks.Where(m => m.Token != Token.None)
        .GroupBy(m => (m.Lane, m.Token))
        .SelectMany(g => g.Chunk(3).Select(trail => trail[1]))
        .GroupBy(m => m.Tick).OrderBy(g => g.Key);
    var controls = new Dictionary<int, JoystickDirection>();
    int currentLane = 0, reward = 0;
    foreach (var row in rows)
    {
        var choice = row.OrderByDescending(m => m.Token != Token.Low)
            .ThenBy(m => Math.Abs(currentLane - m.Lane)).First();
        int moveAt = row.Key - 37;
        while (currentLane != choice.Lane)
        {
            int step = Math.Sign(choice.Lane - currentLane);
            controls.Add(moveAt, step > 0 ? JoystickDirection.Right : JoystickDirection.Left);
            currentLane += step;
            moveAt += 9;
        }
        if (choice.Token != Token.Low)
            controls.Add(row.Key - 19, choice.Token == Token.High ? JoystickDirection.Up : JoystickDirection.Down);
        reward += choice.Token == Token.Low ? 45 : 75;
    }
    pilot.Start();
    for (int tick = 1; tick <= Course.Duration; tick++)
        pilot.Frame(controls.GetValueOrDefault(tick));
    int expected = Course.Duration / 6 + reward;
    Check(pilot.Game.FinalScore == expected, $"Clean 60-second route earns exactly {expected}.");
    pilot.Frame(green: true);
    Check(pilot.Game.FinalScore == 0 && HighScoreTable.Load(pilot.Game.HighScoreKey).Entries[0].Score == expected,
        "One green press restarts and saves the previous best.");
    for (int i = 0; i < Course.Duration + 300; i++) pilot.Frame();
    Check(pilot.Game.State == GameOverState.ScoreComplete, "Waiting on the result hands off to the cabinet leaderboard.");
    Console.WriteLine("Metro Rush simulation passed.");
}
finally { storage.Delete(true); }

static int OpeningRun(bool jump, bool slide, bool late)
{
    var pilot = new Pilot();
    pilot.Start();
    for (int i = 1; i <= 451; i++)
    {
        var stick = JoystickDirection.None;
        if (jump && i == 207) stick = JoystickDirection.Up;
        if (slide && i == 319) stick = JoystickDirection.Down;
        // Go left so the exit lane contains no coins and both dodge scores are comparable.
        if (i == (late ? 443 : 425)) stick = JoystickDirection.Left;
        pilot.Frame(stick);
    }
    return pilot.Game.FinalScore;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    Console.WriteLine(message);
}

internal class Pilot : IPlayerConsole
{
    private double now;
    private Buttons buttons;
    private JoystickDirection stick;
    public MetroRushGame Game { get; }
    public Pilot() => Game = new MetroRushGame(false, () => now);
    public void Start() => Frame(green: true);
    public void Frame(JoystickDirection direction = JoystickDirection.None, bool green = false)
    {
        stick = direction;
        buttons = green ? Buttons.Green : Buttons.None;
        Game.HandleInput(this);
        now += 1000.000001 / 60;
        Game.Update();
    }
    public JoystickDirection ReadJoystick() => stick;
    public Buttons ReadButtons() => buttons;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { }
}
