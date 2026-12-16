// Forges rooms for Turnover. DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tests/TurnoverForge -- <kitchen 0-2> <seconds> <seed> [how many per par]
// Scatters girders, sweets and the kitchen's own furniture, and keeps rooms that need footwork (turning alone
// won't clear them), that need their cubes, and whose candles matter. Prints the best few for each par.
using Turnover.Bits;

const int N = TinState.N;
var kitchen = args.Length > 0 ? int.Parse(args[0]) : 0;
var seconds = args.Length > 1 ? double.Parse(args[1]) : 20;
var seed = args.Length > 2 ? int.Parse(args[2]) : 1;
var found = new List<(int Par, double Score, string[] Rows, string Note)>();
Parallel.For(0, Environment.ProcessorCount, worker =>
{
    var rng = new Random(seed * 1000 + worker);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    while (watch.Elapsed.TotalSeconds < seconds)
    {
        var rows = Scatter(rng);
        if (rows == null) continue;
        var start = TinSolver.Start(rows);
        if (start.Dead != Death.None || start.SweetsLeft != rows.Sum(r => r.Count(c => c == 'o')) || start.Cherry) continue;
        var par = TinSolver.Solve(start, true, 60_000);
        if (!par.Found || par.Turns < 2 || par.Turns > 9) continue;
        var plain = TinSolver.Solve(start, false, 60_000);
        if (TinSolver.Solve(start, false, 60_000, spinsOnly: true).Found) continue;
        var moves = par.Actions.Count(a => a is not (TinAction.Cw or TinAction.Ccw));
        var hops = par.Actions.Count(a => a is >= TinAction.Up and <= TinAction.HopRight2);
        var cubes = rows.Sum(r => r.Count(c => c == 'B'));
        if (cubes > 0)
        {
            var bare = TinSolver.Solve(TinSolver.Start(rows.Select(r => r.Replace('B', '.')).ToArray()), true, 60_000);
            if (bare.Found && (kitchen == 1 || bare.Turns <= par.Turns)) continue;   // the cubes have to matter
        }
        if (kitchen == 2)
        {
            var cool = TinSolver.Solve(TinSolver.Start(rows.Select(r => r.Replace('x', '.')).ToArray()), true, 60_000);
            if (!cool.Found || cool.Turns >= par.Turns) continue;                    // the candles have to matter
        }
        // Long walks are padding; hops, a cherry that costs a turn, and alternating walk and turn are the fun.
        var swaps = 0;
        for (var i = 1; i < par.Actions.Length; i++)
            if ((par.Actions[i] >= TinAction.Cw) != (par.Actions[i - 1] >= TinAction.Cw)) swaps++;
        var score = swaps * 2 + hops * .6 + (par.Turns > plain.Turns ? 2.5 : 0) - Math.Max(0, moves - 14) * .5 + Math.Log10(par.States);
        lock (found) found.Add((par.Turns, score, rows, $"sweets only {plain.Turns}, {moves} moves, {hops} hops, {par.States} states"));
    }
});
Console.WriteLine($"{found.Count} rooms");
foreach (var g in found.GroupBy(f => f.Par).OrderBy(g => g.Key))
{
    var top = g.OrderByDescending(f => f.Score).Take(args.Length > 3 ? int.Parse(args[3]) : 4).ToList();
    Console.WriteLine($"== par {g.Key} ({g.Count()})");
    foreach (var f in top) Console.WriteLine($"-- {f.Score:0.0} {f.Note}");
    for (var y = 0; y < N; y++) Console.WriteLine(string.Join("   ", top.Select(f => f.Rows[y])));
}

string[]? Scatter(Random rng)
{
    var g = new char[N, N];
    for (var y = 0; y < N; y++)
    for (var x = 0; x < N; x++)
        g[x, y] = x is 0 or N - 1 || y is 0 or N - 1 ? '#' : '.';
    // Girders two to six long, some with a foot on the end (an L), never a lone block floating about.
    var beams = 3 + rng.Next(4);
    for (var b = 0; b < beams; b++)
    {
        bool flat = rng.Next(2) == 0;
        int len = 2 + rng.Next(5), x = 1 + rng.Next(N - 2), y = 1 + rng.Next(N - 2);
        for (var i = 0; i < len; i++) Put(flat ? x + i : x, flat ? y : y + i);
        if (rng.Next(3) == 0)
        {
            var side = rng.Next(2) == 0 ? 1 : -1;
            for (var i = 1; i <= 1 + rng.Next(2); i++) Put(flat ? x + len - 1 : x + side * i, flat ? y + side * i : y + len - 1);
        }
        void Put(int px, int py) { if (px is > 0 and < N - 1 && py is > 0 and < N - 1) g[px, py] = '#'; }
    }
    bool Place(char c)
    {
        for (var tries = 0; tries < 60; tries++)
        {
            int x = 1 + rng.Next(N - 2), y = 1 + rng.Next(N - 2);
            if (g[x, y] != '.') continue;
            // Candles and cubes stand on something; so does the baker.
            if (c is 'x' or 'B' or '@' && g[x, y + 1] is not '#') continue;
            g[x, y] = c;
            return true;
        }
        return false;
    }
    if (!Place('@')) return null;
    if (kitchen == 1 || kitchen == 2 && rng.Next(3) == 0)
        for (var i = 0; i < 1 + rng.Next(kitchen == 1 ? 3 : 1); i++) Place('B');
    if (kitchen == 2)
    {
        // Candles come in rows.
        for (var r = 0; r < 2 + rng.Next(3); r++)
        {
            int x = 1 + rng.Next(N - 2), y = 1 + rng.Next(N - 2);
            for (var i = 0; i < 1 + rng.Next(4) && x + i < N - 1; i++)
                if (g[x + i, y] == '.' && g[x + i, y + 1] == '#') g[x + i, y] = 'x';
        }
    }
    for (var i = 0; i < 2 + rng.Next(3); i++) Place('o');
    Place('*');
    return Enumerable.Range(0, N).Select(y => new string(Enumerable.Range(0, N).Select(x => g[x, y]).ToArray())).ToArray();
}
