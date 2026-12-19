using Core.Settings;
using Core.Sounds;
using Core.Scores;
// Headless checks for the shelf menu, runnable on the Mac:
//   DOTNET_ROLL_FORWARD=Major dotnet run --project tests/MenuSim
// Drives the real menu and catalog through a fake controller and clock: the catalog covers every
// game and mode the old list had, every mode builds its game, the stick and buttons do what the
// proposal says, held buttons never launch twice, attract mode wakes without launching, nothing
// draws off the panel, and the menu stays dim. MENU_SNAP=<dir> saves frames as PPMs.
using System.Drawing;
using All;
using All.Shelves;
using Core;
using Core.Display;
using Core.Fonts;

var failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}

var fonts = new PanelFont();
var catalog = Catalog.Build(fonts);
var snapDir = Environment.GetEnvironmentVariable("MENU_SNAP");
if (snapDir != null) Directory.CreateDirectory(snapDir);

// ---- Catalog
{
    var modes = catalog.Sum(g => g.Modes.Count);
    Check(catalog.Count == 87 && modes == 166, $"87 games: the old list's 61 entries less Astro Chicken 1P/2P, plus Lunar Lander 2P, plus both pinball tables, Tic Tac Toe 1P, Skyspring 1P/2P, Scaffold 1P/2P, Rivetrun 1P, Kartwheel GP/TIME/2P, Blindside 2P, Cinderdeep 1P/RACE, Loosestone 1P/RACE, Mine Sweeper 2P, Patchbay 1P/2P/CLAIM, Blackjack 1P, Poker TEXAS/DRAW, Chess 1P/MATE, Chess Rush 1P/2P, Boomtown 1P/2P, Runback 1P/2P, Frontline 1P/2P, Salvo Rush 1P/2P and Morris 1P/2P, with Memory 1P replaced by Pairs 1P/CPU/2P, Echo 1P/2P and Glimpse 1P/2P, and Maze 1-2P replaced by Threadlight 1P/RACE/TAG, plus Emberhold 1P/CO-OP and Tinmarch 1P/CO-OP, plus Fingerboard 1P/2P/RUSH and Trick Shots 1P, plus Brinkrun 1P/RACE, plus Ninefold 1P/DROP/2P and Skyburst 1P/2P, plus Sunstrike 1P, plus Tidecoil 1P/2P, plus Lifeline 1P, plus Counterfire 1P/CPU/2P, plus Crossdeck CO-OP/1P, with Asteroid 1P replaced by Shatterbelt 1P/CO-OP/2P, plus Breachline 1P/CO-OP/2P, plus Topple 1P, plus Slingwake 1P/CO-OP/2P and Shred Trials 1P, with Speed 2P replaced by Overspeed 1P/2P/RUSH, plus Delvebound 1P/CO-OP, plus Hot Pass 1P/CO-OP/2P, plus Last Orders 1P, plus Breakaway 1P/2P, plus Shunt 1P/CO-OP/2P, plus Laser Lab 1P/CO-OP, Starfall 1P and Gear Works 1P/CO-OP, plus Turnover 1P/RACE, plus Hearthstead 1P/2P and Night Raid 1P/CO-OP, plus Dead Man's Dice 1P ({catalog.Count} games, {modes} modes)");
    Check(catalog.Select(g => g.Name).Distinct().Count() == catalog.Count, "game names are unique");
    var noIcon = catalog.Where(g => !Icons.Has(g.Name)).Select(g => g.Name).ToList();
    Check(noIcon.Count == 0, $"every game has its own icon{(noIcon.Count > 0 ? ": missing " + string.Join(", ", noIcon) : "")}");
    Check(catalog.All(g => g.Shelf != Shelf.Recent), "no game is filed under Recent");
    Check(Catalog.Shelves.Where(s => !Catalog.IsMenuShelf(s.Id)).All(s => catalog.Any(g => g.Shelf == s.Id)), "every genre shelf has games");
    Check(catalog.All(g => !Catalog.IsMenuShelf(g.Shelf) && g.Name != Catalog.SettingsName), "no game is filed under a shelf the menu fills itself");
    var widest = catalog.Max(g => g.Modes.Sum(m => TinyFont.Width(m.Label) + 4) + 3 * (g.Modes.Count - 1));
    Check(widest <= 52, $"every row of mode chips fits between its arrows ({widest} px)");
    var crowded = Catalog.Shelves.Skip(1).Where(s =>
    {
        var n = catalog.Count(g => g.Shelf == s.Id);
        return 2 + TinyFont.Width(s.Title) + 2 > 63 - TinyFont.Width($"{n}/{n}");
    }).Select(s => s.Title).ToList();
    Check(crowded.Count == 0, $"every shelf title clears its counter{(crowded.Count > 0 ? ": " + string.Join(", ", crowded) : "")}");
    Check(catalog.Single(g => g.Name == "Flappy Bird").Modes[0].DisplayInterval == 50
          && catalog.Single(g => g.Name == "Metro Rush").Modes[0].DisplayInterval == 25, "special frame intervals carry over");

    var broken = new List<string>();
    var piOnly = new List<string>();
    foreach (var g in catalog)
    foreach (var m in g.Modes)
    {
        try
        {
            var game = m.Create();
            if (game is IDisposable d) d.Dispose();
        }
        catch (Exception e) when (e is DllNotFoundException || e is TypeInitializationException { InnerException: DllNotFoundException })
        {
            piOnly.Add($"{g.Name} {m.Label}"); // Loads the LED library or GDI, which only the Pi has.
        }
        catch (Exception e)
        {
            broken.Add($"{g.Name} {m.Label} ({e.GetType().Name}: {e.Message})");
        }
    }
    Check(broken.Count == 0, $"every mode builds its game{(broken.Count > 0 ? ": " + string.Join("; ", broken) : "")}" +
                             $"{(piOnly.Count > 0 ? $" (not on a Mac: {string.Join(", ", piOnly)})" : "")}");

    var empty = new List<string>();
    var canvas = new PixelCanvas(24, 24);
    foreach (var g in catalog)
    {
        var lit = 0;
        for (var t = 0.0; t < 12; t += 0.37)
        {
            Icons.Draw(canvas, g.Name, t, Color.White);
            for (var y = 0; y < 24; y++)
            for (var x = 0; x < 24; x++)
                if (canvas.IsLit(x, y)) lit++;
        }
        if (lit / 33 < 20) empty.Add(g.Name);
    }
    Check(empty.Count == 0, $"every icon draws a real picture{(empty.Count > 0 ? ": thin " + string.Join(", ", empty) : "")}");
}

// ---- Driving the menu
var temp = Path.Combine(Path.GetTempPath(), $"menusim-{Guid.NewGuid():N}.json");
double now = 100;
var launches = new List<string>();
var console = new FakeConsole();
var display = new CheckingDisplay();
Menu MakeMenu() => new(catalog, (g, m) => { launches.Add($"{g.Name} {m.Label}"); now += 5; }, () => now, new MenuMemory(temp));
var menu = MakeMenu();
var maxBrowse = 0.0;
var brightest = "";
var maxZoom = 0.0;

void Frame(double dt = 0.078)
{
    now += dt;
    menu.HandleInput(console);
    menu.Update();
    menu.Draw(display);
    var b = menu.Frame.Brightness();
    if (menu.IsBusy) maxZoom = Math.Max(maxZoom, b);
    else if (b > maxBrowse) { maxBrowse = b; brightest = $"{menu.CurrentShelf} at {menu.Selected.Name}"; }
}
void Frames(int n) { for (var i = 0; i < n; i++) Frame(); }
void Stick(JoystickDirection d) { console.Stick = d; Frame(); console.Stick = JoystickDirection.None; Frame(); }
void Press(Buttons b) { console.Held = b; Frames(3); console.Held = Buttons.None; Frame(); }
void Snap(string name)
{
    if (snapDir == null) return;
    var p = new PixelDisplay();
    menu.Frame.CopyTo(p);
    p.Save(Path.Combine(snapDir, name + ".ppm"));
}

Frames(3);
Check(menu.CurrentShelf == Shelf.Shooters && menu.Selected.Name == "Shatterbelt", $"with nothing played it opens on Shooters at Shatterbelt ({menu.CurrentShelf}, {menu.Selected.Name})");
Check(console.LightWrites == 1 && console.Green && !console.Red, $"browsing lights Green only, written once ({console.LightWrites} writes)");
Snap("1-browse");

Stick(JoystickDirection.Right);
Check(menu.Selected.Name == "Swarmfall", "right moves to the next game");
Frames(10);
Snap("2-swarmfall");
Stick(JoystickDirection.Left);
Stick(JoystickDirection.Left);
Check(menu.Selected.Name == "Breachline", "left from the first game wraps to the last");
Stick(JoystickDirection.Right);

// Held stick repeats only after a pause.
console.Stick = JoystickDirection.Right;
Frame(0.01);
Frame(0.2);
var afterShortHold = menu.Selected.Name;
Frame(0.2);
Frame(0.13);
var afterLongHold = menu.Selected.Name;
console.Stick = JoystickDirection.None;
Frame();
Check(afterShortHold == "Swarmfall" && afterLongHold != "Swarmfall", $"a held stick moves once, then repeats after a pause ({afterShortHold}, then {afterLongHold})");
while (menu.Selected.Name != "Swarmfall") Stick(JoystickDirection.Left);

// Multi-mode: Green arms, right picks, Red backs out, Green twice launches.
Press(Buttons.Green);
Check(menu.IsArmed && launches.Count == 0, "Green on a game with modes arms the chips and starts nothing");
Check(console.Green && console.Red, "armed lights Green and Red");
Stick(JoystickDirection.Right);
Check(menu.SelectedMode == "CO-OP", $"right picks the next mode ({menu.SelectedMode})");
Snap("3-armed");
Press(Buttons.Red);
Check(!menu.IsArmed && menu.Selected.Name == "Swarmfall", "Red backs out of the chips");
Press(Buttons.Green);
Press(Buttons.Green);
Check(menu.IsBusy && launches.Count == 0, "the second Green starts the zoom, not the game");
Frames(3);
Snap("4-zoom");
for (var i = 0; i < 30 && launches.Count == 0; i++) Frame();
Check(launches.SequenceEqual(new[] { "Swarmfall CO-OP" }), $"after the zoom it runs the picked mode ({string.Join(", ", launches)})");
Check(menu.IsBusy, "it comes back zooming out");
for (var i = 0; i < 10 && menu.IsBusy; i++) Frame();
Check(!menu.IsBusy && menu.Selected.Name == "Swarmfall", "and lands back on the same game");

// A Green still held from the game never relaunches.
console.Held = Buttons.Green;
Frames(30);
console.Held = Buttons.None;
Frame();
Check(launches.Count == 1, "a Green held over from the game doesn't start another");

// Single-mode games start on one Green.
Stick(JoystickDirection.Right);
Press(Buttons.Green);
Frames(25);
Check(launches.Count == 2 && launches[1] == "Geometry Wars 1P", $"one Green starts a one-mode game ({launches.LastOrDefault()})");
Frames(6);

// Shelves.
Stick(JoystickDirection.Down);
Check(menu.CurrentShelf == Shelf.Action, $"down goes to the next shelf ({menu.CurrentShelf})");
Stick(JoystickDirection.Up);
Stick(JoystickDirection.Up);
Check(menu.CurrentShelf == Shelf.New, $"above the genres is NEW ({menu.CurrentShelf})");
var fresh = menu.ShelfGames(Shelf.New).Select(g => g.Name).ToList();
// New catalog entries deliberately have no historical date: the cabinet records their first
// sighting, so in this fresh memory they precede the seeded historical dates.
var newest = catalog.Select(g => (g.Name, When: GameDates.Added.TryGetValue(g.Name, out var date) ? date : DateTimeOffset.MaxValue))
    .OrderByDescending(p => p.When).ThenBy(p => p.Name).Take(Catalog.NewCount).Select(p => p.Name).ToList();
Check(fresh.Count == Catalog.NewCount && fresh.SequenceEqual(newest),
    $"NEW shows the {Catalog.NewCount} games that joined last, newest first ({string.Join(", ", fresh)})");
Stick(JoystickDirection.Up);
Check(menu.CurrentShelf == Shelf.Recent && menu.ShelfGames(Shelf.Recent).Select(g => g.Name).SequenceEqual(new[] { "Geometry Wars", "Swarmfall" }),
    $"Recent lists what was played, newest first ({string.Join(", ", menu.ShelfGames(Shelf.Recent).Select(g => g.Name))})");
Frames(10);
Snap("5-recent");

// Remembered across boots.
menu = MakeMenu();
Frames(2);
Check(menu.CurrentShelf == Shelf.Recent && menu.Selected.Name == "Geometry Wars", "after a reboot it opens on Recent at the last game played");
Stick(JoystickDirection.Right);
Check(menu.SelectedMode == "CO-OP", "and remembers each game's last mode");

// Walk every game on every shelf, drawing as it goes.
for (var s = 0; s < Catalog.Shelves.Count; s++)
{
    for (var i = 0; i < menu.ShelfGames(menu.CurrentShelf).Count; i++)
    {
        Stick(JoystickDirection.Right);
        Frames(4);
        if (menu.Selected.Name is "Root Beer Tapper" or "Tetris" or "Undercut" or "Stormhold" or "Dragon Egg" or "Cinderdeep") Snap("6-" + menu.Selected.Name.Replace(' ', '-'));
    }
    Stick(JoystickDirection.Down);
    Frames(4);
}

// Attract mode.
var before = launches.Count;
for (var i = 0; i < 51 * 13; i++) Frame();
Check(menu.IsAttract, "after 45 s idle it starts touring");
var toured = new HashSet<string>();
var shelvesToured = new HashSet<Shelf>();
for (var i = 0; i < 30 * 13; i++)
{
    Frame();
    toured.Add(menu.Selected.Name);
    shelvesToured.Add(menu.CurrentShelf);
}
Check(toured.Count >= 6 && shelvesToured.Count >= 2, $"the tour moves through games and shelves ({toured.Count} games, {shelvesToured.Count} shelves in 30 s)");
Check(console.LightWrites > 20, "and Green blinks");
Snap("7-attract");
Press(Buttons.Green);
Frames(30);
Check(!menu.IsAttract && !menu.IsArmed && launches.Count == before, "the first press only wakes it");

// ---- Sounds, dimming, Top Plays and settings.
{
    var moves = Audio.PlayCount("menu move");
    Stick(JoystickDirection.Right);
    Check(Audio.PlayCount("menu move") == moves + 1, "moving along a shelf ticks");
    var shelfSounds = Audio.PlayCount("menu shelf");
    Stick(JoystickDirection.Down);
    Check(Audio.PlayCount("menu shelf") == shelfSounds + 1, "changing shelf swishes");

    // Idle: the tour is silent, and after the dim time the panel dims; a touch brightens it again.
    var settings = ArcadeSettings.Load(null);
    var dimMenu = new Menu(catalog, (g, m) => { launches.Add($"{g.Name} {m.Label}"); now += 5; }, () => now, new MenuMemory(temp), null, settings);
    menu = dimMenu;
    Frames(2);
    Check(menu.BrightnessShown == settings.Brightness, $"the panel starts at the set brightness ({menu.BrightnessShown}%)");
    moves = Audio.PlayCount("menu move");
    for (var i = 0; i < (int)(settings.DimAfterMinutes * 60 / 0.078) + 20; i++) Frame();
    Check(menu.IsAttract && Audio.PlayCount("menu move") == moves, "the tour makes no sound");
    Check(menu.IsDimmed && menu.BrightnessShown == ArcadeSettings.DimmedBrightness, $"after {settings.DimAfterMinutes} idle minutes the panel dims ({menu.BrightnessShown}%)");
    Check(!Enumerable.Range(0, 400).Any(_ => { Frame(); return Catalog.IsMenuShelf(menu.CurrentShelf); }), "the tour never visits Recent, Top Plays or System");
    Press(Buttons.Green);
    Frames(2);
    Check(!menu.IsDimmed && menu.BrightnessShown == settings.Brightness, "a touch brings the brightness back");

    // A game added in a later deploy (no date in GameDates) is new from the first time the menu sees it.
    var newTemp = Path.Combine(Path.GetTempPath(), $"menusim-new-{Guid.NewGuid():N}.json");
    new Menu(catalog, (_, _) => { }, () => now, new MenuMemory(newTemp));
    var brandNew = new GameEntry("Brand New", Shelf.Puzzle, catalog.Single(g => g.Name == "Tetris").Modes);
    var later = new Menu(catalog.Append(brandNew).ToList(), (_, _) => { }, () => now, new MenuMemory(newTemp));
    Check(later.ShelfGames(Shelf.New)[0].Name == "Brand New" && later.ShelfGames(Shelf.New).Count == Catalog.NewCount,
        $"a game the menu sees for the first time leads NEW ({later.ShelfGames(Shelf.New)[0].Name})");
    Check(new MenuMemory(newTemp).FirstSeen.ContainsKey("Brand New"), "and when it was first seen is remembered");
    File.Delete(newTemp);

    // Top Plays: games started at least twice, most first.
    var topTemp = Path.Combine(Path.GetTempPath(), $"menusim-top-{Guid.NewGuid():N}.json");
    var mem = new MenuMemory(topTemp);
    for (var i = 0; i < 3; i++) mem.Played("Tetris", 0);
    for (var i = 0; i < 2; i++) mem.Played("Snake", 0);
    mem.Played("Chess", 0);
    menu = new Menu(catalog, (g, m) => { launches.Add($"{g.Name} {m.Label}"); now += 5; }, () => now, new MenuMemory(topTemp), null, settings);
    Frames(2);
    var top = menu.ShelfGames(Shelf.MostPlayed).Select(g => g.Name).ToList();
    Check(top.SequenceEqual(new[] { "Tetris", "Snake" }), $"Top Plays lists games started twice or more, most first ({string.Join(", ", top)})");
    Check(new MenuMemory(topTemp).Plays["Tetris"] == 3, "play counts survive a reboot");
    // Playing the second game until it passes the first re-sorts the shelf; the cursor follows it.
    for (var i = 0; i < 6 && menu.CurrentShelf != Shelf.MostPlayed; i++) Stick(JoystickDirection.Down);
    Stick(JoystickDirection.Right);
    for (var round = 0; round < 2; round++)
    {
        Check(menu.Selected.Name == "Snake", $"Top Plays: on Snake ({menu.Selected.Name})");
        Press(Buttons.Green);
        for (var i = 0; i < 40 && !menu.IsBusy; i++) Frame();
        for (var i = 0; i < 60 && menu.IsBusy; i++) Frame();
        Frames(3);
    }
    Check(menu.ShelfGames(Shelf.MostPlayed)[0].Name == "Snake" && menu.Selected.Name == "Snake",
        $"after Snake overtakes Tetris the cursor stays on Snake ({menu.Selected.Name})");
    File.Delete(topTemp);

    // Settings: the SYSTEM shelf's one tile.
    for (var i = 0; i < Catalog.Shelves.Count && menu.CurrentShelf != Shelf.System; i++) Stick(JoystickDirection.Up);
    Check(menu.CurrentShelf == Shelf.System && menu.Selected.Name == Catalog.SettingsName, $"up from the first shelf wraps to SYSTEM and its Settings tile ({menu.CurrentShelf})");
    var launched = launches.Count;
    Press(Buttons.Green);
    Frames(2);
    Check(menu.InSettings && launches.Count == launched, "Green opens settings and starts no game");
    Snap("8-settings");
    var screen = menu.Settings!;
    Check(screen.Selected == SettingsScreen.Row.Volume, "settings open on the volume");
    var volume = settings.Volume;
    console.Held = Buttons.Green; // One glitched read.
    Frame();
    console.Held = Buttons.None;
    Frames(2);
    Check(settings.Volume == volume, "a single glitched Green read changes nothing");
    Stick(JoystickDirection.Left);
    Check(settings.Volume == volume - 1 && Math.Abs(Audio.Volume - ArcadeSettings.VolumeLevel(volume - 1)) < 1e-6,
        $"left turns the volume down, and the mixer follows ({settings.Volume}, {Audio.Volume:0.00})");
    Stick(JoystickDirection.Right);
    Stick(JoystickDirection.Down);
    var bright = settings.Brightness;
    Stick(JoystickDirection.Right);
    Check(settings.Brightness == Math.Min(ArcadeSettings.MaxBrightness, bright + 10) && settings.Brightness <= ArcadeSettings.MaxBrightness,
        $"brightness never goes past the {ArcadeSettings.MaxBrightness}% the supply can take ({settings.Brightness}%)");
    Stick(JoystickDirection.Left);
    Frames(2);
    Check(menu.BrightnessShown == settings.Brightness, $"and the panel follows it ({menu.BrightnessShown}%)");
    Stick(JoystickDirection.Down);
    Stick(JoystickDirection.Left);
    Check(settings.DimAfterMinutes == 2, $"dim time steps through its choices ({settings.DimAfterMinutes})");
    Stick(JoystickDirection.Right);
    Stick(JoystickDirection.Down);
    Check(screen.Selected == SettingsScreen.Row.Chip && settings.ChipSound && Sound.Style == SoundStyle.Chip, "the sound chip row starts on the 1982 chip");
    Stick(JoystickDirection.Right);
    Check(!settings.ChipSound && Sound.Style == SoundStyle.Clean, "right switches every sound to the clean synth");
    Stick(JoystickDirection.Left);
    Check(settings.ChipSound && Sound.Style == SoundStyle.Chip, "and back to the chip");
    Stick(JoystickDirection.Down);
    var played = Audio.PlayCounts.Values.Sum();
    Stick(JoystickDirection.Right);
    Check(Audio.PlayCounts.Values.Sum() == played + 1, "the sound test plays the next sound");

    // Clearing scores and powering off need Green held for two seconds.
    var scoresDir = Path.Combine(Path.GetTempPath(), $"menusim-data-{Guid.NewGuid():N}");
    Environment.SetEnvironmentVariable("PIGAMES_DATA", scoresDir);
    Directory.CreateDirectory(HighScoreTable.Directory);
    File.WriteAllText(Path.Combine(HighScoreTable.Directory, "x.json"), "[]");
    Stick(JoystickDirection.Down);
    Check(screen.Selected == SettingsScreen.Row.Scores, $"then the scores row ({screen.Selected})");
    console.Held = Buttons.Green;
    Frames(10);
    console.Held = Buttons.None;
    Frame();
    Check(Directory.Exists(HighScoreTable.Directory), "a short press of Green clears nothing");
    console.Held = Buttons.Green;
    Frames(30);
    console.Held = Buttons.None;
    Frame();
    Check(!Directory.Exists(HighScoreTable.Directory) && Directory.GetDirectories(scoresDir).Length == 1 && screen.Message == "SCORES CLEARED",
        "holding Green moves the high scores aside");
    Directory.Delete(scoresDir, true);
    Environment.SetEnvironmentVariable("PIGAMES_DATA", null);

    Stick(JoystickDirection.Down);
    Check(screen.Selected == SettingsScreen.Row.PowerOff, "the last row powers off");
    for (var i = 0; i < (int)(Menu.SettingsTimeout / 0.078) + 5; i++) Frame();
    Check(!menu.InSettings, "settings left alone for a minute go back to the shelves, so the cabinet can idle");
    for (var i = 0; i < 12 && menu.CurrentShelf != Shelf.System; i++) Stick(JoystickDirection.Up);
    Press(Buttons.Green);
    Frames(2);
    Press(Buttons.Red);
    Frames(2);
    Check(!menu.InSettings && menu.CurrentShelf == Shelf.System, "Red goes back to the shelves");
    Press(Buttons.Green);
    Frames(2);
    var commands = new List<string>();
    menu = new Menu(catalog, (g, m) => { }, () => now, new MenuMemory(null), null, settings, commands.Add);
    for (var i = 0; i < 12 && menu.CurrentShelf != Shelf.System; i++) Stick(JoystickDirection.Up);
    Press(Buttons.Green);
    Frames(2);
    Stick(JoystickDirection.Up); // The rows wrap: up from the first is the last, POWER.
    console.Held = Buttons.Green;
    Frames(30);
    console.Held = Buttons.None;
    Frames(3);
    Check(menu.Settings!.PoweringOff && commands.SequenceEqual(new[] { SettingsScreen.PowerOffCommand }), $"holding Green on POWER shuts the Pi down cleanly ({string.Join(", ", commands)})");
    Snap("9-power-off");
    Frames((int)(SettingsScreen.PowerOffTimeout / 0.078) + 5);
    Check(!menu.Settings!.PoweringOff && menu.Settings.Message == "POWER FAILED", "if the Pi is still running 20 s later, it says power-off failed");
    menu = MakeMenu();
    Frames(2);
}

// ---- Updates: the prompt.
{
    var updates = new FakeUpdates();
    menu = new Menu(catalog, (g, m) => { launches.Add($"{g.Name} {m.Label}"); now += 5; }, () => now, new MenuMemory(temp), updates);
    Frames(10);
    Check(!menu.IsOffering, "with no update staged there's no prompt");

    var two = new PendingUpdate("b1", "abc1234", 7, new[] { "Sunstrike", "Tinmarch Deluxe" }, Array.Empty<string>());
    console.Held = Buttons.Green; // Someone mid-press to start a game when the update arrives.
    updates.Waiting = two;
    Frames(6);
    Check(menu.IsOffering && updates.Installed.Count == 0, "an update staged while Green is held prompts, but the held Green doesn't install it");
    console.Held = Buttons.None;
    Frames(2);
    // Green blinks on the prompt (off a third of the time), so watch it for most of a second.
    var greenSeen = console.Green;
    for (var i = 0; i < 12 && !greenSeen; i++) { Frame(); greenSeen = console.Green; }
    Check(console.Red && greenSeen, "the prompt lights Red and Green");
    Snap("8-update-new-games");
    var at = menu.Selected.Name;
    Stick(JoystickDirection.Right);
    Check(menu.IsOffering && menu.Selected.Name == at, "the stick doesn't move the shelf behind the prompt");
    Press(Buttons.Red);
    Frames(20);
    Check(!menu.IsOffering && updates.Installed.Count == 0, "Red puts it off");
    Stick(JoystickDirection.Right);
    Check(menu.Selected.Name != at, "and the menu works again");

    Press(Buttons.Green);
    while (menu.IsArmed) Press(Buttons.Green);
    Frames(30);
    Check(launches.Count > 0 && menu.IsOffering, "after a game the put-off update is offered again");

    updates.Waiting = new PendingUpdate("b2", "def5678", 3, Array.Empty<string>(), new[] { "Blitz" });
    Frames(40);
    Check(menu.IsOffering, "a newer build replaces the prompt");
    Snap("9-update-changes");
    updates.Waiting = null;
    Frames(40);
    Check(!menu.IsOffering, "a withdrawn update takes the prompt away");

    updates.Waiting = two;
    Frames(30);
    Press(Buttons.Green);
    Check(menu.IsInstalling && updates.Installed.Count == 0, "Green shows UPDATING before installing");
    Snap("10-updating");
    Frames(15);
    Check(updates.Installed.SequenceEqual(new[] { "b1" }), $"then installs it, once ({string.Join(", ", updates.Installed)})");

    updates.Installed.Clear();
    updates.Works = false;
    updates.Waiting = new PendingUpdate("b3", "0000000", 1, Array.Empty<string>(), Array.Empty<string>());
    menu = new Menu(catalog, (g, m) => { launches.Add($"{g.Name} {m.Label}"); now += 5; }, () => now, new MenuMemory(temp), updates);
    Frames(5);
    Press(Buttons.Green);
    Frames(15);
    Check(updates.Installed.Count == 1 && !menu.IsOffering && !menu.IsInstalling && menu.ShowsUpdateFailed, "a failed install says so and goes back to the shelves");
    Frames(80);
    Check(!menu.IsOffering, "and doesn't nag about the same build");

    updates.Installed.Clear();
    updates.Works = true;
    menu = new Menu(catalog, (g, m) => { launches.Add($"{g.Name} {m.Label}"); now += 5; }, () => now, new MenuMemory(temp), updates);
    Frames(5);
    Press(Buttons.Red);
    var steps = 0;
    while (updates.Installed.Count == 0 && steps++ < 12 * 13 * 60) Frame();
    Check(updates.Installed.Count == 1 && steps * 0.078 > Menu.AutoInstallAfter - 5, $"left untouched, it installs by itself after {steps * 0.078 / 60:0.0} minutes");
    menu = MakeMenu(); // No updates, for the checks below.
    Frames(5);
}

// ---- Updates: staging and installing for real, in temporary folders.
{
    var root = Path.Combine(Path.GetTempPath(), $"menusim-update-{Guid.NewGuid():N}");
    var stage = Path.Combine(root, "stage");
    var install = Path.Combine(root, "bin");
    Directory.CreateDirectory(Path.Combine(stage, "files"));
    Directory.CreateDirectory(install);
    File.WriteAllText(Path.Combine(install, "All.dll"), "old all");
    File.WriteAllText(Path.Combine(install, "Tetris.dll"), "old tetris");
    File.WriteAllText(Path.Combine(stage, "files", "All.dll"), "new all");
    File.WriteAllText(Path.Combine(stage, "files", "Sunstrike.dll"), "new game");
    var restarts = 0;
    var current = new[] { "Tetris", "Blitz", "Snake" };
    StagedUpdates Store() => new(current, stage, install, Path.Combine(root, "backup"), () => restarts++);

    var store = Store();
    Check(store.Pending(0) == null, "no manifest, no update");
    File.WriteAllText(Path.Combine(stage, StagedUpdates.ManifestName),
        """{"id":"abc1234-20261211","commit":"abc1234","changes":5,"games":["Tetris","Snake","Sunstrike"]}""");
    Check(store.Pending(1) == null, "it only looks every couple of seconds");
    var u = store.Pending(3);
    Check(u != null && u.NewGames.SequenceEqual(new[] { "Sunstrike" }) && u.GoneGames.SequenceEqual(new[] { "Blitz" }) && u.Changes == 5,
        $"the manifest gives new and dropped games ({(u == null ? "none" : $"new {string.Join(",", u.NewGames)}, gone {string.Join(",", u.GoneGames)}")})");
    Check(store.Install(u!) && restarts == 1, "installing restarts the arcade");
    Check(File.ReadAllText(Path.Combine(install, "All.dll")) == "new all" && File.ReadAllText(Path.Combine(install, "Sunstrike.dll")) == "new game"
          && File.ReadAllText(Path.Combine(install, "Tetris.dll")) == "old tetris" && !File.Exists(Path.Combine(install, "All.dll.new")),
        "the new files replace the old, the rest stay");
    Check(File.ReadAllText(Path.Combine(root, "backup", "All.dll")) == "old all", "the old dlls are backed up");
    Check(!Directory.Exists(stage) && File.Exists(Path.Combine(install, StagedUpdates.LiveManifestName)), "the staged copy is cleared and the build recorded");

    // The same build staged again (say the clear-out failed) isn't offered.
    Directory.CreateDirectory(Path.Combine(stage, "files"));
    File.Copy(Path.Combine(install, StagedUpdates.LiveManifestName), Path.Combine(stage, StagedUpdates.ManifestName));
    Check(Store().Pending(0) == null, "a build that's already installed isn't offered");

    File.WriteAllText(Path.Combine(stage, StagedUpdates.ManifestName), """{"id":"x","games":["Tetris"]}""");
    var broken = Store();
    var bu = broken.Pending(0);
    Check(bu != null && !broken.Install(bu) && restarts == 1 && File.ReadAllText(Path.Combine(install, "All.dll")) == "new all",
        "a staged build without All.dll isn't installed");
    Directory.Delete(root, true);
}

// Draw cost, the heaviest shelf (Action's stripes) at its busiest.
{
    while (menu.CurrentShelf != Shelf.Action) Stick(JoystickDirection.Down);
    Frames(10);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    const int n = 400;
    for (var i = 0; i < n; i++) { now += 0.078; menu.Update(); menu.Draw(display); }
    var ms = sw.Elapsed.TotalMilliseconds / n;
    Check(ms < 3, $"a frame draws in {ms:0.00} ms here (budget 3 ms on this machine, several times that on the Pi)");
}

Check(display.OffScreen == 0, $"nothing draws off the panel ({display.OffScreen})");
// The old menu: a blue border and ten names in light blue, one on a light-blue bar.
var old = new PixelCanvas(64, 64);
old.DrawRectangle(0, 0, 64, 64, Color.Blue);
string[] oldNames = { "ASTEROID", "ASTRO CHICKEN 1P", "ASTRO CHICKEN 2P", "BLITZ", "BOMBER MAN 1P", "BOMBER MAN 2P", "BREAKOUT 1P", "BREAKOUT 2P", "BREAKOUT CO-OP", "BUCK ROGERS 1P" };
for (var i = 0; i < oldNames.Length; i++)
{
    if (i == 0) old.R(1, 1, 63, 6, Color.LightSkyBlue);
    TinyFont.Draw(old, 1, 2 + i * 6, i == 0 ? Color.Black : Color.LightSkyBlue, oldNames[i]);
}
var oldLevel = old.Brightness();
Check(maxBrowse <= oldLevel, $"browsing is no brighter than the old list (peak {maxBrowse:P1} at {brightest}; old list {oldLevel:P1})");
Check(maxZoom < 0.35, $"the launch zoom stays well short of a bright frame (peak {maxZoom:P1})");

File.Delete(temp);
Console.WriteLine(failures == 0 ? "All menu checks passed." : $"{failures} menu check(s) FAILED.");
return failures == 0 ? 0 : 1;

sealed class FakeConsole : IPlayerConsole
{
    public JoystickDirection Stick;
    public Buttons Held;
    public bool Red, Green;
    public int LightWrites;
    public JoystickDirection ReadJoystick() => Stick;
    public Buttons ReadButtons() => Held;
    public void LightButtons(bool red, bool green, bool blue, bool yellow)
    {
        Red = red;
        Green = green;
        LightWrites++;
    }
}

sealed class FakeUpdates : IUpdateSource
{
    public PendingUpdate? Waiting;
    public bool Works = true;
    public readonly List<string> Installed = new();
    public PendingUpdate? Pending(double now) => Waiting;
    public bool Install(PendingUpdate update)
    {
        Installed.Add(update.Id);
        return Works;
    }
}

sealed class PanelFont : IFontFactory, IFont
{
    public IFont GetFont(LedFontType fontType) => this;
    public void DrawText(IDisplay display, int x, int y, Color color, string text, int spacing = 0, bool vertical = false) =>
        TinyFont.Draw(display, x, y - TinyFont.CharHeight, color, text);
}

sealed class CheckingDisplay : IDisplay
{
    public int OffScreen;
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x < 0 || y < 0 || x > 63 || y > 63) OffScreen++; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { SetPixel(x0, y0, color); SetPixel(x1, y1, color); }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { SetPixel(x, y, color); }
}

sealed class PixelDisplay : IDisplay
{
    private readonly Color[,] pixels = new Color[64, 64];
    public int Width => 64;
    public int Height => 64;
    public void Clear() { }
    public void Update(int? frameIntervalMs) { }
    public void SetPixel(int x, int y, Color color) { if (x is >= 0 and < 64 && y is >= 0 and < 64) pixels[x, y] = color; }
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null) { }
    public void DrawLine(int x0, int y0, int x1, int y1, Color color) { }
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null) { }

    /// <summary>Saves as a PPM, each LED an 8x8 square with a dark gap, like the panel.</summary>
    public void Save(string path)
    {
        using var f = File.Create(path);
        f.Write(System.Text.Encoding.ASCII.GetBytes("P6 512 512 255\n"));
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var gap = x % 8 == 7 || y % 8 == 7;
            var c = gap ? Color.FromArgb(9, 9, 11) : pixels[x / 8, y / 8];
            f.WriteByte(c.R); f.WriteByte(c.G); f.WriteByte(c.B);
        }
    }
}
