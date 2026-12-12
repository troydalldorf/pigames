namespace LastOrders.Bits;

/// <summary>One tick's controller state: the stick and the three play buttons.</summary>
public struct Pad
{
    public bool L, R, U, D, Green, Blue, Red;
}

public sealed record Hotspot(string Id, string Name, int X0, int X1, int Y0, int Y1, Func<World, bool>? Hide = null);

public sealed class Particle
{
    public float X, Y, Vx, Vy, Life;
    public string C = "#ffffff";
    /// <summary>0 a dot, 1 a snore Z, 2 a music note, 3 a two-pixel streak.</summary>
    public int Kind;
}

public sealed class Floater
{
    public float X, Y, T;
    public string S = "", C = "#ffd23f";
}

/// <summary>An item arcing into Pim's pocket (Back 0), spat back at him (1), or Pim's hat burped out (2).</summary>
public sealed class Flyer
{
    public string K = "";
    public float X0, Y0, T;
    public int Back;
}

/// <summary>A message in the bar: pages of two 16-character lines that type out.</summary>
public sealed class Message
{
    public List<(string A, string B)> Pages = new();
    public int I;
    public float T, Ch;
    public string Who = "pim";
    public bool Hold;
    public string Text => Pages[I].A + Pages[I].B;
    public bool Typed => Ch >= Text.Length;
    public bool Last => I == Pages.Count - 1;
}

public sealed class Death
{
    public string Kind = "", Line = "";
    public float T, X, Y;
    public bool Burped;
}

public sealed class Gesture
{
    public string Kind = "";
    public float T, Dur;
    public bool High;
    public Hotspot Spot = null!;
}

public sealed class Iris
{
    public float T, Nx;
    public int To;
    public bool Switched;
}

/// <summary>
/// The whole of Last Orders' episode-one prototype as state and rules, with no drawing: three rooms
/// (kitchen, dining room, airlock), the verb ring, pockets, typed messages, comic deaths that rewind,
/// tips and the hint bell. <see cref="Step"/> advances one 60th of a second. Sounds go out by name
/// through <see cref="Sound"/>; the game turns them into chip sounds.
/// </summary>
public sealed class World
{
    public const int RH = 50;
    public const float Dt = 1 / 60f;
    public const int MaxTips = 24;
    public static readonly string[] Verbs = { "LOOK", "TAKE", "USE", "TALK" };
    public static readonly string[] RoomNames = { "KITCHEN", "DINING ROOM", "AIRLOCK" };

    public static readonly Dictionary<string, string> ItemNames = new()
    {
        ["spat"] = "SPATULA", ["sauce"] = "NOVA SAUCE", ["patty"] = "ICE PATTY", ["cooked"] = "PATTY",
        ["burger"] = "NOVA BURGER", ["card"] = "KEYCARD", ["suit"] = "SPACE SUIT",
    };

    public const string Intro = "I'M PIM, COOK AT THE GREASY MOON. GLORBS TOOK THE DINER. OUT VIA THE AIRLOCK!";

    public static readonly Hotspot[][] Spots =
    {
        new Hotspot[]
        {
            new("fryer", "FRYER", 3, 13, 21, 31),
            new("grill", "GRILL", 16, 29, 19, 31),
            new("spat", "SPATULA", 30, 32, 9, 17, w => w.Got.Contains("spat")),
            new("sauce", "NOVA SAUCE", 37, 42, 6, 12, w => w.Got.Contains("sauce")),
            new("freezer", "FREEZER", 46, 56, 4, 31),
            new("kdoor", "DINING ROOM", 59, 63, 8, 31),
        },
        new Hotspot[]
        {
            new("trucker", "TRUCKER", 6, 15, 12, 22),
            new("window", "WINDOW", 18, 30, 4, 16),
            new("juke", "JUKEBOX", 33, 40, 11, 31),
            new("glorb", "GLORB", 44, 56, 22, 34, w => w.GlorbGone || w.Fed != null),
            new("adoor", "AIRLOCK", 54, 63, 11, 31, w => !w.GlorbGone),
        },
        new Hotspot[]
        {
            new("locker", "LOCKER", 3, 13, 5, 31),
            new("button", "BUTTON", 21, 29, 19, 27),
            new("hatch", "HATCH", 39, 62, 4, 31),
        },
    };

    public readonly Random Rng;
    public Action<string>? Sound;

    public int Room;
    public float X = 6, Y = 44;
    public int Face = 1;
    public readonly List<string> Inv = new();
    public int Verb;
    public string? Item;
    public int Tips, Hints, Deaths;
    public float T;
    public Message? Msg;
    public Death? Dead;
    public bool Won, Finished;
    public float Wt;
    public bool InvOpen;
    public int Cur;
    public int Grill;
    public float GrillAt;
    public float Walk, Idle;
    public int WalkF;
    public float Banner = 2;
    public readonly HashSet<string> Got = new();
    public float Gx = 50, Hatch, Shake, Flash, Rew;
    public readonly List<Particle> Parts = new();
    public readonly List<Floater> Floats = new();
    public readonly List<Flyer> Fly = new();
    public Gesture? Anim;
    public Iris? Iris;
    public float BotX = -10, BotNext = 3;
    public int BotD = 1;
    public float? Star;

    // Story flags.
    public bool HasPatty, Growled, Juke, GlorbGone, Puddle, LockerOpen, Suited;
    public float? Freezer, Fed, GrowlAt, LockerAt, Pressed, SpitAt, SuitAt;

    public Pad Held;
    private Pad prev;
    private bool blueMoved;
    private readonly List<(float At, string Name)> later = new();

    public World(int seed = 1)
    {
        Rng = new Random(seed);
        Say(Intro);
    }

    private float Rnd() => (float)Rng.NextDouble();

    // ---------- Messages ----------

    public static List<string> Wrap(string s)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var w in s.Split(' '))
        {
            if (w == "|")
            {
                if (line.Length > 0) lines.Add(line);
                line = "";
                continue;
            }
            var joined = (line + " " + w).Trim();
            if (joined.Length > 16)
            {
                lines.Add(line);
                line = w;
            }
            else line = joined;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    public void Say(string s, string who = "pim", bool hold = false)
    {
        var lines = Wrap(s);
        var m = new Message { Who = who, Hold = hold };
        for (var i = 0; i < lines.Count; i += 2) m.Pages.Add((lines[i], i + 1 < lines.Count ? lines[i + 1] : ""));
        if (m.Pages.Count == 0) m.Pages.Add(("", ""));
        Msg = m;
    }

    private static float PageTime(string s) => Math.Max(1.4f, 0.6f + s.Length * 0.075f);

    /// <summary>Green on a message: finish typing, else turn the page, else close it. True at the end of a held message.</summary>
    private bool SkipMsg()
    {
        var m = Msg!;
        if (!m.Typed)
        {
            m.Ch = 99;
            return false;
        }
        if (!m.Last)
        {
            m.I++;
            m.T = 0;
            m.Ch = 0;
            return false;
        }
        if (!m.Hold) Msg = null;
        return m.Hold;
    }

    // ---------- Helpers ----------

    private void Play(string name, float delay = 0)
    {
        if (delay <= 0) Sound?.Invoke(name);
        else later.Add((T + delay, name));
    }

    private void Tip(string key, int n)
    {
        if (!Got.Add(key)) return;
        Tips += n;
        Floats.Add(new Floater { X = X + 2, Y = Y - 14, S = "+$" + n, C = "#ffd23f" });
        Play("tip", 0.12f);
    }

    private void Give(string k, float fx, float fy)
    {
        if (!Inv.Contains(k)) Inv.Add(k);
        Fly.Add(new Flyer { K = k, X0 = fx, Y0 = fy });
        Play("pick");
    }

    private void Drop(string k)
    {
        Inv.Remove(k);
        if (Item == k) Item = null;
    }

    public void Puff(float x, float y, int n, string c, float spread, float up = 0, float life = 0.6f, int kind = 0)
    {
        for (var i = 0; i < n; i++)
            Parts.Add(new Particle
            {
                X = x, Y = y, Vx = (Rnd() - 0.5f) * spread, Vy = (Rnd() - 0.5f) * spread - up,
                Life = life + Rnd() * 0.6f, C = c, Kind = kind,
            });
    }

    private void Die(string kind, string line)
    {
        Dead = new Death { Kind = kind, Line = line, X = X, Y = Y };
        Deaths++;
        Flash = 0.12f;
        Msg = null;
        Item = null;
        InvOpen = false;
        Play(kind switch { "pop" => "klax", "pretzel" => "growl", "absorb" => "glorb", _ => "fizz" });
        Play("die", kind == "pop" ? 0.7f : 0.9f);
    }

    public IEnumerable<Hotspot> Visible => Spots[Room].Where(h => h.Hide == null || !h.Hide(this));

    /// <summary>The hotspot Pim can reach: within 4 pixels of its sides, the nearest edge first.</summary>
    public Hotspot? Near()
    {
        var hx = X + 2;
        Hotspot? best = null;
        var bd = float.MaxValue;
        foreach (var h in Visible)
        {
            if (hx < h.X0 - 4 || hx > h.X1 + 4) continue;
            var edge = hx < h.X0 ? h.X0 - hx : hx > h.X1 ? hx - h.X1 : 0;
            var d = edge * 10 + Math.Abs(hx - (h.X0 + h.X1) / 2f) / 10;
            if (d < bd)
            {
                bd = d;
                best = h;
            }
        }
        return best;
    }

    public float FreezerOpen()
    {
        if (Freezer is not { } at) return 0;
        var k = T - at;
        return k < 0.3f ? k / 0.3f : k < 1.4f ? 1 : Math.Max(0, 1 - (k - 1.4f) / 0.3f);
    }

    public bool TruckerAwake => Dead?.Kind == "pretzel" || (GrowlAt is { } g && T - g < 1.2f);

    // ---------- Actions ----------

    private void Act(Hotspot h)
    {
        var v = Item != null ? "USE" : Verbs[Verb];
        var it = Item;
        switch (h.Id)
        {
            case "fryer":
                if (v == "LOOK") { Say("THE FRYER. 400 DEGREES OF NOPE."); return; }
                if (v == "TALK") { Say("IT BUBBLES RUDELY."); return; }
                if (it != null) { Say("FRIES ONLY. HOUSE RULES."); return; }
                Die("fry", "DEEP FRIED. | EXTRA CRISP.");
                return;

            case "grill":
                if (v == "LOOK")
                {
                    Say(new[] { "A HOT GRILL. EMPTY.", "IT IS THAWING. SLOWLY.", "A PLAIN PATTY. NEEDS KICK.", "THE NOVA BURGER. IT GLOWS." }[Grill]);
                    return;
                }
                if (v == "TALK") { Say("I HUM TO IT. IT SIZZLES."); return; }
                if (it == "patty")
                {
                    Drop("patty");
                    Grill = 1;
                    GrillAt = T;
                    Tip("cook", 2);
                    Play("hiss");
                    Puff(23, 19, 10, "#c8d0dc", 10, 8);
                    Say("SIZZLE! GIVE IT A MOMENT.");
                    return;
                }
                if (it == "cooked")
                {
                    Drop("cooked");
                    Grill = 2;
                    Play("hiss");
                    Say("BACK ON THE GRILL.");
                    return;
                }
                if (it == "sauce")
                {
                    if (Grill != 2) { Play("bad"); Say("NOTHING TO SAUCE YET."); return; }
                    Drop("sauce");
                    Grill = 3;
                    Tip("burger", 3);
                    Puff(23, 19, 18, "#ff6020", 22, 8);
                    Shake = 0.25f;
                    Play("boing");
                    Say("ONE DROP. IT GLOWS RED!");
                    return;
                }
                if (v == "TAKE" || it == "spat")
                {
                    if (Grill == 0) { Say("TOO HOT TO HUG."); return; }
                    if (Grill == 1) { Say("STILL FROZEN INSIDE."); return; }
                    var k = Grill == 3 ? "burger" : "cooked";
                    Give(k, 22, 20);
                    Grill = 0;
                    Say(k == "burger" ? "NOVA BURGER. DO NOT LICK." : "A PLAIN PATTY. BLAND.");
                    return;
                }
                Say(it != null ? "IT'S A GRILL, NOT A BIN." : "PUT SOMETHING ON IT FIRST.");
                return;

            case "spat":
                if (v == "LOOK") { Say("A SPATULA. FLAT AND PROUD."); return; }
                if (v == "TAKE") { Give("spat", 31, 14); Tip("spat", 1); Say("GOT THE SPATULA."); return; }
                Say(v == "TALK" ? "IT SAYS NOTHING. FLATLY." : "TAKE IT FIRST.");
                return;

            case "sauce":
                if (v == "LOOK") { Say("NOVA SAUCE. NINE MILLION HEAT."); return; }
                if (v == "TAKE") { Give("sauce", 40, 9); Tip("sauce", 1); Say("GOT NOVA SAUCE. CAREFUL."); return; }
                Say(v == "TALK" ? "IT HISSES BACK." : "TAKE IT FIRST.");
                return;

            case "freezer":
                if (v == "LOOK") { Say("THE WALK-IN FREEZER. HUMMING."); return; }
                if (v == "TALK") { Say("IT HUMS BACK, OFF KEY."); return; }
                if (it != null) { Say("NOT THAT KIND OF FREEZER."); return; }
                Freezer = T;
                Play("open");
                if (HasPatty) { Say("ONLY ICE LEFT."); return; }
                HasPatty = true;
                Give("patty", 50, 18);
                Tip("patty", 1);
                Say("A FROZEN PATTY. HARD AS A HULL.");
                return;

            case "kdoor":
                Say(v == "LOOK" ? "TO THE DINING ROOM." : "JUST WALK THROUGH.");
                return;

            case "trucker":
                if (v == "LOOK") { Say(Got.Contains("card") ? "STILL ASLEEP. SNORES IN C." : "BIG TRUCKER, ASLEEP. KEYCARD IN HIS POCKET."); return; }
                if (v == "TALK") { Say("ZZZ... MORE PIE... ZZZ", "trucker"); return; }
                if (Got.Contains("card")) { Say("LET HIM SLEEP."); return; }
                if (it == "spat") { Give("card", 13, 20); Tip("card", 3); Say("FLIPPED IT OUT LIKE A PANCAKE."); return; }
                if (it != null) { Say("HE SNORES AT IT.", "trucker"); return; }
                if (v == "TAKE" && !Growled)
                {
                    Growled = true;
                    GrowlAt = T;
                    Play("growl");
                    Say("GRRRR... | BETTER NOT.", "trucker");
                    return;
                }
                if (v == "TAKE") { Die("pretzel", "HE WOKE UP. | I'M A PRETZEL."); return; }
                Say("HE SHIFTS AND SNORES.");
                return;

            case "window":
                Say(v == "LOOK" ? "THE GAS GIANT ZOOB. STILL UGLY." : "NICE VIEW. NO.");
                return;

            case "juke":
                if (v == "LOOK") { Say("ONE SONG. ALWAYS POLKA."); return; }
                if (it != null) { Say("IT TAKES COINS. ONLY COINS."); return; }
                Juke = !Juke;
                Tip("juke", 1);
                Say(Juke ? "SPACE POLKA! I CAN NOT HELP IT." : "BLESSED SILENCE.");
                return;

            case "glorb":
                if (v == "LOOK") { Say("A GLORB. JELLY. HUNGRY. GUARDING THE AIRLOCK."); return; }
                if (v == "TALK") { Play("glorb"); Say("FEED ME. SPICY. | NO PASS.", "glorb"); return; }
                if (v == "TAKE" && it == null) { Die("absorb", "IT TOOK ME. | I'M PART GLORB."); return; }
                if (it == "patty") { Spit("patty"); Say("PTOO! TOO COLD.", "glorb"); return; }
                if (it == "cooked") { Spit("cooked"); Say("PTOO! BLAND! WANT SPICY.", "glorb"); return; }
                if (it == "sauce") { Say("NOT A DRINK.", "glorb"); return; }
                if (it == "burger")
                {
                    Drop("burger");
                    Fed = T;
                    Tip("glorb", 5);
                    Play("gulp");
                    Play("hiss", 0.7f);
                    Say("HOT HOT HOT! | WATER!!", "glorb");
                    return;
                }
                Say("IT JIGGLES. THAT IS ALL.");
                return;

            case "adoor":
                Say(v == "LOOK" ? "TO THE AIRLOCK." : "JUST WALK THROUGH.");
                return;

            case "locker":
                if (v == "LOOK")
                {
                    Say(LockerOpen ? (Got.Contains("suit") ? "EMPTY. SMELLS OF FEET." : "A SPACE SUIT. MY SIZE. ISH.") : "SUIT LOCKER. NEEDS A KEYCARD.");
                    return;
                }
                if (v == "TALK") { Say("OPEN SESAME? | NOTHING."); return; }
                if (it == "card")
                {
                    if (LockerOpen) { Say("ALREADY OPEN."); return; }
                    LockerOpen = true;
                    LockerAt = T;
                    Drop("card");
                    Tip("locker", 2);
                    Play("open");
                    Puff(11, 19, 8, "#5ff08a", 10);
                    Say("BEEP. IT SWINGS OPEN.");
                    return;
                }
                if (it != null) { Say("IT NEEDS A KEYCARD."); return; }
                if (!LockerOpen) { Play("bad"); Say("LOCKED. A CARD SLOT BLINKS."); return; }
                if (Got.Contains("suit")) { Say("EMPTY NOW."); return; }
                Give("suit", 8, 18);
                Tip("suit", 1);
                Say("GOT THE SUIT. RED TO WEAR IT.");
                return;

            case "button":
                if (v == "LOOK") { Say("OPENS THE OUTER HATCH."); return; }
                if (v == "TALK") { Say("PRETTY PLEASE? | IT WAITS."); return; }
                if (it != null) { Say("JUST PRESS IT."); return; }
                Pressed = T;
                if (!Suited) { Die("pop", "NO SUIT. | NOW A POPSICLE."); return; }
                Won = true;
                Wt = 0;
                Tip("exit", 3);
                Play("klax");
                return;

            case "hatch":
                Say(v == "LOOK" ? "STARS. AND A GLORB SHIP, DOCKED." : "SEALED. TRY THE BUTTON.");
                return;
        }
        Say(v switch { "LOOK" => "NOTHING SPECIAL.", "TAKE" => "I CAN'T TAKE THAT.", "USE" => "NOTHING HAPPENS.", _ => "IT DOESN'T ANSWER." });
    }

    private void Spit(string k)
    {
        SpitAt = T;
        Fly.Add(new Flyer { K = k, X0 = Gx, Y0 = 28, Back = 1 });
        Play("spit");
    }

    /// <summary>The hint bell: the next step, for $1 of tips (free once the tips are gone).</summary>
    public string? Hint()
    {
        if (Dead != null || Won) return null;
        bool Has(string k) => Inv.Contains(k);
        string h;
        if (Fed == null)
        {
            if (Has("burger")) h = "FEED THE BURGER TO THE GLORB.";
            else if (Grill == 3) h = "TAKE THE BURGER OFF THE GRILL.";
            else if (Grill == 2) h = Has("sauce") ? "USE THE SAUCE ON THE GRILL." : "GRAB THE SAUCE ON THE SHELF.";
            else if (Has("cooked")) h = "PUT THE PATTY BACK ON THE GRILL.";
            else if (Grill == 1) h = "WAIT FOR THE DING.";
            else if (Has("patty")) h = "USE THE PATTY ON THE GRILL.";
            else h = "GLORBS LOVE SPICY. TRY THE FREEZER.";
        }
        else if (!Got.Contains("card")) h = Has("spat") ? "USE THE SPATULA ON THE TRUCKER." : "A SPATULA HANGS IN THE KITCHEN.";
        else if (!LockerOpen) h = "USE THE KEYCARD ON THE LOCKER.";
        else if (!Got.Contains("suit")) h = "TAKE THE SUIT.";
        else if (!Suited) h = "WEAR THE SUIT: RED, THEN GREEN.";
        else h = "NOW PRESS THE BUTTON.";
        var cost = Tips > 0 ? 1 : 0;
        Tips -= cost;
        Hints++;
        Play("ding");
        if (cost > 0) Floats.Add(new Floater { X = X + 2, Y = Y - 14, S = "-$1", C = "#ff4d63" });
        Say("DING! " + h, "bell");
        return h;
    }

    // ---------- Tick ----------

    private bool Hit(bool now, bool before) => now && !before;

    public void Step(Pad pad)
    {
        Held = pad;
        Tick(pad);
        prev = pad;
    }

    private void Tick(Pad pad)
    {
        const float dt = Dt;
        T += dt;
        if (Banner > 0) Banner -= dt;
        if (Shake > 0) Shake -= dt;
        if (Flash > 0) Flash -= dt;
        if (Rew > 0) Rew -= dt;
        for (var i = later.Count - 1; i >= 0; i--)
            if (later[i].At <= T)
            {
                Sound?.Invoke(later[i].Name);
                later.RemoveAt(i);
            }
        foreach (var p in Parts)
        {
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            p.Life -= dt;
        }
        Parts.RemoveAll(p => p.Life <= 0);
        foreach (var f in Floats)
        {
            f.T += dt;
            f.Y -= dt * 7;
        }
        Floats.RemoveAll(f => f.T >= 1.2f);
        foreach (var f in Fly) f.T += dt;
        Fly.RemoveAll(f =>
        {
            if (f.T < 0.45f) return false;
            if (f.Back == 0) Puff(X + 2, Y - 5, 6, "#ffd23f", 14, 0, 0.3f);
            return true;
        });
        Ambient(dt);

        if (Grill == 1 && T - GrillAt > 4)
        {
            Grill = 2;
            Play("ding");
            Floats.Add(new Floater { X = 23, Y = 12, S = "DING", C = "#ffffff" });
            if (Room == 0 && Dead == null) Say("PATTY IS DONE.");
        }
        if (Fed is { } fed && !GlorbGone)
        {
            var k = T - fed;
            if (k > 1.9f)
            {
                Gx -= dt * 70;
                Puddle = true;
                if (Rnd() < 0.6f) Puff(Gx + 6, 32, 1, "#c0b8a8", 6, 6, 0.4f);
            }
            if (Gx < -14) GlorbGone = true;
        }

        if (Msg is { } m)
        {
            var text = m.Text;
            if (!m.Typed)
            {
                var before = (int)m.Ch;
                m.Ch += dt * 30;
                if ((int)m.Ch != before && before % 2 == 0 && before < text.Length && text[before] != ' ') Play("tick");
            }
            else
            {
                m.T += dt;
                if (m.T > PageTime(text) && !m.Last)
                {
                    m.I++;
                    m.T = 0;
                    m.Ch = 0;
                }
                else if (m.T > PageTime(text) + 0.4f && m.Last && !m.Hold) Msg = null;
            }
        }

        var green = Hit(pad.Green, prev.Green);

        if (Iris is { } ir)
        {
            ir.T += dt;
            if (ir.T >= 0.22f && !ir.Switched)
            {
                ir.Switched = true;
                Room = ir.To;
                X = ir.Nx;
                Banner = 1.6f;
                Parts.Clear();
                Star = null;
            }
            if (ir.T >= 0.5f) Iris = null;
            return;
        }

        if (Dead is { } d)
        {
            StepDeath(d, green);
            return;
        }

        if (Won)
        {
            Wt += dt;
            if (Wt > 0.6f) Hatch = Math.Min(1, Hatch + dt * 0.8f);
            if (Wt > 0.6f && Hatch < 1 && Rnd() < 0.5f) Puff(39 + Rnd() * 24, 31, 1, "#c8d0dc", 8, 14, 0.5f);
            if (Hatch >= 1)
            {
                if (X < 40) X += dt * 14;
                else
                {
                    X += dt * 9;
                    Y = 44 - MathF.Sin(Wt * 2) * 3 - (X - 40) * 0.3f;
                }
            }
            if (Wt > 3.5f && Msg == null)
                Say($"PIM STEPS OUT ONTO THE HULL. | TO BE CONTINUED... | TIPS ${Tips} | DEATHS {Deaths} | GREEN: FINISH", hold: true);
            if (green && Msg != null && SkipMsg()) Finished = true;
            return;
        }

        if (Anim is { } a)
        {
            a.T += dt;
            if (a.T >= a.Dur)
            {
                Anim = null;
                Act(a.Spot);
            }
            if (green && Msg != null) SkipMsg();
            return;
        }
        if (SuitAt is { } st && T - st < 0.8f) return;

        // Verb ring: hold Blue and push the stick; a tap steps to the next verb.
        if (pad.Blue)
        {
            if (!prev.Blue)
            {
                blueMoved = false;
                InvOpen = false;
                if (Item != null)
                {
                    Item = null;
                    blueMoved = true;
                }
            }
            var dir = pad.U ? 0 : pad.R ? 1 : pad.D ? 2 : pad.L ? 3 : -1;
            if (dir >= 0)
            {
                if (dir != Verb) Play("tick");
                Verb = dir;
                blueMoved = true;
            }
            return;
        }
        if (prev.Blue && !blueMoved) Verb = (Verb + 1) % 4;

        // Pockets.
        if (Hit(pad.Red, prev.Red))
        {
            if (InvOpen) InvOpen = false;
            else if (Inv.Count == 0) Say("MY POCKETS ARE EMPTY.");
            else
            {
                InvOpen = true;
                Cur = Math.Min(Cur, Inv.Count - 1);
            }
        }
        if (InvOpen)
        {
            if (Hit(pad.L, prev.L)) { Cur = (Cur + Inv.Count - 1) % Inv.Count; Play("tick"); }
            if (Hit(pad.R, prev.R)) { Cur = (Cur + 1) % Inv.Count; Play("tick"); }
            if (green)
            {
                var k = Inv[Cur];
                InvOpen = false;
                if (k == "suit")
                {
                    Drop("suit");
                    Suited = true;
                    SuitAt = T;
                    Tip("wear", 1);
                    Puff(X + 2, Y - 5, 16, "#eef2f6", 16);
                    Play("boing");
                    Say("IT SMELLS OF FEET.");
                }
                else Item = k;
            }
            return;
        }

        if (green)
        {
            if (Msg != null) SkipMsg();
            else if (Near() is { } h)
            {
                var c = (h.X0 + h.X1) / 2f;
                Face = c < X + 2 ? -1 : c > X + 2 ? 1 : Face;
                var kind = Item != null ? "reach" : h.Id == "button" && Verb == 2 ? "push" : new[] { "look", "reach", "reach", "talk" }[Verb];
                Anim = new Gesture { Kind = kind, Dur = kind == "push" ? 0.35f : 0.3f, High = h.Y1 < Y - 12, Spot = h };
                Idle = 0;
            }
            else
            {
                Play("bad");
                Say(Item != null ? "USE IT ON WHAT?" : "NOTHING HERE.");
            }
        }

        var mx = (pad.R ? 1 : 0) - (pad.L ? 1 : 0);
        var my = (pad.D ? 1 : 0) - (pad.U ? 1 : 0);
        if (mx != 0) Face = mx;
        X += mx * dt * 20;
        Y = Math.Clamp(Y + my * dt * 12, 37, 48);
        if (mx != 0 || my != 0)
        {
            Walk += dt;
            WalkF = (int)(Walk * 8) % 4;
            Idle = 0;
        }
        else
        {
            Walk = 0;
            WalkF = 0;
            Idle += dt;
        }
        if (Room == 1 && !GlorbGone && X > 41)
        {
            X = 41;
            if (Msg == null)
            {
                Play("glorb");
                Say("NO PASS.", "glorb");
            }
        }
        if (Room == 2 && X > 31) X = 31;
        if (X > 59 && Room < 2) Iris = new Iris { To = Room + 1, Nx = 1 };
        if (X < 0)
        {
            if (Room > 0) Iris = new Iris { To = Room - 1, Nx = 57 };
            else X = 0;
        }
    }

    private void StepDeath(Death d, bool green)
    {
        const float dt = Dt;
        d.T += dt;
        switch (d.Kind)
        {
            case "fry":
                if (Rnd() < 0.5f) Puff(4 + Rnd() * 9, 21, 1, "#ffd27a", 8, 10, 0.4f);
                break;
            case "pop":
                Hatch = Math.Min(1, Hatch + dt * 4);
                if (Rnd() < 0.9f) Parts.Add(new Particle { X = Rnd() * 38, Y = 4 + Rnd() * 44, Vx = 110, Life = 0.4f, C = "#dfe8f0", Kind = 3 });
                break;
            case "pretzel":
                if (d.T > 0.4f && d.T < 0.9f) Shake = 0.1f;
                break;
            case "absorb":
                if (Rnd() < 0.3f) Puff(X + 2, Y - 6, 1, "#b0ffc8", 3, 10, 0.5f);
                if (d.T > 1.4f && !d.Burped)
                {
                    d.Burped = true;
                    Play("boing");
                    Fly.Add(new Flyer { K = "hat", X0 = X + 2, Y0 = Y - 10, Back = 2 });
                }
                break;
        }
        if (d.T > 1.9f && Msg == null) Say(d.Line + " | GREEN: RETRY", hold: true);
        if (green && Msg != null && SkipMsg())
        {
            Dead = null;
            Msg = null;
            switch (d.Kind)
            {
                case "fry": X = 17; break;
                case "absorb": X = 30; Gx = 50; break;
                case "pop": X = 12; Hatch = 0; break;
                case "pretzel": X = 20; Growled = false; break;
            }
            Y = 44;
            Rew = 0.5f;
            Play("rew");
        }
    }

    /// <summary>The rooms' own motion: steam, bubbles, snores, notes, mist and the cleaning bot.</summary>
    private void Ambient(float dt)
    {
        switch (Room)
        {
            case 0:
                if (Rnd() < 0.2f) Puff(4 + Rnd() * 9, 21, 1, "#ffd27a", 4, 6, 0.3f);
                if (Grill > 0 && Rnd() < 0.35f) Puff(21 + Rnd() * 4, 19, 1, "#c8d0dc", 3, 9, 0.5f);
                if (FreezerOpen() > 0.5f && Rnd() < 0.6f)
                    Parts.Add(new Particle { X = 48 + Rnd() * 8, Y = 28 + Rnd() * 3, Vx = -6 - Rnd() * 8, Vy = Rnd() * 4, Life = 1.2f, C = "#d8f0ff", Kind = 3 });
                BotNext -= dt;
                if (BotNext < 0 && (BotX < -6 || BotX > 68))
                {
                    BotD = Rnd() < 0.5f ? 1 : -1;
                    BotX = BotD > 0 ? -5 : 66;
                    BotNext = 7 + Rnd() * 6;
                }
                var close = Math.Abs(BotX - X) < 8 && Y > 40;
                BotX += BotD * dt * (close ? 55 : 16);
                break;
            case 1:
                if (Star == null && Rnd() < dt / 5) Star = T;
                if (Star is { } s && T - s > 0.6f) Star = null;
                if (!TruckerAwake && Dead == null && T % 2.2f < dt)
                    Parts.Add(new Particle { X = 14, Y = 11, Vx = 4, Vy = -5, Life = 1.8f, C = "#cfd6ff", Kind = 1 });
                if (Juke && Rnd() < 0.07f)
                    Parts.Add(new Particle { X = 37, Y = 11, Vx = (Rnd() - 0.5f) * 10, Vy = -7, Life = 1.4f, C = new[] { "#ffd23f", "#ff7ad0", "#5ff0c0" }[Rng.Next(3)], Kind = 2 });
                if (Fed is { } f && !GlorbGone && T - f > 0.6f && Rnd() < 0.5f)
                {
                    Puff(Gx - 3, 22, 1, "#ffffff", 4, 18, 0.4f);
                    Puff(Gx + 3, 22, 1, "#ffffff", 4, 18, 0.4f);
                }
                break;
            case 2:
                if (T % 3 < 0.8f && Rnd() < 0.5f) Puff(16 + Rnd() * 7, 42, 1, "#c8d0dc", 3, 12, 0.6f);
                break;
        }
    }
}
