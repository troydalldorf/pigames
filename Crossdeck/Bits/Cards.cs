namespace Crossdeck.Bits;

/// <summary>What a card is for, which sets its icon colour: red attack, blue block, gold partner.</summary>
public enum Kind { Attack, Block, Partner }

/// <summary>What a card is aimed at. Enemy cards need a target; the rest don't.</summary>
public enum Aim { Enemy, Self, Ally, AllEnemies, Both }

/// <summary>The two heroes. Ember sits in seat 0 (the near edge), the Warden in seat 1 (across the box).</summary>
public enum HeroKind { Ember, Warden }

/// <summary>A card in a deck: which card, and whether it has been upgraded at a rest site.</summary>
public readonly record struct CardRef(string Id, bool Up = false)
{
    public CardDef Def => Cards.Get(Id);
    public int Value => Def.V + (Up ? Def.UpV : 0);
    public int Cost => Math.Max(0, Def.Cost - (Up ? Def.UpCost : 0));
}

/// <summary>
/// One card. <paramref name="V"/> is its main number; an upgrade adds <paramref name="UpV"/> to it
/// and/or takes <paramref name="UpCost"/> off the cost. Text is at most 4 lines of 10 characters, in
/// the 3x5 font, with {v} standing for the (upgraded) value. <paramref name="Label"/> overrides the
/// number printed on the card face ("X2", "{v}X"); an empty label prints nothing.
/// </summary>
public sealed record CardDef(string Id, string Name, int Cost, Kind Kind, Aim Aim, string Icon, int V, string[] Text,
    int UpV = 0, int UpCost = 0, int Hits = 1, string? Label = null)
{
    public string Line(int i, bool up) => Text[i].Replace("{v}", (V + (up ? UpV : 0)).ToString());

    public string Face(bool up, int dynamic = -1)
    {
        var v = (V + (up ? UpV : 0)).ToString();
        if (Label != null) return Label.Replace("{v}", v);
        return dynamic >= 0 ? dynamic.ToString() : v;
    }
}

public static class Cards
{
    private static readonly Dictionary<string, CardDef> All = new();

    private static void Add(CardDef c) => All[c.Id] = c;

    static Cards()
    {
        // Shared starters.
        Add(new("jab", "JAB", 1, Kind.Attack, Aim.Enemy, "sword", 6, new[] { "DEAL {v}", "DAMAGE" }, UpV: 3));
        Add(new("brace", "BRACE", 1, Kind.Block, Aim.Self, "shield", 5, new[] { "GAIN {v}", "BLOCK" }, UpV: 3));

        // Ember: fire, burn and setting up the Warden.
        Add(new("kindle", "KINDLE", 1, Kind.Attack, Aim.Enemy, "flame", 4, new[] { "BURN {v}", "IT HURTS", "EACH TURN" }, UpV: 2));
        Add(new("flurry", "FLURRY", 1, Kind.Attack, Aim.Enemy, "swords", 3, new[] { "HIT {v}", "3 TIMES" }, UpV: 1, Hits: 3, Label: "{v}X"));
        Add(new("mark", "MARK", 1, Kind.Partner, Aim.Enemy, "target", 0, new[] { "ALLY NEXT", "HIT ON IT", "DEALS", "DOUBLE" }, UpCost: 1, Label: "X2"));
        Add(new("inferno", "INFERNO", 2, Kind.Attack, Aim.Enemy, "blast", 14, new[] { "DEAL {v}", "DAMAGE" }, UpV: 5));
        Add(new("cinders", "CINDERS", 1, Kind.Attack, Aim.AllEnemies, "embers", 2, new[] { "BURN {v} ON", "ALL FOES" }, UpV: 1));
        Add(new("spark", "SPARK", 1, Kind.Partner, Aim.Ally, "bolt", 2, new[] { "ALLY", "GETS {v}", "ENERGY" }, UpCost: 1));
        Add(new("flick", "FLICK", 0, Kind.Attack, Aim.Enemy, "dart", 3, new[] { "DEAL {v}", "DRAW 1" }, UpV: 2));
        Add(new("backdraft", "BACKDRAFT", 1, Kind.Attack, Aim.Enemy, "boom", 0, new[] { "DEAL ITS", "BURN X2", "AS DAMAGE" }, UpCost: 1, Label: ""));
        Add(new("wildfire", "WILDFIRE", 2, Kind.Attack, Aim.AllEnemies, "embers", 5, new[] { "BURN {v} ON", "ALL FOES" }, UpV: 2));
        Add(new("heatwave", "HEATWAVE", 1, Kind.Attack, Aim.AllEnemies, "wave", 4, new[] { "DEAL {v} TO", "ALL FOES" }, UpV: 2));
        Add(new("blaze", "BLAZE", 1, Kind.Attack, Aim.Enemy, "flame", 7, new[] { "DEAL {v}", "+4 IF IT", "BURNS" }, UpV: 3));
        Add(new("firewall", "FIREWALL", 1, Kind.Partner, Aim.Both, "wall", 4, new[] { "YOU AND", "ALLY GAIN", "{v} BLOCK" }, UpV: 2));
        Add(new("combust", "COMBUST", 2, Kind.Attack, Aim.Enemy, "boom", 22, new[] { "DEAL {v}", "LOSE 3 HP" }, UpV: 6));
        Add(new("stoke", "STOKE", 1, Kind.Attack, Aim.Enemy, "embers", 0, new[] { "DOUBLE", "ITS BURN" }, UpCost: 1, Label: "X2"));

        // Warden: block, protecting Ember, and feeding her cards.
        Add(new("cover", "COVER", 1, Kind.Partner, Aim.Ally, "shield", 7, new[] { "ALLY", "GAINS {v}", "BLOCK" }, UpV: 3));
        Add(new("bash", "BASH", 1, Kind.Attack, Aim.Enemy, "bash", 0, new[] { "DEAL YOUR", "BLOCK AS", "DAMAGE" }, UpCost: 1));
        Add(new("taunt", "TAUNT", 1, Kind.Block, Aim.Self, "taunt", 4, new[] { "FOES HIT", "ONLY YOU", "THIS TURN", "+{v} BLOCK" }, UpV: 3));
        Add(new("relay", "RELAY", 0, Kind.Partner, Aim.Ally, "arrow", 1, new[] { "PASS A", "CARD TO", "ALLY", "DRAW {v}" }, UpV: 1, Label: ""));
        Add(new("bulwark", "BULWARK", 2, Kind.Block, Aim.Self, "shield", 12, new[] { "GAIN {v}", "BLOCK" }, UpV: 4));
        Add(new("rally", "RALLY", 2, Kind.Partner, Aim.Ally, "heart", 8, new[] { "ALLY HEALS", "{v} OR GETS", "BACK UP" }, UpV: 4));
        Add(new("shove", "SHOVE", 1, Kind.Attack, Aim.Enemy, "bash", 5, new[] { "DEAL {v}", "GAIN {v}", "BLOCK" }, UpV: 2));
        Add(new("bastion", "BASTION", 2, Kind.Partner, Aim.Both, "wall", 10, new[] { "YOU AND", "ALLY GAIN", "{v} BLOCK" }, UpV: 3));
        Add(new("spikes", "SPIKES", 1, Kind.Block, Aim.Self, "spikes", 3, new[] { "FOES THAT", "HIT YOU", "TAKE {v}", "THIS TURN" }, UpV: 2));
        Add(new("anchor", "ANCHOR", 1, Kind.Block, Aim.Self, "anchor", 6, new[] { "GAIN {v}", "BLOCK. IT", "STAYS NEXT", "TURN" }, UpV: 3));
        Add(new("shieldwall", "SHIELDWALL", 2, Kind.Partner, Aim.Ally, "wall", 14, new[] { "ALLY", "GAINS {v}", "BLOCK" }, UpV: 4));
        Add(new("guard", "GUARD", 0, Kind.Block, Aim.Self, "shield", 3, new[] { "GAIN {v}", "BLOCK" }, UpV: 2));
        Add(new("rouse", "ROUSE", 1, Kind.Partner, Aim.Ally, "cards", 2, new[] { "ALLY", "DRAWS {v}" }, UpV: 1));
        Add(new("pincer", "PINCER", 1, Kind.Attack, Aim.Enemy, "swords", 7, new[] { "DEAL {v}", "X2 IF ALLY", "HIT IT", "THIS TURN" }, UpV: 2));
    }

    public static CardDef Get(string id) => All[id];
    public static IEnumerable<CardDef> Every => All.Values;

    public static readonly string[][] Starter =
    {
        new[] { "jab", "jab", "jab", "jab", "brace", "brace", "brace", "kindle", "flurry", "mark" },
        new[] { "jab", "jab", "jab", "brace", "brace", "brace", "cover", "cover", "bash", "taunt", "relay" },
    };

    /// <summary>Cards each hero can be offered as rewards and in shops.</summary>
    public static readonly string[][] Pool =
    {
        new[] { "inferno", "cinders", "spark", "flick", "backdraft", "wildfire", "heatwave", "blaze", "firewall", "combust", "stoke", "kindle", "flurry", "mark" },
        new[] { "bulwark", "rally", "shove", "bastion", "spikes", "anchor", "shieldwall", "guard", "rouse", "pincer", "cover", "bash", "taunt", "relay" },
    };

    public static readonly string[] HeroName = { "EMBER", "WARDEN" };
}

/// <summary>A charm: a relic the team shares for the rest of the run.</summary>
public sealed record CharmDef(string Id, string Name, string Icon, string[] Text);

public static class Charms
{
    public static readonly CharmDef[] All =
    {
        new("coin", "TWIN COIN", "coin", new[] { "1ST CARD EACH", "OF YOU PLAYS", "COSTS 0" }),
        new("tether", "TETHER", "link", new[] { "BLOCK ON ONE", "OF YOU GIVES", "THE OTHER +2" }),
        new("bell", "ECHO BELL", "bell", new[] { "CROSSFIRE", "GIVES +6", "NOT +3" }),
        new("lantern", "LANTERN", "lamp", new[] { "FIGHTS START", "WITH BURN 3", "ON ALL FOES" }),
        new("flask", "IRON FLASK", "flask", new[] { "HEAL 4 EACH", "AFTER A FIGHT" }),
        new("whetstone", "WHETSTONE", "sword", new[] { "JAB DEALS +3" }),
        new("hearth", "HEARTH", "rest", new[] { "RESTING HEALS", "45% NOT 30%" }),
        new("plug", "SPARK PLUG", "bolt", new[] { "+1 ENERGY ON", "THE 1ST TURN", "OF A FIGHT" }),
        new("satchel", "SATCHEL", "cards", new[] { "DRAW 6 ON", "THE 1ST TURN", "OF A FIGHT" }),
    };

    public static CharmDef Get(string id) => All.First(c => c.Id == id);
}
