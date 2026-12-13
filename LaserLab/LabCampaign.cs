namespace LaserLab;

/// <summary>Rows depict a known winning arrangement. The mask scrambles adjustable optics in
/// reading order. New devices are introduced in isolation before larger, interleaved networks.</summary>
public static class LabCampaign
{
    public static IReadOnlyList<LabLevel> Levels { get; } = Array.AsReadOnly(new[]
    {
        new LabLevel("FIRST LIGHT", "FLIP MIRROR", new[] {
            "....R..", ".......", ".......", ">.../..", ".......", "......." }, 1),
        new LabLevel("PERISCOPE", "BOUNCE TWICE", new[] {
            ".......", "../...R", ".......", ".......", ">./....", "......." }, 3),
        new LabLevel("BEND THE RAY", "GO ROUND WALL", new[] {
            ".......", "./....\\", ".......", "..####.", ">/..#..", "......R" }, 7),
        new LabLevel("SWITCHBACK", "TRACE THE PATH", new[] {
            ".......", "./...\\.", ".......", "..##.R.", ">/..#..", "....../" }, 7),
        new LabLevel("DIVISION", "SPLIT THE RAY", new[] {
            "...R...", ".......", ".......", ">..s..R", ".......", "......." }, 1),
        new LabLevel("DOUBLE TAP", "LIGHT BOTH", new[] {
            "...R...", ".......", ".......", ">..s..\\", "..#....", "......R" }, 3),
        new LabLevel("CASCADE", "SPLIT AGAIN", new[] {
            "..R.R..", ".......", "...#...", ">.s.s.R", ".......", "......." }, 3),
        new LabLevel("CHROMA", "MATCH COLORS", new[] {
            "..C....", ".....R.", "...#...", "E./....", "....>/.", "......." }, 3),
        new LabLevel("CROSSING", "BEAMS CAN CROSS", new[] {
            "...C...", ".......", ".......", ">.....R", ".......", ".E./..." }, 1),
        new LabLevel("TWIN CORES", "TWO NETWORKS", new[] {
            "..R.C..", ".......", ".......", ">./.\\.W", ".......", "......." }, 3),
        new LabLevel("PRISM ARRAY", "POWER ALL", new[] {
            "..R.RC.", ".......", ".......", ">.s.s.R", ".......", ".....\\W" }, 7),
        new LabLevel("WEAVE", "FOLLOW EACH TURN", new[] {
            "......#", "./..\\..", "../..\\.", ".......", "..\\./..", ">/...R." }, 127),
        new LabLevel("LIGHT FOUNDRY", "POWER ALL FOUR", new[] {
            "...CR.R", "../.../", ".......", ">.s.s.R", ".......", "E../..." }, 31),
        new LabLevel("REACTOR", "FINAL CHAMBER", new[] {
            "..R.R..", ".......", "...../C", ">.s.s.R", ".......", "E..../." }, 15),
    });
}
