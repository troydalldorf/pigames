namespace Brinepop;

// Shelf coordinates are inclusive. Each shelf has a two-pixel lip, solid on landing
// for both seats (from above for player 1, from below for upside-down player 2).
internal readonly record struct Shelf(int Left, int Y, int Right);

// The floor and ceiling both open between Gap.Left and Gap.Right: fall out of one, drop in through the other.
internal readonly record struct Gap(int Left, int Right)
{
    // Centre columns where a whole body fits through.
    internal bool Fits(float x) => x >= Left + 2 && x <= Right - 2;
}

// Where a crab starts: its centre, and +1 for walking on top of shelves or -1 for hanging beneath.
internal readonly record struct CrabStart(float X, int Y, int Gravity);

internal sealed record Grotto(string Name, Gap Gap, Shelf[] Shelves, CrabStart[] Crabs)
{
    internal const int Ceiling = 5, Floor = 58;
    // Rows from a body's centre to its feet: axolotls are 7 tall, crabs 5.
    internal const int PlayerFeet = 3, CrabFeet = 2;
    // An axolotl's centre past these is inside the floor or ceiling, so only the gap is open.
    internal const int Top = Ceiling + 1 + PlayerFeet, Bottom = Floor - 1 - PlayerFeet;
    // Centre heights past which a body has left the screen and comes back on the far side.
    internal const int WrapAbove = -4, WrapBelow = 67;

    // Where a body with this foot reach stands on (gravity +1) or hangs under (-1) a shelf.
    internal static int Landing(Shelf s, int gravity, int feet) => gravity > 0 ? s.Y - 1 - feet : s.Y + 2 + feet;
    internal static int FloorLanding(int gravity, int feet) => gravity > 0 ? Floor - 1 - feet : Ceiling + 1 + feet;

    // A room is "left-right@y" per shelf, each followed by + for a crab on top or - for one hanging
    // underneath; repeat the mark for more crabs on that face.
    private static Grotto Room(string name, int gapLeft, int gapRight, string layout)
    {
        var shelves = new List<Shelf>();
        var crabs = new List<CrabStart>();
        foreach (var token in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var end = token.LastIndexOfAny("0123456789".ToCharArray()) + 1;
            var body = token[..end];
            var marks = token[end..];
            var at = body.IndexOf('@');
            var span = body[..at].Split('-');
            var shelf = new Shelf(int.Parse(span[0]), int.Parse(body[(at + 1)..]), int.Parse(span[1]));
            shelves.Add(shelf);
            var bothFaces = marks.Contains('+') && marks.Contains('-');
            foreach (var face in new[] { 1, -1 })
            {
                var count = marks.Count(c => c == (face > 0 ? '+' : '-'));
                for (int i = 1; i <= count; i++)
                {
                    // A lone crab on each face would sit back to back; start them a third of the shelf apart.
                    var along = bothFaces && count == 1 ? (face > 0 ? 1 / 3f : 2 / 3f) : i / (count + 1f);
                    crabs.Add(new CrabStart(shelf.Left + (shelf.Right - shelf.Left) * along, Landing(shelf, face, CrabFeet), face));
                }
            }
        }
        return new Grotto(name, new Gap(gapLeft, gapRight), shelves.ToArray(), crabs.ToArray());
    }

    internal static readonly Grotto[] Rooms =
    {
        Room("HANDOFF", 27, 36, "0-20@46 13-35@36+ 29-50@25 43-63@15"),
        Room("SWITCHBACKS", 28, 37, "42-63@47 22-48@36+ 5-28@26- 0-16@16"),
        Room("CROSSING", 27, 36, "0-18@47+ 43-63@47 12-27@36 36-51@36- 18-36@25+ 42-63@15"),
        Room("LADDERS", 26, 37, "2-14@47 49-61@47 8-22@36+ 41-55@36+ 2-14@25 49-61@25 12-51@15-"),
        Room("TWIN TOWERS", 28, 35, "0-24@47+ 39-63@47+ 6-20@36 43-57@36 0-24@25- 39-63@25- 14-49@14"),
        Room("ZIGZAG", 27, 36, "0-30@48+ 33-63@40+ 0-30@32- 33-63@24+ 0-30@16-"),
        Room("FUNNEL", 26, 37, "0-22@47 41-63@47 8-26@37+ 37-55@37+ 16-47@27-- 24-39@16"),
        Room("ISLANDS", 28, 35, "4-14@48+ 49-59@48+ 20-30@42 33-43@42 4-14@34 49-59@34 14-49@26++ 8-24@16 39-55@16"),
        Room("THE WELL", 27, 36, "0-18@50+ 45-63@50+ 0-10@40 53-63@40 0-18@30- 45-63@30- 0-10@20 53-63@20 8-55@12+"),
        Room("CRISSCROSS", 26, 37, "0-26@47+ 37-63@47- 10-53@36+ 0-20@25- 43-63@25+ 15-48@15-"),
        Room("STAIRS UP", 28, 35, "0-14@50+ 12-26@43 24-38@36+ 36-50@29+ 48-63@22 30-46@14- 0-14@24-"),
        Room("STAIRS DOWN", 28, 35, "49-63@50+ 37-51@43 25-39@36+ 13-27@29+ 0-15@22 17-33@14- 49-63@24-"),
        Room("BRIDGES", 27, 36, "0-24@47+ 39-63@47+ 0-63@36+- 12-51@25+ 0-63@14-"),
        Room("HOURGLASS", 26, 37, "0-26@48+ 37-63@48+ 14-49@40- 22-41@31++ 14-49@22- 0-26@14-"),
        Room("COLUMNS", 28, 35, "6-12@50 51-57@50 6-12@41+ 51-57@41+ 6-12@32 51-57@32 6-12@23- 51-57@23- 14-49@44+ 14-49@27- 14-49@13"),
        Room("CAGE", 27, 36, "4-59@47+- 4-10@36 53-59@36 16-47@36+ 4-59@25-+ 16-47@14-"),
        Room("SPLIT LEVEL", 26, 37, "0-31@44++ 32-63@52+ 32-63@36- 0-31@28- 32-63@20+ 0-31@12"),
        Room("PILLARS", 26, 37, "0-12@48 14-24@42+ 28-35@36 39-49@42+ 51-63@48 14-24@26- 39-49@26- 28-35@20+ 0-12@14 51-63@14"),
        Room("RIPPLES", 27, 36, "0-15@49+ 24-39@49 48-63@49+ 8-27@40- 36-55@40- 0-15@31 24-39@31+ 48-63@31 8-27@22 36-55@22- 18-45@13"),
        Room("CHIMNEY", 28, 35, "0-22@50+ 41-63@50+ 16-26@40 37-47@40 0-22@30- 41-63@30- 16-26@20 37-47@20 0-22@12++ 41-63@12"),
        Room("LIBRARY", 26, 37, "3-60@48+- 3-60@38- 3-60@28+ 3-60@18-+"),
        Room("MAZE", 27, 36, "0-20@50 26-37@46+ 43-63@50 6-26@40- 37-57@40- 0-14@30+ 20-43@32 49-63@30+ 10-30@22- 33-53@22 20-43@14"),
        Room("ARENA", 28, 35, "10-53@46++ 0-6@36 57-63@36 10-53@26-- 22-41@16+"),
        Room("GAUNTLET", 27, 36, "0-24@49+ 39-63@49+ 0-24@39- 39-63@39- 10-53@30++ 0-24@21 39-63@21 20-43@12"),
        Room("DEEP END", 26, 37, "0-20@48+ 43-63@48+ 14-49@38+ 0-20@28-+ 43-63@28- 14-49@18- 24-39@11"),
    };
}

internal sealed class Axolotl
{
    internal Axolotl(int gravity) { Gravity = gravity; Respawn(); }
    internal readonly int Gravity;
    internal float X, Y, SpeedY;
    internal int Facing, Walk, Protection, Cooldown;
    // Ticks left of the foam puff at the mouth after blowing, and of the trail after a bounce.
    internal int PuffTicks, TrailTicks;
    internal bool Grounded;
    internal bool Jump, Blow;
    internal Core.Buttons Held;
    internal (bool Green, bool Blue)? Lamps;
    internal int RefreshLampsAt;

    internal bool HoldingJump => (Held & Core.Buttons.Green) != 0;

    internal void Respawn()
    {
        X = Gravity > 0 ? 7 : 56;
        Y = Gravity > 0 ? Grotto.Bottom : Grotto.Top;
        Facing = Gravity;
        SpeedY = 0;
        Grounded = true;
        Protection = 60;
        Cooldown = 0;
        PuffTicks = TrailTicks = 0;
        Jump = Blow = false;
    }
}

internal sealed class Crab
{
    internal Crab(CrabStart start) : this(start.X, start.Y, start.Gravity) { }
    internal Crab(float x, float y, int gravity)
    {
        X = x; Y = y; Gravity = gravity;
        Direction = gravity;
        Grounded = true;
    }
    internal readonly int Gravity;
    internal float X, Y, SpeedY;
    internal int Direction, ThinkIn, JumpCooldown;
    internal bool Trapped, Grounded, Angry;

    // Out of a bubble it gave up on: free where the bubble was, and furious.
    internal void BreakOut(float x, float y)
    {
        X = x; Y = y; SpeedY = 0;
        Trapped = false;
        Grounded = false;
        Angry = true;
        ThinkIn = 0;
    }
}

// The hurry-up: a whirlpool that drifts through anything toward the nearest axolotl.
internal sealed class Undertow
{
    internal Undertow(float x, float y) { X = x; Y = y; }
    internal float X, Y;
    internal int Age;
}

// One run of pops set off by a single touch. Each crab it frees is worth double the last.
internal sealed class Chain
{
    internal Chain(Axolotl popper) { Popper = popper; }
    internal readonly Axolotl Popper;
    internal int Crabs;
}

internal sealed class Bubble
{
    // Ticks a fresh bubble flies sideways before it starts to float.
    internal const int ShotTicks = 14;
    // An empty bubble lasts this long, a crab stays caught this long.
    internal const int EmptyLife = 180, HoldTicks = 150;

    internal Bubble(Axolotl owner)
    {
        Owner = owner;
        Direction = owner.Facing;
        X = Math.Clamp(owner.X + 5 * Direction, 3, 60);
        Y = owner.Y;
    }
    internal readonly Axolotl Owner;
    internal readonly int Direction;
    internal float X, Y;
    internal int Age, TrappedTicks, Flash;
    internal bool ClearedShooter;
    internal Crab? Catch;
    // Ticks until this bubble bursts as part of a chain, or -1 while it is whole.
    internal int PopIn = -1;
    internal Chain? Chain;

    internal bool Floating => Catch != null || Age > ShotTicks;
    internal bool Expiring => Catch != null ? TrappedTicks >= HoldTicks - 30 : Age >= EmptyLife - 30;
}

internal sealed class Pearl
{
    internal Pearl(float x, float y, int value) { X = x; Y = y; Value = value; }
    internal const int Life = 150;
    internal readonly float X, Y;
    internal readonly int Value;
    internal int Age;
}
