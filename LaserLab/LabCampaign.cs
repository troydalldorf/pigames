using System.Drawing;

namespace LaserLab;

/// <summary>A lab: a run of chambers built around one idea, with its own colour.</summary>
public sealed record Lab(string Name, Color Theme, IReadOnlyList<LabLevel> Levels);

/// <summary>
/// The campaign. Each bench is drawn with its stored solution in place (upper-case parts); the game strips those
/// into the tray. tests/LaserLabSim proves every chamber solvable, its stored solution as short as any, and reports
/// how many solutions it has and how big a search finds them all.
/// </summary>
public static class LabCampaign
{
    public static IReadOnlyList<Lab> Labs { get; } = new[]
    {
        new Lab("MIRROR ROOM", Color.FromArgb(90, 150, 220), new[]
        {
            new LabLevel("FIRST LIGHT", "AIM A MIRROR", new[] {
                ".. .. .. .. .. rv .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R .. .. .. .. M/ .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("PERISCOPE", "TWO TURNS", new[] {
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. M/ .. r<",
                ".. .. .. .. .. .. .. .. ..",
                "## ## ## ## ## ## .. ## ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R .. .. .. .. .. M/ .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("DARK EYE", "KEEP EYES DARK", new[] {
                "rv .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. ## .. .. .. .. .. .. ..",
                "M\\ M\\ .. .. .. .. .. .. ..",
                ">R M/ !! .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("TIGHT CORNER", "THREE TURNS", new[] {
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. M/ <R",
                ".. .. .. .. .. .. !! M\\ M\\",
                ".. .. .. .. .. .. .. .. r^" }),
            new LabLevel("TWO SOURCES", "RED AND BLUE", new[] {
                ".. .. .. .. !! .. .. .. ..",
                ".. .. .. M/ .. M\\ .. .. ..",
                ".. !! !! .. .. r^ .. .. ..",
                ">R .. .. M/ ## .. .. .. ..",
                ".. .. .. .. .. .. .. M/ <B",
                ".. .. .. .. .. .. .. b^ ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("CROSSFIRE", "BEAMS CROSS", new[] {
                ".. bv .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. !! .. ..",
                ".. .. ## .. M/ .. .. .. <B",
                ".. M\\ .. .. M/ .. M\\ .. ..",
                ".. .. .. .. r^ .. ^R .. .." }),
            new LabLevel("LONG WAY ROUND", "FIVE MIRRORS", new[] {
                ".. gv .. .. .. .. .. vG ..",
                ".. .. !! .. .. .. .. .. ..",
                ">R M\\ .. .. .. .. .. M/ ..",
                ".. M\\ .. M\\ .. ## .. .. ..",
                ".. !! !! .. ## .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                "r> .. .. M/ .. .. .. .. .." }),
        }),
        new Lab("PRISM HALL", Color.FromArgb(170, 110, 230), new[]
        {
            new LabLevel("FORK", "SPLIT THE BEAM", new[] {
                ".. .. .. .. rv .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R .. .. .. S/ .. .. .. r<",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("YELLOW", "MIX RED+GREEN", new[] {
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R .. .. .. S/ .. .. .. y<",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. ^G .. .. .. .." }),
            new LabLevel("BOTH WAYS", "ONE BEAM, TWO", new[] {
                ".. .. .. .. vR .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. !! .. ..",
                ".. r> .. .. S/ .. .. .. ..",
                ".. .. .. .. M\\ .. M\\ .. ..",
                ".. .. .. .. ## .. .. .. ..",
                ".. .. .. .. .. .. r^ .. .." }),
            new LabLevel("BACKSPLASH", "SPLIT THEN TURN", new[] {
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R M\\ .. .. .. .. .. .. ..",
                "M/ S/ .. .. .. .. .. .. ..",
                ".. r^ .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                "r^ .. .. .. .. .. .. .. .." }),
            new LabLevel("SUNRISE", "ONE MIRROR SPARE", new[] {
                "yv .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. M/ .. y< .. .. ..",
                "M\\ .. .. S\\ .. .. M\\ .. ..",
                ".. .. .. ^R .. .. ^G .. .." }, "M1"),
            new LabLevel("AMBER LINE", "THREE YELLOWS", new[] {
                ".. .. M/ y< vR .. .. .. ..",
                ".. !! .. .. .. .. .. .. ..",
                "y> .. S\\ .. M/ .. .. .. ..",
                ">G .. M/ .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("MIXED COMPANY", "MIX AND SPARE", new[] {
                ".. .. yv vG .. .. .. gv ..",
                ".. y> S\\ S/ .. .. !! .. ..",
                ".. .. .. M\\ .. .. .. M/ ..",
                ".. .. M\\ .. .. .. .. .. <R",
                ".. .. .. ## .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }, "M1"),
            new LabLevel("CYAN WELL", "BLUE MEETS GREEN", new[] {
                ".. .. .. .. .. ## .. M/ c<",
                ">G M\\ ## .. .. .. .. .. ..",
                ">B S\\ .. .. .. .. S\\ M/ ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. M/ .. .. .. .. .. .. r<",
                ".. .. .. .. .. .. .. .. ..",
                ".. ^R .. .. .. .. c^ .. .." }),
        }),
        new Lab("FILTER BAY", Color.FromArgb(40, 190, 170), new[]
        {
            new LabLevel("STRAINER", "FILTER OUT RED", new[] {
                ".. .. .. .. yv .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R .. .. .. s/ FG g< .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. ^G .. .. .. .." }),
            new LabLevel("GREEN ONLY", "STRIP THE MIX", new[] {
                ".. .. .. .. .. .. vR .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. !! .. M/ <G",
                "y> .. .. .. .. .. S/ M/ ..",
                ".. .. .. .. .. .. M\\ FG g<",
                ".. .. .. .. .. .. .. .. .." }, "M1"),
            new LabLevel("NARROW BAND", "ONE BAND PASSES", new[] {
                ".. vG .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ">R S\\ y< .. .. .. .. .. ..",
                "M/ M/ .. .. .. .. .. .. ..",
                "FG ## .. .. .. .. .. .. ..",
                "M\\ g< .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("SIFT", "FILTER AND SPLIT", new[] {
                ".. .. .. .. gv .. .. .. ..",
                ".. .. M/ .. .. .. .. .. y<",
                ".. .. .. !! FG !! !! ## ..",
                ".. ## M\\ .. S\\ .. .. .. <R",
                ".. .. .. .. M\\ .. .. .. <G",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }, "M1"),
            new LabLevel("SPILLWAY", "SPARE LIGHT", new[] {
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                "y> .. .. .. .. .. .. M\\ ..",
                ".. .. .. .. .. .. M/ S\\ <G",
                ".. .. .. .. .. .. FG .. ..",
                ".. .. .. .. .. .. .. M\\ <R",
                ".. .. .. .. .. .. g^ .. .." }),
            new LabLevel("RED SHIFT", "RED GETS THROUGH", new[] {
                ".. .. .. .. .. .. .. .. ..",
                ".. M/ .. .. .. .. .. .. <R",
                ">G S\\ .. M\\ .. .. .. .. ..",
                ".. FR .. .. .. .. .. .. ..",
                ">B S\\ ## .. .. .. .. .. ..",
                "m> M/ .. y^ .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("SEPARATION", "PULL RED APART", new[] {
                ".. .. vB .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                "r> S/ M\\ M\\ .. .. .. .. ..",
                ".. .. .. b^ .. .. .. .. ..",
                ".. .. FR .. .. .. .. .. ..",
                "r> M/ S/ .. .. .. .. .. y<",
                ".. ^R ^G .. .. .. .. .. .." }),
        }),
        new Lab("REACTOR", Color.FromArgb(255, 180, 70), new[]
        {
            new LabLevel("IGNITION", "SIX TO PLACE", new[] {
                ".. .. .. .. .. .. .. .. ..",
                "r> .. .. .. M\\ .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                "r> .. .. .. S\\ .. .. .. ..",
                "b> M\\ .. .. FR .. .. .. ..",
                ".. .. .. M/ S\\ .. .. .. <G",
                ".. ^B .. y^ ^R .. .. .. .." }),
            new LabLevel("COOLANT LOOP", "CYAN AND BLUE", new[] {
                ".. .. .. .. .. vB vG .. ..",
                ".. .. .. .. ## .. .. .. ..",
                "r> .. .. .. M\\ S/ M/ .. ..",
                ".. .. .. .. .. .. ## .. ..",
                ".. .. .. .. .. .. cv .. ..",
                ".. .. .. ## M\\ M\\ S/ FB b<",
                ".. .. .. .. .. ^R .. .. .." }),
            new LabLevel("TWIN SUNS", "TWO YELLOWS", new[] {
                ".. vG M/ .. .. .. S\\ .. y<",
                ">R S\\ M/ ## .. .. .. .. ..",
                ".. FG .. .. .. ## M\\ .. y<",
                "g> M/ .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. .." }),
            new LabLevel("MANIFOLD", "EVERY BAND", new[] {
                ".. .. .. vG .. .. .. M/ c<",
                ".. .. .. M\\ .. .. S\\ S/ M\\",
                ">B .. .. .. .. .. .. M/ FB",
                ".. .. .. .. .. .. g^ .. b^",
                ".. .. .. ## .. .. .. .. ..",
                ".. .. .. .. .. .. rv .. ..",
                ".. .. .. .. .. .. ^R .. .." }),
            new LabLevel("DARK MATTER", "MIND THE EYES", new[] {
                "g> .. M\\ .. .. .. .. .. ..",
                ".. !! .. .. .. .. .. .. ..",
                ">G .. M/ !! .. .. .. .. ..",
                ">B .. .. .. .. .. .. S\\ ##",
                "m> M\\ !! ## ## !! !! .. ..",
                "!! M\\ S/ S\\ .. .. .. M/ ..",
                ".. .. m^ ^R .. .. .. !! .." }),
            new LabLevel("CONTAINMENT", "EIGHT TO PLACE", new[] {
                "b> M\\ .. .. .. .. .. vR ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. .. .. .. .. M/ FR S/ <G",
                ".. .. .. ## .. r^ ## .. ..",
                ".. .. .. .. ## ## M/ .. <B",
                ".. M\\ .. .. .. .. M/ .. ..",
                "y> .. .. .. .. .. .. M/ .." }),
            new LabLevel("CORE", "FOUR MAGENTAS", new[] {
                ".. vR mv .. mv mv .. .. ..",
                ".. M\\ S/ S\\ S/ M/ .. .. ..",
                ">B .. M/ .. .. .. .. .. ..",
                ".. ## m> M/ .. ## .. .. ..",
                "g> M\\ .. .. .. .. .. .. ..",
                ".. .. .. .. .. .. .. .. ..",
                ".. ^G .. .. .. .. .. .. .." }),
            new LabLevel("REACTOR HEART", "NINE TO PLACE", new[] {
                "mv .. .. .. .. .. .. vB ..",
                ".. .. !! .. .. .. ## S/ <R",
                "M\\ .. .. M\\ ## M/ .. M/ ..",
                ".. !! .. .. .. .. .. ## ..",
                ".. .. ## .. .. .. .. .. ..",
                ">G .. M/ S\\ S/ M/ !! .. ..",
                ".. !! m^ .. m^ .. .. .. .." }),
        }),
    };

    public static IReadOnlyList<LabLevel> Levels { get; } = Labs.SelectMany(l => l.Levels).ToArray();

    /// <summary>Index of the first chamber of a lab (labs count from 1).</summary>
    public static int FirstOf(int lab) => Labs.Take(lab - 1).Sum(l => l.Levels.Count);
    public static int LastOf(int lab) => FirstOf(lab) + Labs[lab - 1].Levels.Count - 1;
    public static int LabOf(int index)
    {
        for (var l = 1; l <= Labs.Count; l++) if (index <= LastOf(l)) return l;
        return Labs.Count;
    }
}
