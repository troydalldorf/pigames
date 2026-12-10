using Core.Display;
using Core.Fonts;
using Kartwheel.Bits;

namespace Kartwheel;

public partial class KartwheelGame
{
    private readonly Canvas full = new(64);
    private readonly Canvas[] halves = { new(32), new(32) };

    public void Draw(IDisplay display)
    {
        if (!TwoSeats)
        {
            DrawSeat(full, ViewSpec.Full, 0);
            full.CopyTo(display, 0, false);
            return;
        }
        DrawSeat(halves[1], ViewSpec.Half, 1);
        halves[1].CopyTo(display, 0, true);
        DrawSeat(halves[0], ViewSpec.Half, 0);
        halves[0].CopyTo(display, 32, false);
    }

    private void DrawSeat(Canvas c, ViewSpec v, int seat)
    {
        switch (Phase)
        {
            case KartPhase.Select:
                if (preview != null) FloorView.Draw(c, v, preview, preview.Karts[Math.Min(3, preview.Karts.Count - 1)], tick);
                else c.Clear();
                c.Shade(0, 0, 64, v.Height, .35f);
                DrawSelect(c, v);
                break;
            case KartPhase.Racing:
            {
                var k = KartOf(seat)!;
                FloorView.Draw(c, v, Race!, Watching(k), tick);
                DrawHud(c, v, Race!, k);
                break;
            }
            default:
            {
                var k = KartOf(seat)!;
                FloorView.Draw(c, v, Race!, k, tick);
                c.Shade(0, 0, 64, v.Height, .25f);
                if (Phase == KartPhase.Final) DrawFinal(c, v, seat);
                else DrawResults(c, v, seat);
                if (phaseTicks >= ResultsMinTicks && tick / 20 % 2 == 0) TinyFont.DrawCentered(c, 32, v.Height - 6, ToColor(Bits.Pal.Mint), "GREEN");
                break;
            }
        }
    }

    /// <summary>Out of the battle: watch whoever is still lit, leader first.</summary>
    private Kart Watching(Kart k) => !k.Out ? k : Race!.Karts.Where(o => !o.Out).OrderBy(o => o.Rank).FirstOrDefault() ?? k;

    private static System.Drawing.Color ToColor(int rgb) => System.Drawing.Color.FromArgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

    private static void Text(Canvas c, int x, int y, int rgb, string s, int scale = 1)
    {
        TinyFont.Draw(c, x + 1, y + 1, ToColor(Bits.Pal.Shadow), s, scale);
        TinyFont.Draw(c, x, y, ToColor(rgb), s, scale);
    }

    private static void Centered(Canvas c, int y, int rgb, string s, int scale = 1) => Text(c, 32 - TinyFont.Width(s, scale) / 2, y, rgb, s, scale);

    private static string Suffix(int n) => n == 1 ? "ST" : n == 2 ? "ND" : n == 3 ? "RD" : "TH";

    // ---------- Mode screens ----------

    private void DrawSelect(Canvas c, ViewSpec v)
    {
        var name = SelectedName;
        var blink = tick / 20 % 2 == 0;
        var arrows = mode != KartwheelMode.Battle;
        if (v.Big)
        {
            Centered(c, 2, Bits.Pal.Orange, "KARTWHEEL");
            Centered(c, 10, Bits.Pal.Gold, mode switch
            {
                KartwheelMode.GrandPrix => "GRAND PRIX",
                KartwheelMode.TimeTrial => "TIME TRIAL",
                _ => "",
            });
            Centered(c, 19, Bits.Pal.White, name);
            if (arrows && blink)
            {
                Text(c, 0, 19, Bits.Pal.Gold, "<");
                Text(c, 61, 19, Bits.Pal.Gold, ">");
            }
            if (mode == KartwheelMode.GrandPrix)
            {
                var cupTracks = cup == 0 ? Track.EmberCup : Track.StormCup;
                for (var i = 0; i < 4; i++) Centered(c, 27 + i * 6, Bits.Pal.Grey, cupTracks[i].Name);
                Centered(c, 51, Bits.Pal.Cyan, "^ " + SpeedNames[speed] + " v");
            }
            else
            {
                var best = Records.BestLap(SelectedTrack.Key);
                Centered(c, 32, Bits.Pal.Grey, best > 0 ? "BEST LAP" : "NO RECORD YET");
                if (best > 0) Centered(c, 39, Bits.Pal.Gold, Records.Time(best));
            }
            if (blink) Centered(c, 58, Bits.Pal.Mint, "GREEN TO RACE");
            return;
        }
        Centered(c, 1, Bits.Pal.White, name);
        if (arrows && blink)
        {
            Text(c, 0, 1, Bits.Pal.Gold, "<");
            Text(c, 61, 1, Bits.Pal.Gold, ">");
        }
        var extra = mode == KartwheelMode.Battle ? (bots ? "2 BOTS" : "NO BOTS") : bots ? "6 BOTS" : "NO BOTS";
        Centered(c, 10, Bits.Pal.Cyan, "^ " + extra + " v");
        Centered(c, 17, Bits.Pal.Orange, mode == KartwheelMode.Battle ? "LANTERN BATTLE" : "KARTWHEEL 2P");
        if (blink) Centered(c, 25, Bits.Pal.Mint, "GREEN TO RACE");
    }

    // ---------- Racing HUD ----------

    private void DrawHud(Canvas c, ViewSpec v, Race race, Kart k)
    {
        var big = v.Big;
        var white = Bits.Pal.White;
        if (race.Kind == RaceKind.TimeTrial)
        {
            var now = race.Started && k.Lap >= 1 && !k.Finished ? race.Tick - k.LapStart : k.LastLap;
            Text(c, 1, 1, white, Records.Time(now));
            var best = Math.Min(k.BestLap > 0 ? k.BestLap : int.MaxValue, race.Ghost?.Count ?? int.MaxValue);
            if (best < int.MaxValue) Text(c, 1, 7, Bits.Pal.Gold, Records.Time(best));
            for (var i = 0; i < 3; i++) c.Fill(52 + i * 4, 8, 3, 3, i < k.Turbos ? Bits.Pal.Red : Bits.Pal.Rgb(60, 24, 24));
        }
        else if (race.Kind == RaceKind.Battle)
        {
            for (var i = 0; i < 3; i++) c.Fill(1 + i * 4, 1, 3, 3, i < k.Lanterns ? Bits.Pal.Rgb(255, 170, 40) : Bits.Pal.Rgb(60, 40, 30));
            var wins = roundWins[k.Id];
            for (var i = 0; i < 2; i++) c.Fill(56 + i * 4, 1, 3, 3, i < wins ? Bits.Pal.Gold : Bits.Pal.Rgb(50, 46, 40));
        }
        else
        {
            var rank = k.Finished ? k.Place : k.Rank;
            var col = rank == 1 ? Bits.Pal.Gold : white;
            if (big)
            {
                Text(c, 2, 2, col, rank.ToString(), 2);
                Text(c, 9, 2, col, Suffix(rank));
            }
            else Text(c, 1, 1, col, rank + Suffix(rank));
        }
        if (race.Kind != RaceKind.Battle)
        {
            var lap = $"{Math.Clamp(k.Lap, 1, Race.Laps)}/{Race.Laps}";
            if (big) lap = "L" + lap;
            Text(c, 63 - TinyFont.Width(lap), big ? 2 : 1, white, lap);
        }
        if (race.Kind != RaceKind.TimeTrial) ItemBox(c, big ? 27 : 28, 1, big ? 9 : 7, k);

        if (!race.Started || race.Tick - race.GoTick < 40) Lights(c, big ? 28 : 13, race);

        var line = big ? 13 : 9;
        if (k.Finished && race.Kind != RaceKind.Battle)
        {
            c.Shade(0, line + 4, 64, big ? 26 : 16, .4f);
            Centered(c, line + 6, white, "FINISH");
            var p = k.Place.ToString();
            if (race.Kind == RaceKind.TimeTrial) Centered(c, line + 14, Bits.Pal.Gold, newRecord || IsRecord(race, k) ? "NEW RECORD" : Records.Time(k.BestLap));
            else if (big)
            {
                Text(c, 24, line + 13, k.Place == 1 ? Bits.Pal.Gold : white, p, 3);
                Text(c, 35, line + 21, k.Place == 1 ? Bits.Pal.Gold : white, Suffix(k.Place));
            }
            else Centered(c, line + 13, k.Place == 1 ? Bits.Pal.Gold : white, p + Suffix(k.Place));
            return;
        }
        if (k.Out)
        {
            Centered(c, line + 6, Bits.Pal.Red, "OUT");
            return;
        }
        if (race.Over && race.Kind == RaceKind.Battle)
        {
            var w = race.Winner;
            Centered(c, line + 6, w == k ? Bits.Pal.Gold : white, w == k ? "ROUND WON" : w == null ? "TIME UP" : w.Driver.Name + " WINS");
            return;
        }
        if (k.WrongWay > 60)
        {
            if (tick / 10 % 2 == 0) Centered(c, line, Bits.Pal.Red, "WRONG WAY");
        }
        else if (k.MessageTicks > 0) Centered(c, line, k.MessageColor, k.Message);
        else if (race.TideComing && tick / 15 % 2 == 0) Centered(c, line, Bits.Pal.Cyan, "TIDE COMING");
    }

    private static bool IsRecord(Race race, Kart k) => race.Ghost != null && k.BestLap > 0 && race.Ghost.Count == k.BestLap && Records.BestLap(race.Track.Def.Key) is var saved && (saved == 0 || k.BestLap < saved);

    private void ItemBox(Canvas c, int x, int y, int size, Kart k)
    {
        for (var j = 0; j < size; j++)
        for (var i = 0; i < size; i++)
            c.Set(x + i, y + j, i == 0 || j == 0 || i == size - 1 || j == size - 1 ? Bits.Pal.Rgb(200, 190, 170) : Bits.Pal.Rgb(16, 14, 20));
        var kinds = Art.Icons.Keys.ToArray();
        var item = k.Roll > 0 ? kinds[tick / 4 % kinds.Length] : k.Item;
        if (item == ItemKind.None) return;
        var art = Art.Icons[item];
        var o = (size - 5) / 2;
        for (var j = 0; j < 5; j++)
        for (var i = 0; i < 5; i++)
        {
            var ch = art.Rows[j][i];
            if (ch != '.') c.Set(x + o + i, y + o + j, Art.IconPal[ch]);
        }
    }

    private static void Lights(Canvas c, int cy, Race race)
    {
        var n = race.Started ? 0 : race.CountLeft > 140 ? 1 : race.CountLeft > 80 ? 2 : 3;
        for (var i = 0; i < 3; i++)
        {
            var cx = 24 + i * 8;
            var col = n == 0 ? Bits.Pal.Rgb(50, 255, 90) : i < n ? Bits.Pal.Rgb(255, 40, 30) : Bits.Pal.Rgb(70, 22, 22);
            for (var y = -2; y <= 2; y++)
            for (var x = -2; x <= 2; x++)
                if (Math.Abs(x) + Math.Abs(y) < 4) c.Set(cx + x, cy + y, col);
        }
    }

    // ---------- Between races ----------

    private void DrawResults(Canvas c, ViewSpec v, int seat)
    {
        var race = Race!;
        var white = Bits.Pal.White;
        switch (mode)
        {
            case KartwheelMode.TimeTrial:
            {
                var k = race.Karts[0];
                Centered(c, 2, Bits.Pal.Gold, race.Track.Def.Name);
                for (var i = 0; i < k.LapTimes.Count; i++)
                {
                    var t = k.LapTimes[i];
                    Text(c, 8, 12 + i * 7, white, $"L{i + 1}");
                    Text(c, 24, 12 + i * 7, t == k.BestLap ? Bits.Pal.Gold : white, Records.Time(t));
                }
                Centered(c, 36, Bits.Pal.Grey, "BEST EVER");
                Centered(c, 43, Bits.Pal.Gold, Records.Time(Records.BestLap(race.Track.Def.Key)));
                if (newRecord && tick / 15 % 2 == 0) Centered(c, 50, Bits.Pal.Mint, "NEW RECORD!");
                return;
            }
            case KartwheelMode.Battle:
            {
                var me = KartOf(seat)!;
                var other = KartOf(1 - seat)!;
                var w = race.Winner;
                Centered(c, 2, w == me ? Bits.Pal.Gold : white, w == me ? "ROUND WON" : w == null ? "NO WINNER" : w.Driver.Name + " WINS");
                Centered(c, 11, white, $"YOU {roundWins[me.Id]}  RIVAL {roundWins[other.Id]}");
                return;
            }
            case KartwheelMode.Versus:
            {
                var me = KartOf(seat)!;
                var other = KartOf(1 - seat)!;
                Text(c, 2, 2, me.Place == 1 ? Bits.Pal.Gold : white, $"YOU {me.Place}{Suffix(me.Place)}");
                Text(c, 2, 9, Bits.Pal.Grey, $"RIVAL {other.Place}{Suffix(other.Place)}");
                if (schedule.Length > 1)
                    Text(c, 2, 16, Bits.Pal.Cyan, $"PTS {Points0(me.Driver.Name)}-{Points0(other.Driver.Name)} R{raceNo + 1}/{schedule.Length}");
                return;
            }
            default:
                Text(c, 1, 1, Bits.Pal.Gold, $"RACE {raceNo + 1}/{schedule.Length}");
                ResultRows(c, results.Select(r => (r.Place, r.Name, r.Body, r.Human, $"+{r.Gain}", r.Total)).ToList());
                return;
        }
    }

    private void DrawFinal(Canvas c, ViewSpec v, int seat)
    {
        var white = Bits.Pal.White;
        if (mode == KartwheelMode.Versus)
        {
            var me = KartOf(seat)!;
            var other = KartOf(1 - seat)!;
            int a = Points0(me.Driver.Name), b = Points0(other.Driver.Name);
            Centered(c, 2, Bits.Pal.Gold, CupNames[pick - 8]);
            Centered(c, 10, a > b ? Bits.Pal.Gold : white, a > b ? "YOU WIN!" : a < b ? "RIVAL WINS" : "DEAD HEAT");
            Centered(c, 17, Bits.Pal.Cyan, $"{a} - {b}");
            return;
        }
        var table = results.OrderByDescending(r => r.Total).Select((r, i) => (i + 1, r.Name, r.Body, r.Human, "", r.Total)).ToList();
        var mine = table.FindIndex(r => r.Human) + 1;
        Text(c, 1, 1, Bits.Pal.Gold, mine == 1 ? "CUP WON!" : $"CUP {mine}{Suffix(mine)}");
        ResultRows(c, table);
    }

    private static void ResultRows(Canvas c, List<(int Place, string Name, int Body, bool Human, string Gain, int Total)> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var (place, name, body, human, gain, total) = rows[i];
            var y = 9 + i * 6;
            if (human) c.Shade(0, y - 1, 64, 6, 2.2f);
            var col = human ? Bits.Pal.White : Bits.Pal.Grey;
            Text(c, 1, y, place == 1 ? Bits.Pal.Gold : col, place.ToString());
            c.Fill(6, y + 1, 2, 3, body);
            Text(c, 10, y, col, name);
            if (gain.Length > 0) Text(c, 34, y, Bits.Pal.Mint, gain);
            var t = total.ToString();
            Text(c, 63 - TinyFont.Width(t), y, col, t);
        }
    }
}
