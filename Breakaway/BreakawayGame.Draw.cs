using Breakaway.Bits;
using Core.Display;

namespace Breakaway;

public partial class BreakawayGame
{
    private readonly Renderer renderer = new();
    private readonly Frame full = new(64);
    private readonly Frame[] halves = { new(32), new(32) };

    private static readonly double[] Gold = { 255, 215, 60 }, White = { 235, 235, 245 }, Grey = { 150, 146, 160 }, Mint = { 80, 255, 140 };
    private static readonly double[] Pink = { 255, 70, 160 }, Cyan = { 60, 210, 255 };

    /// <summary>The last frame drawn for a seat (the sim measures its brightness).</summary>
    public Frame SeatFrame(int seat) => Players == 1 ? full : halves[seat];

    public void Draw(IDisplay display)
    {
        if (Players == 1)
        {
            DrawSeat(full, 0);
            full.CopyTo(display, 0, false);
            return;
        }
        DrawSeat(halves[1], 1);
        halves[1].CopyTo(display, 0, true);
        DrawSeat(halves[0], 0);
        halves[0].CopyTo(display, 32, false);
    }

    private void DrawSeat(Frame f, int seat)
    {
        var big = f.H > 40;
        var blink = tick / 20 % 2 == 0;
        switch (Phase)
        {
            case BreakawayPhase.Title:
            {
                if (preview != null) renderer.Render(preview, seat, f, false);
                f.Shade(0.35);
                var name = Track.Names[track];
                if (big)
                {
                    f.Centered("BREAKAWAY", 3, Pink, 1);
                    f.Centered("SKY HIGHWAY", 10, Cyan);
                    f.Centered(name, 21, White);
                    if (blink)
                    {
                        f.Text("<", 1, 21, Gold);
                        f.Text(">", 60, 21, Gold);
                    }
                    f.Centered("1P VS 5 CARS", 30, Grey);
                    f.Centered("RED DRIFT", 38, Grey);
                    f.Centered("YELLOW NITRO", 44, Grey);
                    f.Centered("BLUE POWER", 50, Grey);
                    if (blink) f.Centered("GREEN TO RACE", 58, Mint);
                    return;
                }
                f.Centered("BREAKAWAY 2P", 2, Pink);
                f.Centered(name, 11, White);
                if (blink)
                {
                    f.Text("<", 1, 11, Gold);
                    f.Text(">", 60, 11, Gold);
                    f.Centered("GREEN TO RACE", 22, Mint);
                }
                return;
            }
            case BreakawayPhase.Racing:
                renderer.Render(Race!, seat, f);
                return;
            default:
                renderer.Render(Race!, seat, f, false);
                f.Shade(0.25);
                if (big) DrawResults(f);
                else DrawVersusResults(f, seat);
                if (phaseTicks >= ResultsMinTicks && blink) f.Centered("GREEN", f.H - 6, Mint);
                return;
        }
    }

    private static string Time(double s)
    {
        if (s <= 0) return "-:--.-";
        var tenths = (int)Math.Round(s * 10);
        return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
    }

    private void DrawResults(Frame f)
    {
        var me = Race!.Cars[0];
        var place = PlaceOf(me);
        f.Centered(place == 1 ? "YOU WIN!" : Renderer.ORD[place - 1] + " PLACE", 1, place == 1 ? Gold : White);
        for (var i = 0; i < results.Count; i++)
        {
            var c = results[i];
            var y = 8 + i * 7;
            var mine = c == me;
            if (mine) f.ShadeRows(y - 1, y + 6, 2.2);
            var col = mine ? White : Grey;
            f.Text((i + 1).ToString(), 1, y, i == 0 ? Gold : col);
            for (var yy = 1; yy < 4; yy++)
            for (var xx = 0; xx < 2; xx++) f.Put(6 + xx, y + yy, c.Color);
            f.Text(mine ? "YOU" : c.Kind.Name, 10, y, col);
            var t = c.Finished ? Time(c.FinishT) : "--";
            f.Text(t, 63 - Frame.TextW(t), y, col);
        }
        f.Centered("SCORE " + finalScore, 51, Gold);
    }

    private void DrawVersusResults(Frame f, int seat)
    {
        var race = Race!;
        var me = race.Cars[seat];
        var other = race.Cars[1 - seat];
        int a = PlaceOf(me), b = PlaceOf(other);
        f.Centered(a < b ? "YOU WIN!" : "RIVAL WINS", 2, a < b ? Gold : White);
        f.Text("YOU   " + Renderer.ORD[a - 1], 6, 10, a == 1 ? Gold : White);
        f.Text("RIVAL " + Renderer.ORD[b - 1], 6, 17, Grey);
    }
}
