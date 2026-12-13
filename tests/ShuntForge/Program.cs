// Room forge for Shunt: DOTNET_ROLL_FORWARD=Major dotnet run -c Release --project tests/ShuntForge -- <file> [seconds]
// The file holds shapes separated by blank lines, each headed "name | pull|scatter | crates [| dark]".
using Shunt.Bits;

var file = args[0];
var seconds = args.Length > 1 ? double.Parse(args[1]) : 4;
var blocks = File.ReadAllText(file).Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
var results = new string[blocks.Length];
Parallel.For(0, blocks.Length, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, bi =>
{
    var lines = blocks[bi].Split('\n');
    var head = lines[0].Split('|').Select(x => x.Trim()).ToArray();
    var shape = string.Join('\n', lines.Skip(1));
    var rng = new Random(bi * 7919 + 13);
    var dark = head.Length > 3 && head[3] == "dark";
    var crates = int.Parse(head[2]);
    var made = head[1] == "pull"
        ? Generator.Pull(shape, crates, rng, TimeSpan.FromSeconds(seconds), 20, 150_000, head[0], dark)
        : Generator.Scatter(shape, crates, rng, TimeSpan.FromSeconds(seconds), 20, 150_000, head[0], dark);
    results[bi] = made == null
        ? $"// {head[0]}: NOTHING FOUND\n"
        : $"// {head[0]}: moves {made.Solution.MoveCount}, pushes {made.Solution.Pushes}, score {made.Score}\nR(\"{head[0]}\", {made.Solution.MoveCount}, {(dark ? "true" : "false")}, @\"\n{Generator.Picture(made.Yard, made.Yard.Start)}\"),\n";
});
foreach (var r in results) Console.WriteLine(r);
