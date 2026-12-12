namespace HotPass.Bits;

/// <summary>A kitchen's map, where the cooks start, what's on the menu, and its star lines.</summary>
public sealed record KitchenPlan(string Key, string Name, string[] Rows, (int X, int Y)[] Starts, Recipe[] Recipes,
    int[] SoloStars, int[] CoopStars, float OrderScale = 1, float SpawnScale = 1)
{
    public int[] Stars(bool coop) => coop ? CoopStars : SoloStars;
}

public static class Layouts
{
    public static readonly Recipe Salad = new("SALAD", Part.Tomato, Part.Greens);
    public static readonly Recipe Bowl = new("BOWL", Part.Noodles, Part.Greens);
    public static readonly Recipe Skewer = new("SKEWER", Part.Meat, Part.Tomato);

    /// <summary>A small open kitchen: salads and noodle bowls, nothing on a grill.</summary>
    public static readonly KitchenPlan Cart = new("cart", "CORNER CART", new[]
    {
        "#####T#G#H###",
        "B...........#",
        "#...........P",
        "B...........#",
        "#...##S##...P",
        "#...........#",
        "X...........#",
        "#...........#",
        "#...##=##...N",
        "#...........#",
        "B...........N",
        "#...........#",
        "###S###T#G###",
    }, new[] { (6, 10), (6, 2) }, new[] { Salad, Bowl }, new[] { 190, 378, 397 }, new[] { 240, 466, 493 });

    /// <summary>Split by a steel pass: crates and boards on P1's side, the stove, racks and hatch on P2's.</summary>
    public static readonly KitchenPlan Pass = new("pass", "THE PASS", new[]
    {
        "##P#P#R#R#H##",
        "#...........#",
        "S...........#",
        "E...........X",
        "S...........#",
        "#...........#",
        "=============",
        "#...........#",
        "B...........T",
        "#...........G",
        "B...........N",
        "#...........M",
        "##B#T#G#N#M##",
    }, new[] { (6, 9), (6, 3) }, new[] { Salad, Bowl, Skewer }, new[] { 100, 177, 201 }, new[] { 150, 296, 320 }, OrderScale: 1.15f);

    private static readonly string[] Half =
    {
        "#H#S##",
        "B.....",
        "#.....",
        "B.....",
        "#.....",
        "P.....",
        "E.....",
        "R.....",
        "#.....",
        "T.....",
        "#.....",
        "G.....",
        "#N#M#X",
    };

    /// <summary>Two mirrored half-kitchens, a wall between them, one shared ticket rail.</summary>
    public static readonly KitchenPlan War = new("war", "STALL WAR",
        Half.Select((r, y) => r + " " + new string(Half[Half.Length - 1 - y].Reverse().ToArray())).ToArray(),
        new[] { (3, 9), (9, 3) }, new[] { Salad, Bowl, Skewer }, new[] { 0, 0, 0 }, new[] { 0, 0, 0 });

    /// <summary>The kitchens offered in 1P and CO-OP, in menu order.</summary>
    public static readonly KitchenPlan[] Shifts = { Cart, Pass };
}
