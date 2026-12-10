namespace MetroRush;

internal enum Obstacle { Track, Train, Barrier, Gate }
internal enum Token { None, Low, High, Duck }
internal record struct Mark(int Tick, int Lane, Obstacle Obstacle, Token Token, int Height = 0);

// Each row is one encounter, read from the left rail to the right rail.
// T is a train, B is a hurdle, G is an overhead gate, and o is a clear coin route.
internal static class Course
{
    internal const int Duration = 60 * 60;
    internal static readonly Mark[] Marks = Build();

    private static Mark[] Build()
    {
        string[][] stations =
        {
            new[] { ".o.", ".B.", ".G.", ".To", "..o", ".oT", ".B.", "oT." },
            new[] { "oB.", ".Go", ".TB", "oT.", "TB.", ".Go", "oBT", "GTo" },
            new[] { "TBo", "oT.", "GT.", ".oT", "oGT", "BT.", ".To", "ToG" },
            new[] { ".BT", "oT.", "GTB", "To.", ".GT", "BT.", ".oT", "TGo" }
        };
        int[] spacing = { 112, 95, 83, 72 };
        var marks = new List<Mark>();
        int tick = 115, encounter = 0;
        while (tick < Duration - 20)
        {
            int station = Math.Min(3, tick / 900);
            string row = stations[station][encounter % 8];
            for (int lane = -1; lane <= 1; lane++)
            {
                char symbol = row[lane + 1];
                var obstacle = symbol switch
                {
                    'T' => Obstacle.Train, 'B' => Obstacle.Barrier, 'G' => Obstacle.Gate, _ => Obstacle.Track
                };
                if (obstacle != Obstacle.Track)
                    marks.Add(new Mark(tick, lane, obstacle, Token.None));
                if (symbol is not ('o' or 'B' or 'G')) continue;
                var token = symbol == 'B' ? Token.High : symbol == 'G' ? Token.Duck : Token.Low;
                for (int offset = -12; offset <= 12; offset += 12)
                {
                    int height = token switch
                    {
                        Token.High => offset == 0 ? 12 : 7,
                        Token.Duck => 2,
                        _ => 4
                    };
                    marks.Add(new Mark(tick + offset, lane, Obstacle.Track, token, height));
                }
            }
            tick += spacing[station];
            encounter++;
        }
        return marks.OrderBy(m => m.Tick).ToArray();
    }
}
