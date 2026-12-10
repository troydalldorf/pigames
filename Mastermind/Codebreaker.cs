using Core;
using MastermindGame.Bits;

namespace Mastermind;

internal sealed partial class Codebreaker
{
    private const int Attempts = 10;
    private const int Pegs = Code.Length;
    private readonly List<Guess> history = new(Attempts);
    private Guess draft = new();
    private int cursor;
    private bool help;
    private bool fillPrompt;
    private Buttons lastButtons;
    private JoystickDirection heldDirection;
    private long repeatAt;
    private long submittedAt;

    public bool Solved => history.Count > 0 && history[^1].CorrectColorAndPosition == Pegs;
    public bool Full => history.Count == Attempts;

    public void ReadInput(IPlayerConsole pad, Code secret, bool reveal)
    {
        var buttons = pad.ReadButtons();
        var pressed = buttons & ~lastButtons;
        lastButtons = buttons;
        var stick = pad.ReadJoystick();
        if (reveal || Full || Solved)
        {
            pad.LightButtons(false, false, false, false);
            return;
        }

        if (pressed.IsBluePushed())
        {
            help = !help;
            heldDirection = stick;
            repeatAt = Environment.TickCount64 + 350;
        }
        else if (!help)
        {
            Move(stick);
            if (pressed.IsRedPushed())
            {
                draft[cursor] = null;
                fillPrompt = false;
            }
            else if (pressed.IsGreenPushed()) Submit(secret);
        }

        var editing = !help && !Full && !Solved;
        pad.LightButtons(editing && draft[cursor] != null, editing && !draft.AnyNull(), !Full && !Solved, false);
    }

    private void Move(JoystickDirection direction)
    {
        // A diagonal belongs to one axis, so the peg being edited never shifts underneath a color change.
        if (direction.IsLeft()) direction = JoystickDirection.Left;
        else if (direction.IsRight()) direction = JoystickDirection.Right;

        var now = Environment.TickCount64;
        if (direction == JoystickDirection.None)
        {
            heldDirection = direction;
            return;
        }
        if (direction == heldDirection && now < repeatAt) return;
        repeatAt = now + (direction == heldDirection ? 160 : 350);
        heldDirection = direction;
        fillPrompt = false;

        switch (direction)
        {
            case JoystickDirection.Left: cursor = (cursor + Pegs - 1) % Pegs; break;
            case JoystickDirection.Right: cursor = (cursor + 1) % Pegs; break;
            case JoystickDirection.Up: draft.NextValue(cursor); break;
            case JoystickDirection.Down: draft.PrevValue(cursor); break;
        }
    }

    private void Submit(Code secret)
    {
        for (int i = 0; i < Pegs; i++)
        {
            if (draft[i] != null) continue;
            cursor = i;
            fillPrompt = true;
            return;
        }

        draft.CheckGuess(secret);
        history.Add(draft);
        submittedAt = Environment.TickCount64;
        draft = new Guess();
        for (int i = 0; i < Pegs; i++) draft[i] = history[^1][i];
        fillPrompt = false;
    }
}
