using BomberMan;
using Core;
using Core.Sounds;
using static Core.JoystickDirection;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    Console.WriteLine(message);
}

// Script only joystick and button reads, the same entry points as the cabinet.
var c = new Cabinet();
c.Frames(80);
Check(c.P1.Ready && c.P2.Ready, "Both bomb lamps light at the opening bell");
c.Frames(1, Right);
c.P1.Green = true;
c.Frames(4, Left);  // Plant at (1,6), take cover at (0,5).
c.Frames(4, Up);
c.Frames(30);
Check(!c.P1.Ready && c.P2.Ready, "A planted bomb spends its owner's stock");
c.Milliseconds += 30_000;
c.Frames(1);
Check(!c.P1.Ready, "Pausing the cabinet preserves the fuse");
c.Frames(48);
Check(Audio.PlayCount("place") > 0 && Audio.PlayCount("explosion") + Audio.PlayCount("big explosion") > 0, "Planting and blasting make sounds");
Check(c.P1.Ready, "Shelter around the corner survives and held Green does not replant");
c.P1.Green = false;
c.Frames(4, Down);
c.Frames(12, Right); // Reach (3,6) through the crate opened by the first blast.
c.Frames(4, Left);
c.P1.Green = true;
c.Frames(4, Left);   // First bomb at (2,6).
Check(c.P1.Ready, "The extra-bomb pickup lets a second bomb arm");
c.P1.Green = false;
c.Frames(4, Left);   // Back to (0,6).
c.Frames(15);
c.P1.Green = true;
c.Frames(4, Up);     // Bomb at (0,6). (0,5) is safe from the first bomb alone.
c.Frames(38);
Check(!c.P2.Ready, "The second bomb chains early around the corner and ends the round");
c.P1.Green = false;
c.Frames(110);
Check(c.P1.Ready && c.P2.Ready, "The next round restores both players");
c.P1.Green = true;
c.Frames(140);
Check(c.Game.State == GameOverState.Player2Wins, "Winning two rounds ends the match");

var mirror = new Cabinet();
mirror.Frames(80);
mirror.P1.Green = mirror.P2.Green = true;
mirror.Frames(8, Right, Right);
mirror.Frames(4, Up, Up);
mirror.Frames(80);
Check(mirror.P1.Ready && mirror.P2.Ready, "Both seats can use the same physical escape inputs");

var ties = new Cabinet();
for (var i = 0; i < 3; i++)
{
    ties.Frames(i == 0 ? 80 : 38);
    ties.P1.Green = ties.P2.Green = true;
    ties.Frames(1);
    ties.P1.Green = ties.P2.Green = false;
    ties.Frames(128);
}
Check(ties.Game.State == GameOverState.Draw, "Simultaneous knockouts across separate blasts score as draws");

var idle = new Cabinet();
idle.Frames(5000);
Check(idle.Game.State == GameOverState.Draw, "Sudden death resolves an idle duel");
for (var seed = 0; seed < 6; seed++)
{
    var solo = new Cabinet(true, seed);
    int frames = 0;
    while (solo.Game.State == GameOverState.None && frames < 5000)
    {
        solo.Frames(1);
        frames++;
    }
    Check(solo.Game.State == GameOverState.Player2Wins && frames < 2700,
        $"CPU clears cover and beats an idle opponent on seed {seed} in {frames} frames");
}

sealed class Pad : IPlayerConsole
{
    public bool Green, Ready;
    public JoystickDirection Stick;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Green ? Buttons.Green : Buttons.None;
    public void LightButtons(bool red, bool green, bool blue, bool yellow) => Ready = green;
}

sealed class Cabinet
{
    public double Milliseconds;
    public readonly Pad P1 = new(), P2 = new();
    public readonly BombermanGame Game;
    public Cabinet(bool solo = false, int seed = 1) => Game = new(solo, () => Milliseconds, new Random(seed));

    public void Frames(int count, JoystickDirection first = None, JoystickDirection second = None)
    {
        P1.Stick = first;
        P2.Stick = second;
        for (var i = 0; i < count; i++)
        {
            Game.HandleInput(P1);
            Game.Handle2PInput(P2);
            Milliseconds += 1000.0 / 30;
            Game.Update();
        }
    }
}
