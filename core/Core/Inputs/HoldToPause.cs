using System.Diagnostics;
using System.Drawing;
using Core.Display;

namespace Core.Inputs;

/// <summary>
/// Player one's controller in a game that uses Yellow itself (<see cref="IHoldYellowToPause"/>):
/// holding Yellow pauses, and a shorter tap is passed to the game when it's let go.
/// </summary>
public sealed class HoldToPause : IPlayerConsole
{
    public const double HoldMs = 800;
    private const double ShowAfterMs = 200, TapMs = 60, StaleMs = 500;

    private readonly PolledConsole inner;
    private readonly Func<double> clockMs;
    private bool armed, tapUnread;
    private double? downAt;
    private double tapAt = double.NegativeInfinity;

    public HoldToPause(PolledConsole inner, Func<double>? clockMs = null)
    {
        this.inner = inner;
        var stopwatch = Stopwatch.StartNew();
        this.clockMs = clockMs ?? (() => stopwatch.Elapsed.TotalMilliseconds);
    }

    /// <summary>Pass Yellow straight through, as well as timing the hold.</summary>
    public bool ActsOnPress { get; set; }

    /// <summary>Yellow has been held long enough.</summary>
    public bool ShouldPause => downAt is { } at && clockMs() - at >= HoldMs;

    /// <summary>Call when play starts or resumes: a Yellow already down has to be let go first.</summary>
    public void Reset()
    {
        armed = tapUnread = false;
        downAt = null;
        tapAt = double.NegativeInfinity;
    }

    /// <summary>Once a frame, before the game's input (some games don't read it every frame).</summary>
    public void Update()
    {
        var down = inner.Held.IsYellowPushed();
        if (!armed)
        {
            armed = !down;
            return;
        }
        if (down) downAt ??= clockMs();
        else if (downAt != null)
        {
            if (!ShouldPause) Tap();
            downAt = null;
        }
    }

    private void Tap()
    {
        tapAt = clockMs();
        tapUnread = true;
    }

    public JoystickDirection ReadJoystick() => inner.ReadJoystick();

    public Buttons ReadButtons()
    {
        var buttons = inner.ReadButtons();
        if (ActsOnPress) return buttons;
        var since = clockMs() - tapAt;
        // A tap too quick for Update to have seen: down and up again since the last read.
        if (buttons.IsYellowPushed() && armed && downAt == null && since > StaleMs && !inner.Held.IsYellowPushed())
        {
            Tap();
            since = 0;
        }
        var tap = since < TapMs || (tapUnread && since < StaleMs);
        tapUnread = false;
        return tap ? buttons | Buttons.Yellow : buttons & ~Buttons.Yellow;
    }

    public void LightButtons(bool red, bool green, bool blue, bool yellow) => inner.LightButtons(red, green, blue, yellow);

    /// <summary>A yellow line filling player one's edge of the screen while the hold builds up.</summary>
    public void Draw(IDisplay display)
    {
        if (downAt is not { } at) return;
        var held = clockMs() - at;
        if (held < ShowAfterMs) return;
        var width = (int)(display.Width * Math.Min(1, (held - ShowAfterMs) / (HoldMs - ShowAfterMs)));
        for (var x = 0; x < display.Width; x++)
            display.SetPixel(x, display.Height - 1, x < width ? Color.FromArgb(255, 205, 40) : Color.FromArgb(40, 32, 6));
    }
}
