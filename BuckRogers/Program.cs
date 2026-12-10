using Core.Display;
using Core.Display.Fonts;
using Core.Runner;

using var runner = new GameRunner(new LedDisplay(), new FontFactory());
runner.Run(() => new BuckRogersGame(), name: "Buck Rogers");
