using System.Drawing;
using Core.Cards;
using Core.Display;
using Core.Effects;

namespace Poker;

/// <summary>
/// A card on the table: it eases towards where it belongs, turns over at a set step, and can be
/// lifted, dimmed or glinted. Steps come from the game's clock.
/// </summary>
public sealed class TableCard
{
    public const int FlipSteps = 6;

    public PlayingCard Card;
    public float X, Y;
    public float TargetX, TargetY;
    public int FlipAt = -1;         // Starts turning face up at this step; -1 stays face down.
    public int HideAt = -1;         // Starts turning face down again (video poker's discards).
    public int GlintAt = -1;
    public float Dim = 1;
    public int Lift;

    public TableCard(PlayingCard card, float x, float y)
    {
        Card = card;
        X = TargetX = x;
        Y = TargetY = y;
    }

    public bool FaceUp(int step) => FlipAt >= 0 && step >= FlipAt + FlipSteps / 2 && !(HideAt >= 0 && step >= HideAt + FlipSteps / 2);

    public void Move(float x, float y)
    {
        TargetX = x;
        TargetY = y;
    }

    public void Update()
    {
        X += (TargetX - X) * 0.32f;
        Y += (TargetY - Y) * 0.32f;
        if (Math.Abs(TargetX - X) < 0.3f) X = TargetX;
        if (Math.Abs(TargetY - Y) < 0.3f) Y = TargetY;
    }

    public bool Settled => X == TargetX && Y == TargetY;

    public void Draw(IDisplay d, int step)
    {
        int x = (int)MathF.Round(X), y = (int)MathF.Round(Y) - Lift;
        if (HideAt >= 0 && step >= HideAt && step < HideAt + FlipSteps)
        {
            CardArt.DrawFlip(d, x, y, Card, 1 - (step - HideAt) / (float)FlipSteps, Dim);
            return;
        }
        if (FlipAt >= 0 && step >= FlipAt && step < FlipAt + FlipSteps && !(HideAt >= 0 && step >= HideAt))
        {
            CardArt.DrawFlip(d, x, y, Card, (step - FlipAt) / (float)FlipSteps, Dim);
            return;
        }
        var glint = GlintAt >= 0 && step >= GlintAt && step - GlintAt < 22 ? step - GlintAt : -1;
        CardArt.Draw(d, x, y, Card, faceUp: FaceUp(step), dim: Dim, glint: glint);
    }
}

public static class PokerStyle
{
    public static readonly Color Gold = Color.FromArgb(255, 210, 63);
    public static readonly Color Ink = Color.FromArgb(225, 225, 230);
    public static readonly Color Muted = Color.FromArgb(120, 130, 140);
    public static readonly Color GreenText = Color.FromArgb(90, 255, 120);
    public static readonly Color RedText = Color.FromArgb(255, 90, 80);

    /// <summary>Button colours, for legends: green, red, blue, yellow.</summary>
    public static readonly Color[] Buttons =
    {
        Color.FromArgb(60, 230, 90), Color.FromArgb(255, 60, 50), Color.FromArgb(70, 140, 255), Color.FromArgb(255, 210, 40),
    };

    /// <summary>Baize with a faint weave, in the given colours.</summary>
    public static void DrawFelt(IDisplay d, Color felt, Color weave)
    {
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            d.SetPixel(x, y, (x * 3 + y * 5) % 7 == 0 ? weave : felt);
    }

    public static Color Pulse(Color c, int step, int period = 10) => step / period % 2 == 0 ? c : ColorFx.Dim(c, 0.6f);
}
