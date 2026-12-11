using Core.Sounds;

namespace TicTacToe;

/// <summary>Tic Tac Toe's own sound: a pen tapping the paper as a mark lands.</summary>
internal static class TicTacToeSounds
{
    public static readonly Sound Mark =
        Sound.Tone(Wave.Triangle, 900, 400, 0.05, 0.28f, 0.002, 2)
            .With(Sound.Noise(0.03, 7000, 2500, 0.1f)).Named("tictactoe mark");
}
