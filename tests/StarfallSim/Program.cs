using System.Numerics;
using Starfall;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off"); // The sim's clock runs far faster than the speaker.
static void Check(bool b,string name) { if(!b)throw new Exception(name); Console.WriteLine("PASS "+name); }
static Flight Active(int seed=42) => new(seed){Phase=Phase.Flight,PhaseTick=100};
static void Step(Flight f,int ticks,Input input=default){for(int i=0;i<ticks;i++)f.Step(input);}

Check(Flight.SweptDistanceSquared(new Vector3(0,0,-10),new Vector3(0,0,10))<.001f,"swept collision crosses zero");
Check(Flight.SweptDistanceSquared(new Vector3(4,0,-10),new Vector3(4,0,10))>15.9f,"swept collision misses offset object");
var a=Active();var b=Active();
for(int i=0;i<600;i++)
{
    var input=new Input(i%180<90?1:-1,i%120<60?1:-1,true,i%80==0,i%180==0);
    a.Step(input); b.Step(input);
}
Check(a.Ship==b.Ship&&a.Score==b.Score&&a.Lives==b.Lives&&a.Bodies.Count==b.Bodies.Count&&a.Bodies.Select(t=>t.P).SequenceEqual(b.Bodies.Select(t=>t.P)),"deterministic seeded flight");
var rock=Active();rock.Add(ObjectKind.Rock,rock.Ship+new Vector3(0,0,6),4);
Step(rock,5,new Input(0,0,false,false,true));
Check(rock.Lives==2&&rock.Invulnerable>0,"roll does not prevent rock collisions");
var far=Active();far.Add(ObjectKind.Rock,far.Ship+new Vector3(0,0,100),5);far.Step(default);
Check(far.Lives==3,"screen overlap at distance is not collision");
var near=Active();near.Add(ObjectKind.Rock,near.Ship+new Vector3(7,0,3),4);Step(near,5);
Check(near.Lives==3&&near.Score==25,"near miss scores once");
var lockOn=Active();var target=lockOn.Add(ObjectKind.Fighter,lockOn.Ship+new Vector3(0,0,120),3,10);Step(lockOn,25);
Check(lockOn.LockCount==1,"lock acquired");
int ammo=lockOn.Missiles;lockOn.Step(new Input(0,0,false,true,false));
Check(lockOn.Missiles==ammo-1&&lockOn.Shots.Any(s=>s.Target==target),"locked missile launches");
var noLock=Active();noLock.Step(new Input(0,0,false,true,false));Check(noLock.Missiles==40,"no lock does not consume ammo");
var dodge=Active();dodge.Shots.Add(new Bolt{P=dodge.Ship+new Vector3(0,0,7),Enemy=true,Homing=true,Life=60,V=new Vector3(0,0,-3)});
dodge.Step(new Input(0,0,false,false,true));Check(dodge.Shots.Count==0&&dodge.Lives==3,"roll breaks guided fire");
var supply=Active();supply.Missiles=12;supply.Add(ObjectKind.Supply,supply.Ship+new Vector3(0,0,5),7);supply.Step(default);
Check(supply.Missiles==37&&supply.Score==250,"resupply collision awards ammo and score");
var boss=Active();boss.PhaseTick=4199;boss.Step(default);Check(boss.Phase==Phase.Boss&&boss.Boss!=null,"capital ship spawns");
boss.Boss!.Dead=true;boss.Step(default);Check(boss.Phase==Phase.Jump&&boss.Score==2000,"boss clear enters jump");
Step(boss,180);Check(boss.Sector==1&&boss.Phase==Phase.Intro,"jump starts next sector");
var retry=Active();retry.Score=1234;retry.SectorScoreStart=500;retry.Phase=Phase.Lost;retry.Lives=0;retry.Continue();
Check(retry.Assisted&&retry.Lives==3&&retry.Score==500&&retry.Phase==Phase.Intro,"checkpoint continue resets score and separates assisted runs");
var view=new SpaceView();var frame=Active(88);
frame.Add(ObjectKind.Rock,new Vector3(-13,-2,48),8);
frame.Add(ObjectKind.Rock,new Vector3(16,-6,42),10);
frame.Add(ObjectKind.Fighter,new Vector3(3,5,85),4);
view.Render(frame);Check(view.Frame.Px.Length==4096&&view.Frame.Px.Distinct().Count()>120,"64x64 lit render contains varied colors");
// Music: every sector has its own key, the capital ship its own tune, and it stops when the run is lost.
{
    double ms=0;var game=new StarfallGame(()=>ms,42);
    void Update(int n){for(int i=0;i<n;i++){ms+=1000.0/60;game.Update();}}
    for(int sector=0;sector<Flight.SectorNames.Length;sector++)
    {
        game.Flight.Sector=sector;game.Flight.Phase=Phase.Flight;game.Flight.PhaseTick=100;Update(5);
        Check(Core.Sounds.Audio.PlayCount($"starfall sector {sector+1}")>0,$"music: starfall sector {sector+1} plays");
    }
    game.Flight.PhaseTick=4199;Update(5);
    Check(Core.Sounds.Audio.PlayCount("starfall boss")>0,"music: starfall boss plays");
}
if(args.Length>0)
{
    Directory.CreateDirectory(args[0]);
    void Save(string name,Flight f)
    {
        view.Render(f);
        using var stream=File.Create(Path.Combine(args[0],name+".ppm"));
        using var writer=new BinaryWriter(stream);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n"));
        foreach(var c in view.Frame.Px){writer.Write(c.R);writer.Write(c.G);writer.Write(c.B);}
    }
    Save("belt",frame);frame.Sector=1;frame.Events.Add(new Event(Cue.Explosion,new Vector3(14,-2,45)));view.Tick(frame);Save("nebula",frame);
    frame.Sector=2;frame.Phase=Phase.Boss;frame.Add(ObjectKind.Boss,new Vector3(0,3,58),19,80).Age=160;Save("boss",frame);
}
