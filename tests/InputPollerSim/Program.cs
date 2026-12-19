// Headless checks for the background controller poller, with a fake controller as slow as the
// Pi's I2C bus (6 ms a transfer).
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/InputPollerSim
using System.Diagnostics;
using Core;
using Core.Inputs;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var pad = new SlowPad();
var console = new PolledConsole(pad);
using var poller = new InputPoller();
poller.Start(console);
Thread.Sleep(100);

// Reads are instant even though the controller is slow.
var sw = Stopwatch.StartNew();
for (var i = 0; i < 100; i++) { console.ReadJoystick(); console.ReadButtons(); }
Check(sw.Elapsed.TotalMilliseconds < 5, $"100 reads of stick and buttons take {sw.Elapsed.TotalMilliseconds:0.00} ms (direct: about 1200)");

// Held input shows up.
pad.Stick = JoystickDirection.Left;
pad.Buttons = Buttons.Green;
Thread.Sleep(40);
Check(console.ReadJoystick() == JoystickDirection.Left && console.ReadButtons() == Buttons.Green, "held stick and button show up");
pad.Stick = JoystickDirection.None;
pad.Buttons = Buttons.None;
Thread.Sleep(40);
console.ReadJoystick();
console.ReadButtons();
Check(console.ReadJoystick() == JoystickDirection.None && console.ReadButtons() == Buttons.None, "and go once let go");

// A quick tap between two game reads is still seen, once.
pad.Buttons = Buttons.Red;
Thread.Sleep(25);
pad.Buttons = Buttons.None;
Thread.Sleep(40);
Check(console.Held == Buttons.None, "Held shows only what's down now");
Check(console.ReadButtons() == Buttons.Red, "a tap between reads still reaches the game");
Check(console.ReadButtons() == Buttons.None, "…just once");

// Lights: written by the poller, only when they change.
var writesBefore = pad.LightWrites;
for (var i = 0; i < 30; i++) { console.LightButtons(true, false, false, false); Thread.Sleep(3); }
Thread.Sleep(30);
Check(pad.LightWrites - writesBefore == 1 && pad.Lights == (true, false, false, false), $"30 frames asking for the same lights write them once ({pad.LightWrites - writesBefore})");
console.LightButtons(false, true, false, false);
Thread.Sleep(100);
Check(pad.Lights == (false, true, false, false), "a change is written");

// Light-on-press, for games that don't set lights themselves.
var other = new PolledConsole(pad) { LightButtonOnPress = true };
poller.Start(other);
pad.Buttons = Buttons.Blue;
Thread.Sleep(100);
Check(pad.Lights == (false, false, true, false), "light-on-press lights the held button");
pad.Buttons = Buttons.None;

// Hold-Yellow-to-pause: a tap reaches the game once, on release; a hold pauses and never reaches it.
{
    poller.Start(console);
    var hold = new HoldToPause(console);
    (int Presses, bool Paused) Play(int downMs, int upMs)
    {
        var presses = 0;
        bool paused = false, was = false;
        var t = Stopwatch.StartNew();
        pad.Buttons = Buttons.Yellow;
        while (t.ElapsedMilliseconds < downMs + upMs && !paused)
        {
            if (t.ElapsedMilliseconds >= downMs) pad.Buttons = Buttons.None;
            hold.Update();
            var y = hold.ReadButtons().IsYellowPushed();
            if (y && !was) presses++;
            was = y;
            Thread.Sleep(8);
            paused = hold.ShouldPause;
        }
        return (presses, paused);
    }
    void Settle() { pad.Buttons = Buttons.None; Thread.Sleep(80); console.Reset(); hold.Reset(); hold.Update(); }
    foreach (var ms in new[] { 30, 60, 150, 500 })
    {
        Settle();
        var r = Play(ms, 400);
        Check(r == (1, false), $"a {ms} ms Yellow tap reaches the game once and doesn't pause {r}");
    }
    Settle();
    pad.Buttons = Buttons.Yellow; Thread.Sleep(30); pad.Buttons = Buttons.None; Thread.Sleep(60);
    var slow = Play(0, 300);
    Check(slow == (1, false), $"a tap that fits inside one slow frame still counts {slow}");
    Settle();
    var h = Play(1500, 0);
    Check(h == (0, true), $"holding Yellow pauses without reaching the game {h}");
    hold.Reset();
    var again = Play(1000, 200);
    Check(again == (0, false), $"a Yellow held since before play does nothing {again}");
    Settle();
    hold.ActsOnPress = true;
    var press = Play(1500, 0);
    Check(press == (1, true), $"a game that acts on press sees it and still pauses {press}");
    pad.Buttons = Buttons.None;
}

// Stopping stops the bus traffic.
poller.Stop();
Thread.Sleep(30);
var reads = pad.Reads;
Thread.Sleep(100);
Check(pad.Reads == reads && !poller.Running, "a stopped poller leaves the bus alone");
poller.Start(console);
Thread.Sleep(50);
Check(pad.Reads > reads, "and starts again");
Console.WriteLine($"     {poller.Polls} polls");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

sealed class SlowPad : IPlayerConsole
{
    public volatile JoystickDirection Stick;
    public volatile Buttons Buttons;
    public int Reads, LightWrites;
    public (bool, bool, bool, bool) Lights;
    public JoystickDirection ReadJoystick() { Thread.Sleep(6); Interlocked.Increment(ref Reads); return Stick; }
    public Buttons ReadButtons() { Thread.Sleep(6); Interlocked.Increment(ref Reads); return Buttons; }
    public void LightButtons(bool red, bool green, bool blue, bool yellow) { Thread.Sleep(24); LightWrites++; Lights = (red, green, blue, yellow); }
}
