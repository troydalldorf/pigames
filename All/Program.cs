using All;
using Core.Display;
using Core.Display.Fonts;
using Core.Effects;
using Core.Runner;
using Core.Settings;
using Core.Sounds;

Console.WriteLine("Game menu starting...");
var settings = ArcadeSettings.Current;
var display = new LedDisplay(settings.Brightness);
var fontFactory = new FontFactory();
Sfx.Play(Sfx.Arcade.Startup);
var runner = new GameRunner(display, fontFactory);
runner.Run(()=>new Menu(runner, fontFactory), canPause:false);
Console.WriteLine("Existing menu...");
