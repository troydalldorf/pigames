using static GearWorks.Wheel;
using static GearWorks.Deck;
using static GearWorks.Machine;

namespace GearWorks;

public static class Workshop
{
    private static Mount M(int x, int y, Wheel wheel) => new(x, y, MountKind.Motor, wheel, wheel);
    private static Mount I(int x, int y, Wheel solution, Wheel initial = Empty, Deck deck = Front,
        Choices choices = Choices.All) => new(x, y, MountKind.Idler, initial, solution, choices, deck);
    private static Mount O(int x, int y, Wheel solution, int n, int d = 1, Machine machine = Flywheel,
        Deck deck = Front, bool editable = false, Wheel initial = Empty) => new(x, y, MountKind.Output,
            editable ? initial : solution, solution, editable ? Choices.All : Choices.Fixed, deck,
            Target: new Ratio(n, d), Machine: machine);
    private static Mount C(int x, int y, Wheel front, Wheel rear) => new(x, y, MountKind.Compound, front, front,
        Rear: rear);

    /// <summary>The authored solution is a physical arrangement, not a forced route. The solver
    /// accepts any non-jammed transmission that drives every machine at its specified ratio.</summary>
    public static IReadOnlyList<GearLevel> Levels { get; } = Array.AsReadOnly(new[]
    {
        new GearLevel("FIRST MESH", "FIT A GEAR",
            M(20,32,Medium), I(28,32,Medium, choices: Choices.Empty | Choices.Small | Choices.Medium), O(36,32,Medium,1)),
        new GearLevel("REVERSE", "GEARS REVERSE",
            M(16,32,Medium), I(24,32,Medium), I(32,32,Medium), O(40,32,Medium,-1, machine:Piston)),
        new GearLevel("SPEED UP", "SMALL IS FAST",
            M(16,32,Large), I(26,32,Medium), O(32,32,Small,3,machine:Dynamo,editable:true)),
        new GearLevel("REDUCTION", "BIG IS SLOW",
            M(15,32,Small), I(23,32,Large), O(35,32,Large,1,3,Piston)),
        new GearLevel("CORNER DRIVE", "TURN THE CORNER",
            M(16,43,Medium), I(24,43,Medium), I(24,35,Medium), I(24,27,Medium), O(32,27,Medium,1), I(40,43,Empty)),
        new GearLevel("JAM RELEASE", "ODD LOOP LOCKS",
            M(14,25,Small), I(20,25,Medium,Medium), I(14,33,Empty,Large), O(28,25,Medium,1,2,Dynamo)),
        new GearLevel("TWIN DRIVE", "TWO MACHINES",
            M(28,31,Medium), I(20,31,Medium), O(14,31,Small,2,machine:Dynamo),
            I(36,31,Medium), O(46,31,Large,2,3,Piston)),
        new GearLevel("SWITCH YARD", "CLEAR THE JAM",
            M(10,32,Large), I(20,32,Medium,Large), I(26,32,Small), I(32,32,Medium,Small),
            O(42,32,Large,1,machine:Flywheel), I(20,26,Empty,Large)),
        new GearLevel("POWER HOUSE", "POWER ALL FOUR",
            M(28,30,Large), O(28,20,Medium,-3,2,Dynamo,editable:true), I(18,30,Medium), O(12,30,Small,3,machine:Dynamo),
            I(38,30,Medium), O(48,30,Large,1,machine:Piston), I(28,40,Medium), O(28,48,Medium,3,2,Flywheel)),
        new GearLevel("TWO DECKS", "BRASS TO BLUE",
            M(14,32,Medium), I(22,32,Medium), C(30,32,Medium,Small), I(36,32,Medium,deck:Rear),
            O(44,32,Medium,1,2,Piston,Rear)),
        new GearLevel("OVERDRIVE", "COMPOUND SHAFT",
            M(12,32,Large), C(22,32,Medium,Large), I(30,32,Small,deck:Rear), O(34,32,Small,-9,2,Dynamo,Rear,editable:true)),
        new GearLevel("CROSS SHAFT", "CHANGE DECKS",
            M(12,20,Medium), I(20,20,Medium), C(28,20,Medium,Large), I(28,30,Medium,deck:Rear),
            C(28,40,Small,Large), I(34,40,Medium), O(44,40,Large,1,3,Piston),
            O(38,20,Medium,-3,2,Dynamo,Rear,editable:true)),
        new GearLevel("DUAL CIRCUIT", "MATCH SPEEDS",
            M(14,32,Medium), C(22,32,Medium,Large), I(32,32,Medium,deck:Rear), O(38,32,Small,-3,machine:Dynamo,deck:Rear,editable:true),
            I(22,40,Medium), O(32,40,Large,-2,3,Piston,editable:true)),
        new GearLevel("FOUNDRY", "ALL MACHINES GO",
            M(12,34,Large), I(22,34,Medium), C(30,34,Medium,Medium), I(38,34,Medium),
            O(48,34,Large,1,machine:Flywheel), I(30,24,Large,deck:Rear),
            O(30,16,Small,3,machine:Dynamo,deck:Rear,editable:true),
            I(30,44,Large,deck:Rear), O(38,44,Small,3,machine:Piston,deck:Rear,editable:true)),
    });
}
