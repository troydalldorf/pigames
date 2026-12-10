namespace Threadlight.Bits;

/// <summary>
/// Something that walks the halls a pixel at a time along the line through the cell centres (4x+2, 4y+2).
/// Turns happen at centres. Holding a direction that's blocked keeps you going the way you were, so you can hold
/// the next turn early; at a bend with only one way on, it's taken for you.
/// </summary>
public sealed class Mover
{
    public int X, Y, Cur = -1;
    public float Acc;

    public bool AtNode => (X & 3) == 2 && (Y & 3) == 2;

    public int Cell(Labyrinth l) => Math.Clamp(Y >> 2, 0, l.H - 1) * l.W + Math.Clamp(X >> 2, 0, l.W - 1);

    public void Place(Labyrinth l, int c)
    {
        X = l.X(c) * 4 + 2;
        Y = l.Y(c) * 4 + 2;
        Cur = -1;
        Acc = 0;
    }

    /// <summary>Moves one pixel towards <paramref name="want"/> (0 up, 1 right, 2 down, 3 left, -1 none). False if it stayed put.</summary>
    public bool Step(Labyrinth l, int want)
    {
        var d = -1;
        if (AtNode)
        {
            var c = Cell(l);
            if (want >= 0 && l.Opens(c, want)) d = want;
            else if (want >= 0 && Cur >= 0)
            {
                if (l.Opens(c, Cur) && want != ((Cur + 2) & 3)) d = Cur;
                else
                {
                    int back = (Cur + 2) & 3, only = -1, n = 0;
                    for (var k = 0; k < 4; k++)
                        if (k != back && l.Opens(c, k))
                        {
                            only = k;
                            n++;
                        }
                    if (n == 1) d = only;
                }
            }
        }
        else if (want >= 0) d = (want & 1) == (Cur & 1) ? want : Cur;
        if (d < 0) return false;
        X += Labyrinth.DX[d];
        Y += Labyrinth.DY[d];
        Cur = d;
        return true;
    }
}
