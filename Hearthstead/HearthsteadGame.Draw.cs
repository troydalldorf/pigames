using Core.Display;
using Hearthstead.Bits;

namespace Hearthstead;

public partial class HearthsteadGame
{
    private static readonly Rgb Ember = new(255, 170, 80), Grey = new(168, 178, 184), Crown = new(255, 215, 90);

    /// <summary>Mean brightness each view is kept to: the cabinet's supply sags on brighter frames.</summary>
    private const double MaxBrightness = .21;

    private readonly Renderer renderer = new();
    private readonly Canvas full = new(64);
    private readonly Canvas[] halves = { new(32), new(32) };

    /// <summary>The last frame drawn for a seat (the sim measures its brightness).</summary>
    public Canvas SeatCanvas(int seat) => Humans == 1 ? full : halves[seat];

    public void Draw(IDisplay display)
    {
        (Round ?? backdrop)!.World.Relight();
        if (Humans == 1)
        {
            DrawSeat(full, 0);
            full.Cap(MaxBrightness);
            full.CopyTo(display, 0, false);
            return;
        }
        for (var seat = 0; seat < 2; seat++)
        {
            DrawSeat(halves[seat], seat);
            halves[seat].Cap(MaxBrightness);
            halves[seat].CopyTo(display, seat == 0 ? 32 : 0, seat == 1);
        }
    }

    private void DrawSeat(Canvas c, int seat)
    {
        var blink = tick / 20 % 3 != 0;
        if (Phase == HearthsteadPhase.Title)
        {
            renderer.Scene(backdrop!, backdrop!.Players[0], c, false);
            c.Shade(.4f);
            if (c.H < 64)
            {
                c.Centered("HEARTHSTEAD", 2, Ember, 1);
                c.Centered(Choices[Choice].Name, 13, Round.White);
                if (blink)
                {
                    c.Text("<", 1, 13, Crown);
                    c.Text(">", -1, 13, Crown);
                    c.Centered("GREEN", 24, Round.Good);
                }
                return;
            }
            c.Centered("HEARTHSTEAD", 4, Ember, 1);
            for (var i = 0; i < Choices.Length; i++)
            {
                var y = 18 + i * 10;
                if (i == Choice)
                    for (var j = -2; j < 7; j++)
                    for (var x = 3; x < 61; x++) c.Put(x, y + j, new Rgb(24, 90, 52));
                c.Centered(Choices[i].Name, y, i == Choice ? new Rgb(255, 255, 255) : Grey, 1);
            }
            if (blink) c.Centered("GREEN", 58, Round.Good, 1);
            return;
        }
        var r = Round!;
        renderer.Seat(r, r.Players[seat], c);
        if (Phase == HearthsteadPhase.Playing) return;
        c.Shade(.35f);
        var lines = new List<(string, Rgb)>();
        if (Phase == HearthsteadPhase.Crown)
        {
            var w = Crowns[0] == Crowns[1] ? -1 : Crowns[0] > Crowns[1] ? 0 : 1;
            lines.Add((w < 0 ? "CROWN SHARED" : "CROWN GOES TO", Crown));
            if (w >= 0) lines.Add((Name(w, seat), Round.Colors[w]));
            lines.Add(($"{Crowns[0]} - {Crowns[1]}", Round.White));
        }
        else
        {
            if (r.Kind == GameKind.NightRaid) lines.Add(r.Held ? ("HEARTH HELD!", Crown) : ("FIRE IS OUT", Round.Bad));
            else lines.Add(r.Winner < 0 ? ("DRAW", Round.White) : (Name(r.Winner, seat) + (r.Winner == seat ? " WIN!" : " WINS"), Round.Colors[r.Winner]));
            lines.AddRange(r.Result.Take(c.H < 64 ? 2 : 3).Select(s => (s, Round.White)));
            if (Mixing) lines.Add(($"CROWNS {Crowns[0]} - {Crowns[1]}", Crown));
        }
        if (blink && phaseTicks > 60 && lines.Count < 4) lines.Add(("GREEN", Round.Good));
        else if (lines.Count < 4) lines.Add(("", Round.White));
        c.Card(lines.ToArray());
    }

    private string Name(int winner, int seat) => winner == seat ? "YOU" : Humans == 1 ? "CPU" : winner == 0 ? "ORANGE" : "CYAN";
}
