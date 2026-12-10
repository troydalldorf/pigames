using System.Drawing;

namespace BomberMan.Bits;

internal sealed record Bomb(Point Cell, Player Owner, int Range, int GoesOff);
