using System.Drawing;
using Core;
using Core.Effects;
using Core.Sounds;

namespace ConnectFour;

public partial class ConnectFourGame : IDuoPlayableGameElement, IOwnButtonLights
{
    private enum Phase { Aim, Drop, Bounce, Result }
    private const int CellSize = 8, BoardTop = 9, BoardLeft = 4;
    private const int ResultFrames = 75;
    private readonly Board board = new();
    private readonly List<Point[]> winningLines = new();
    private readonly Particles sparks = new(0.12f, 48);
    private readonly bool solo;
    private readonly bool[] greenHeld = new bool[2];
    private readonly bool?[] greenLight = new bool?[2];
    private Disc turn = Disc.Red;
    private Phase phase;
    private int column = Board.Columns / 2;
    private int heldDirection, nextRepeat, frame, phaseFrame, blockedUntil;
    private int threats, cpuColumn;
    private int discY, speed;
    private Point lastDrop;
    private GameOverState result;

    public ConnectFourGame() : this(false) { }
    public ConnectFourGame(bool solo) => this.solo = solo;
    public GameOverState State { get; private set; }

    public void HandleInput(IPlayerConsole console) => ReadSeat(console, Disc.Red);
    public void Handle2PInput(IPlayerConsole console) => ReadSeat(console, Disc.Blue);

    private void ReadSeat(IPlayerConsole console, Disc seat)
    {
        int index = (int)seat - 1;
        bool human = seat == Disc.Red || !solo;
        bool aiming = human && seat == turn && phase == Phase.Aim;
        if (human)
        {
            bool green = console.ReadButtons().IsGreenPushed();
            bool pressed = green && !greenHeld[index];
            greenHeld[index] = green;
            if (aiming)
            {
                var stick = console.ReadJoystick();
                int direction = (stick.IsRight() ? 1 : 0) - (stick.IsLeft() ? 1 : 0);
                MoveCursor(seat == Disc.Red ? direction : -direction);
                if (pressed) StartDrop();
            }
        }

        bool light = aiming && phase == Phase.Aim && board.LandingRow(column) >= 0;
        if (greenLight[index] != light || frame % 30 == 0)
        {
            console.LightButtons(false, light, false, false);
            greenLight[index] = light;
        }
    }

    private void MoveCursor(int direction)
    {
        if (direction != 0 && (direction != heldDirection || frame >= nextRepeat))
        {
            var before = column;
            column = Math.Clamp(column + direction, 0, Board.Columns - 1);
            if (column != before) Sfx.Play(Sfx.Tick);
            nextRepeat = frame + (direction == heldDirection ? 3 : 8);
            blockedUntil = 0;
        }
        heldDirection = direction;
    }

    private void StartDrop()
    {
        int row = board.LandingRow(column);
        if (row < 0)
        {
            blockedUntil = frame + 15;
            Sfx.Play(Sfx.Error);
            return;
        }
        lastDrop = new Point(column, row);
        discY = 0;
        speed = 0;
        phase = Phase.Drop;
        phaseFrame = 0;
        Sfx.Play(ConnectFourSounds.Drop, pitch: 1 - 0.04f * row);
    }

    public void Update()
    {
        frame++;
        phaseFrame++;
        sparks.Update();
        switch (phase)
        {
            case Phase.Aim when solo && turn == Disc.Blue:
                if (phaseFrame == 6) cpuColumn = Computer.ChooseColumn(board);
                if (phaseFrame >= 9 && phaseFrame % 3 == 0)
                {
                    if (column == cpuColumn) StartDrop();
                    else column += Math.Sign(cpuColumn - column);
                }
                break;
            case Phase.Drop:
                int floor = BoardTop + lastDrop.Y * CellSize;
                discY = Math.Min(floor, discY + ++speed);
                if (discY == floor)
                {
                    board.Drop(column, turn);
                    int x = BoardLeft + column * CellSize + 3;
                    sparks.Add(x - 2, floor + 5, -0.8f, -0.9f, Ink(turn), 6);
                    sparks.Add(x + 3, floor + 5, 0.8f, -0.9f, Ink(turn), 6);
                    Sfx.Play(ConnectFourSounds.Thunk);
                    phase = Phase.Bounce;
                    phaseFrame = 0;
                }
                break;
            case Phase.Bounce when phaseFrame >= 4:
                FinishDrop();
                break;
            case Phase.Result:
                if (phaseFrame >= ResultFrames) State = result;
                break;
        }
    }

    private void FinishDrop()
    {
        phaseFrame = 0;
        if (board.CompletesFour(lastDrop, turn, winningLines))
            result = turn == Disc.Red ? GameOverState.Player1Wins : GameOverState.Player2Wins;
        else if (board.Moves == Board.Rows * Board.Columns)
            result = GameOverState.Draw;

        if (result != GameOverState.None)
        {
            phase = Phase.Result;
            foreach (var cell in winningLines.SelectMany(line => line).Distinct())
                sparks.Burst(BoardLeft + cell.X * CellSize + 2, BoardTop + cell.Y * CellSize, 3, 2, Gold, 3);
            return;
        }

        threats = board.WinningDrops(turn);
        turn = Board.Rival(turn);
        heldDirection = 0;
        blockedUntil = 0;
        phase = Phase.Aim;
    }
}
