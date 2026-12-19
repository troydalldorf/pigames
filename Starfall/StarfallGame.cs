using System.Diagnostics;
using Core;
using Core.Display;
using Core.Scores;
using Core.Sounds;

namespace Starfall;

public sealed class StarfallGame : IPlayableGameElement, IHighScoreGame, IOwnButtonLights, IClockTimed
{
    private readonly Func<double> clock;
    private readonly SpaceView view = new();
    private readonly MusicLoop music = new();
    private int dx,dy,ending,lightTick=-100;
    private bool gun,greenWas=true,blueWas=true,redWas=true,missile,roll;
    private (bool,bool,bool,bool) lastLights;
    private double last=double.NaN,accumulated;
    public Flight Flight {get;}
    public StarfallGame(Func<double>? clockMs=null,int? seed=null)
    {
        var stopwatch=Stopwatch.StartNew();clock=clockMs??(()=>stopwatch.Elapsed.TotalMilliseconds);
        Flight=new Flight(seed??Environment.TickCount);
    }
    public GameOverState State {get; private set;}
    public string HighScoreKey=>Flight.Assisted?"starfall-continued":"starfall-1p";
    public string HighScoreTitle=>"STARFALL";
    public int FinalScore=>Flight.Score;
    public void HandleInput(IPlayerConsole console)
    {
        var stick=console.ReadJoystick();var b=console.ReadButtons();
        dx=stick.IsLeft()?-1:stick.IsRight()?1:0;
        dy=stick.IsUp()?1:stick.IsDown()?-1:0;gun=b.IsRedPushed();
        bool green=b.IsGreenPushed(),blue=b.IsBluePushed();
        bool greenTap=green&&!greenWas,redTap=gun&&!redWas;
        missile|=greenTap;roll|=blue&&!blueWas;greenWas=green;blueWas=blue;redWas=gun;
        if(Flight.Phase==Phase.Lost)
        {
            missile=roll=false;
            if(ending>20&&greenTap){Flight.Continue();ending=0;gun=false;}
            else if(ending>20&&redTap)ending=600;
        }
        var f=Flight;
        var lights=f.Phase==Phase.Lost?(true,ending%30<15,false,false):(!f.Over,!f.Over&&f.Missiles>0&&(f.LockCount==0||f.Tick%12<6),!f.Over&&f.RollCool==0,false);
        if(lights!=lastLights||f.Tick-lightTick>30)
        {console.LightButtons(red:lights.Item1,green:lights.Item2,blue:lights.Item3,yellow:lights.Item4);lastLights=lights;lightTick=f.Tick;}
    }
    public void Update()
    {
        const double tickMs=1000.0/Flight.Hz;
        double now=clock();if(double.IsNaN(last))last=now-tickMs;
        accumulated+=Math.Clamp(now-last,0,150);last=now;
        int count=Math.Min(8,(int)(accumulated/tickMs));accumulated%=tickMs;
        for(int i=0;i<count;i++)
        {
            if(Flight.Over){Flight.Events.Clear();view.Tick(Flight);if(++ending>=(Flight.Phase==Phase.Lost?600:180))State=GameOverState.EndOfGame;continue;}
            Flight.Step(new Input(dx,dy,gun,missile,roll));missile=roll=false;
            view.Tick(Flight);
            foreach(var e in Flight.Events)
                switch(e.Kind)
                {
                    case Cue.Gun:Sfx.PlayVaried(Sfx.Shoot,.28f);break;
                    case Cue.Lock:Sfx.Play(Sfx.Tick,.6f,1.5f);break;
                    case Cue.Missile:Sfx.Play(Sfx.Launch,.65f);break;
                    case Cue.Roll:Sfx.Play(Sfx.Whoosh,.6f);break;
                    case Cue.Explosion:Sfx.PlayVaried(Sfx.Explosion,.65f);break;
                    case Cue.EnemyFire:Sfx.Play(Sfx.EnemyShot,.3f);break;
                    case Cue.Supply:Sfx.Play(Sfx.Pickup);break;
                    case Cue.NearMiss:Sfx.Play(Sfx.Coin,.4f);break;
                    case Cue.Boss:Sfx.Play(Sfx.Warning);break;
                    case Cue.Sector:Sfx.Play(Sfx.Arcade.GameStart);break;
                    case Cue.Victory:Sfx.Play(Sfx.BigClear);break;
                }
        }
        PlayMusic();
    }

    /// <summary>The sector's theme, faster for its second half and the jump out; the capital ship has its own, faster once it's half beaten.</summary>
    private void PlayMusic()
    {
        var f=Flight;
        if(f.Over)return;
        if(f.Boss is {} boss)music.Play(StarfallMusic.Boss,boss.Hp*2<boss.MaxHp?1:0);
        else music.Play(StarfallMusic.Sectors[f.Sector],f.Phase==Phase.Jump||f.Phase==Phase.Flight&&f.PhaseTick>2100?1:0,f.Phase==Phase.Intro?.4f:.6f);
    }
    public void Draw(IDisplay display)=>view.Draw(display,Flight,Flight.Phase==Phase.Lost?Math.Max(0,(600-ending+59)/60):-1);
}
