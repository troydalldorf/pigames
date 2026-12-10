namespace Blitz.Bits;

/// <summary>What a floor is made of: how hard it is to knock down and what it's worth.</summary>
public enum Material
{
    /// <summary>The ordinary red-brick block. A bomb takes two floors.</summary>
    Brick,
    /// <summary>Steel and glass offices. A bomb takes one floor.</summary>
    Steel,
    /// <summary>A glass tower: tall, but a bomb takes four floors.</summary>
    Glass,
    /// <summary>A fuel tank: goes up when hit and blasts the buildings either side.</summary>
    Fuel,
}

/// <summary>
/// The city: eight columns of stacked floors standing on the grass. Bombs knock floors off the top
/// of a column, spending their power on each floor's cost until the next one is too strong.
/// </summary>
public class City
{
    public const int Columns = 8;
    public const int ColumnWidth = 8;
    public const int BuildingWidth = 7;   // One dark column between buildings.
    public const int FloorHeight = 4;
    public const int GroundY = 60;        // The grass's top row.
    public const int MaxFloors = 10;
    public const int BombPower = 4;

    private readonly List<Material>[] stacks;

    public City(int level, Random random)
    {
        stacks = new List<Material>[Columns];
        var average = Math.Min(3.0 + 0.6 * (level - 1), 9.0);
        var steelChance = Math.Min(0.5, 0.08 * (level - 1));
        var glassChance = level >= 2 ? 0.15 : 0;
        var fuelChance = level >= 3 ? 0.3 : level == 2 ? 0.15 : 0;
        for (var c = 0; c < Columns; c++)
        {
            var height = (int)Math.Round(average + random.NextDouble() * 5 - 2.5);
            var stack = new List<Material>();
            var roll = random.NextDouble();
            if (roll < glassChance)
            {
                height = Math.Clamp(height + 2, 3, MaxFloors);
                for (var i = 0; i < height; i++) stack.Add(Material.Glass);
            }
            else if (roll < glassChance + steelChance)
            {
                height = Math.Clamp(height, 2, MaxFloors);
                for (var i = 0; i < height; i++) stack.Add(i < height / 2 ? Material.Brick : Material.Steel);
            }
            else
            {
                height = Math.Clamp(height, 1, MaxFloors);
                for (var i = 0; i < height; i++) stack.Add(Material.Brick);
            }
            if (height >= 2 && random.NextDouble() < fuelChance) stack[random.Next(1, height)] = Material.Fuel;
            stacks[c] = stack;
        }
    }

    /// <summary>For tests: a city built from given stacks, bottom floor first.</summary>
    public City(params Material[][] columns)
    {
        stacks = new List<Material>[Columns];
        for (var c = 0; c < Columns; c++) stacks[c] = c < columns.Length ? columns[c].ToList() : new List<Material>();
    }

    public int Floors(int column) => stacks[column].Count;

    /// <summary>The material of a floor, counting up from 0 at the ground.</summary>
    public Material FloorAt(int column, int floor) => stacks[column][floor];

    /// <summary>The top pixel row of a column, or the grass if it's flattened.</summary>
    public int TopY(int column) => GroundY - Floors(column) * FloorHeight;

    public bool Cleared => stacks.All(s => s.Count == 0);

    public int TotalFloors => stacks.Sum(s => s.Count);

    public static int ColumnAt(float x) => Math.Clamp((int)MathF.Floor(x / ColumnWidth), 0, Columns - 1);

    public static int Cost(Material m) => m switch { Material.Glass => 1, Material.Steel => 4, _ => 2 };

    public static int Points(Material m) => m switch { Material.Glass => 5, Material.Steel => 25, Material.Fuel => 30, _ => 10 };

    /// <summary>
    /// Knocks floors off the top of a column with the given power, each costing <see cref="Cost"/>,
    /// until the next floor costs more than is left. Returns the floors removed, top one first.
    /// </summary>
    public List<Material> Blast(int column, int power)
    {
        var removed = new List<Material>();
        if (column is < 0 or >= Columns) return removed;
        var stack = stacks[column];
        while (stack.Count > 0)
        {
            var cost = Cost(stack[^1]);
            if (cost > power) break;
            power -= cost;
            removed.Add(stack[^1]);
            stack.RemoveAt(stack.Count - 1);
        }
        return removed;
    }
}
