using System.Text.Json;
using System.Text.Json.Serialization;

namespace Delvebound.Bits;

public enum Slot { Melee, Ranged, Armour, Relic }

public enum ItemType { Sword, Axe, Dirks, Maul, Bow, Crossbow, Sling, Leather, Mail, Plate, Cloak, Flare, Mender, Wisp, Quake }

public enum Rarity { Common, Rare, Epic }

/// <summary>
/// Perks: one on a rare item, two on an epic one. Each is a change of how the item plays, not
/// only a bigger number.
/// </summary>
public enum Perk { None, Leech, Chain, Burn, Crit, Swift, Split, Pierce, Quiver, Thorns, Regen, Fleet, Guard, Kin }

public sealed class Item
{
    public ItemType Type { get; set; }
    public Rarity Rarity { get; set; }
    public int Power { get; set; } = 1;
    public List<Perk> Perks { get; set; } = new();

    [JsonIgnore] public Slot Slot => Gear.SlotOf(Type);
    [JsonIgnore] public string Name => Gear.Name(Type);
    public bool Has(Perk p) => Perks.Contains(p);
    public Item Clone() => new() { Type = Type, Rarity = Rarity, Power = Power, Perks = new List<Perk>(Perks) };

    /// <summary>A rough worth used to compare items of a slot: power, plus a little for each perk.</summary>
    [JsonIgnore] public float Worth => Power + Perks.Count * 0.8f + (int)Rarity * 0.3f;
}

/// <summary>A seat's hero: level, experience, sparks to spend, the four worn items and a pack.</summary>
public sealed class Profile
{
    public const int PackSize = 8;

    public int Level { get; set; } = 1;
    public int Xp { get; set; }
    public int Sparks { get; set; }
    public Item Melee { get; set; } = new() { Type = ItemType.Sword };
    public Item Ranged { get; set; } = new() { Type = ItemType.Bow };
    public Item Armour { get; set; } = new() { Type = ItemType.Leather };
    public Item Relic { get; set; } = new() { Type = ItemType.Flare };
    public List<Item> Pack { get; set; } = new();
    /// <summary>The highest danger tier this hero has cleared; 0 for none.</summary>
    public int Cleared { get; set; }
    public int Delves { get; set; }
    public int Wins { get; set; }

    public static Profile Fresh(int seat) => seat == 0
        ? new Profile()
        : new Profile
        {
            Melee = new Item { Type = ItemType.Axe },
            Ranged = new Item { Type = ItemType.Sling },
            Armour = new Item { Type = ItemType.Mail },
            Relic = new Item { Type = ItemType.Mender },
        };

    public Item Worn(Slot s) => s switch { Slot.Melee => Melee, Slot.Ranged => Ranged, Slot.Armour => Armour, _ => Relic };

    public void Wear(Item item)
    {
        switch (item.Slot)
        {
            case Slot.Melee: Melee = item; break;
            case Slot.Ranged: Ranged = item; break;
            case Slot.Armour: Armour = item; break;
            default: Relic = item; break;
        }
    }

    /// <summary>Experience needed to go from <paramref name="level"/> to the next.</summary>
    public static int Need(int level) => 80 + 50 * level + 10 * level * level;

    /// <summary>Adds experience; returns how many levels were gained.</summary>
    public int AddXp(int xp)
    {
        Xp += xp;
        var gained = 0;
        while (Xp >= Need(Level))
        {
            Xp -= Need(Level);
            Level++;
            Sparks += 10 * Level;
            gained++;
        }
        return gained;
    }

    /// <summary>Puts an item in the pack. A full pack melts down its weakest item for sparks.</summary>
    public (Item? Melted, int Sparks) Stow(Item item)
    {
        Pack.Add(item);
        if (Pack.Count <= PackSize) return (null, 0);
        var weakest = Pack.OrderBy(i => i.Worth).First();
        Pack.Remove(weakest);
        var v = Gear.SalvageValue(weakest);
        Sparks += v;
        return (weakest, v);
    }

    public Profile Clone()
    {
        var p = (Profile)MemberwiseClone();
        p.Melee = Melee.Clone();
        p.Ranged = Ranged.Clone();
        p.Armour = Armour.Clone();
        p.Relic = Relic.Clone();
        p.Pack = Pack.Select(i => i.Clone()).ToList();
        return p;
    }
}

public sealed class SaveData
{
    public int Version { get; set; } = 1;
    public Profile[] Seats { get; set; } = { Profile.Fresh(0), Profile.Fresh(1) };

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static SaveData Load(string? path)
    {
        try
        {
            if (path != null && File.Exists(path))
            {
                var data = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(path), Options);
                if (data?.Seats is { Length: 2 } && data.Seats.All(s => s != null)) return data;
            }
        }
        catch
        {
            // A broken save starts fresh rather than stopping the game.
        }
        return new SaveData();
    }

    public void Save(string? path)
    {
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
            File.Move(tmp, path, true);
        }
        catch
        {
            // Saving is best effort: a full disk mustn't crash the arcade.
        }
    }
}

public readonly record struct MeleeStats(float Damage, int Swing, float Reach, float Arc, float Knock);
public readonly record struct RangedStats(float Damage, int Cooldown, float Speed, int Ammo);
public readonly record struct ArmourStats(float HpMul, float SpeedMul, int RollCooldown, float Regen);

public static class Gear
{
    public static readonly ItemType[][] BySlot =
    {
        new[] { ItemType.Sword, ItemType.Axe, ItemType.Dirks, ItemType.Maul },
        new[] { ItemType.Bow, ItemType.Crossbow, ItemType.Sling },
        new[] { ItemType.Leather, ItemType.Mail, ItemType.Plate, ItemType.Cloak },
        new[] { ItemType.Flare, ItemType.Mender, ItemType.Wisp, ItemType.Quake },
    };

    private static readonly Perk[][] PerksBySlot =
    {
        new[] { Perk.Leech, Perk.Chain, Perk.Burn, Perk.Crit, Perk.Swift },
        new[] { Perk.Split, Perk.Pierce, Perk.Burn, Perk.Chain, Perk.Quiver },
        new[] { Perk.Thorns, Perk.Regen, Perk.Fleet, Perk.Guard, Perk.Kin },
        Array.Empty<Perk>(),
    };

    public static Slot SlotOf(ItemType t) => t switch
    {
        <= ItemType.Maul => Slot.Melee,
        <= ItemType.Sling => Slot.Ranged,
        <= ItemType.Cloak => Slot.Armour,
        _ => Slot.Relic,
    };

    public static string Name(ItemType t) => t.ToString().ToUpperInvariant();

    public static string PerkName(Perk p) => p.ToString().ToUpperInvariant();

    /// <summary>Everything grows 13% a power level: foes by their level, items by their power.</summary>
    public static float Scale(int power) => MathF.Pow(1.13f, Math.Max(0, power - 1));

    public static MeleeStats Melee(ItemType t) => t switch
    {
        ItemType.Axe => new MeleeStats(15, 22, 9.5f, -0.25f, 2.2f),
        ItemType.Dirks => new MeleeStats(6.5f, 10, 7f, 0.3f, 0.9f),
        ItemType.Maul => new MeleeStats(24, 30, 10f, -0.15f, 3.4f),
        _ => new MeleeStats(10, 15, 8.5f, 0.05f, 1.6f),
    };

    public static RangedStats Ranged(ItemType t) => t switch
    {
        ItemType.Crossbow => new RangedStats(20, 46, 3.0f, 16),
        ItemType.Sling => new RangedStats(6, 13, 2.0f, 32),
        _ => new RangedStats(9, 20, 2.5f, 24),
    };

    public static ArmourStats Armour(ItemType t) => t switch
    {
        ItemType.Mail => new ArmourStats(1.25f, 1.0f, 40, 0),
        ItemType.Plate => new ArmourStats(1.5f, 0.9f, 50, 0),
        ItemType.Cloak => new ArmourStats(1.1f, 1.04f, 34, 0.02f),
        _ => new ArmourStats(1.0f, 1.07f, 30, 0),
    };

    /// <summary>Relic cooldown in ticks (60 a second); better relics come back sooner.</summary>
    public static int RelicCooldown(Item relic) => (int)((relic.Type switch
    {
        ItemType.Mender => 900,
        ItemType.Wisp => 720,
        ItemType.Quake => 660,
        _ => 600,
    }) * (1 - 0.15f * (int)relic.Rarity));

    public static int SalvageValue(Item i) => i.Power * (1 + (int)i.Rarity * 2) * 3;

    public static int EnchantCost(Item i) => 15 * i.Power + 10 * (int)i.Rarity;

    /// <summary>Rolls a new item for a hero of the given seat at a foe level.</summary>
    public static Item Roll(Random r, int level, int danger, Rarity least = Rarity.Common, Slot? slot = null)
    {
        var s = slot ?? (Slot)r.Next(4);
        var types = BySlot[(int)s];
        var rarity = Rarity.Common;
        var roll = r.NextDouble();
        if (roll < 0.05 + 0.02 * danger) rarity = Rarity.Epic;
        else if (roll < 0.30 + 0.05 * danger) rarity = Rarity.Rare;
        if (rarity < least) rarity = least;
        var item = new Item
        {
            Type = types[r.Next(types.Length)],
            Rarity = rarity,
            Power = Math.Max(1, level + r.Next(-1, 2) + (rarity == Rarity.Epic ? 1 : 0)),
        };
        var pool = PerksBySlot[(int)s];
        var want = pool.Length == 0 ? 0 : (int)rarity;
        while (item.Perks.Count < want)
        {
            var p = pool[r.Next(pool.Length)];
            if (!item.Perks.Contains(p)) item.Perks.Add(p);
        }
        return item;
    }
}
