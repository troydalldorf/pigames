using System.Drawing;
using Core;
using Core.Display;
using GearWorks;

Environment.SetEnvironmentVariable("ARCADE_AUDIO", "off");
int failures = 0;
void Check(bool ok, string name)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
    if (!ok) failures++;
}

var directions = new[] {(1,0,JoystickDirection.Right),(-1,0,JoystickDirection.Left),(0,1,JoystickDirection.Down),(0,-1,JoystickDirection.Up)};
foreach (var level in Workshop.Levels)
{
    var known = Transmission.Trace(level, level.SolutionState);
    var initial = Transmission.Trace(level, level.InitialState);
    var nearest = Transmission.NearestSolution(level, level.InitialState);
    Check(known.Solved && !initial.Solved && nearest is uint s && Transmission.Trace(level,s).Solved,
        $"{level.Name}: physical solution; unsolved start; valid hint");
    if (!known.Solved)
        Console.WriteLine("     targets: "+string.Join(", ", level.Outputs.Select(i=>$"{level.Mounts[i].Target?.Label} / {known.Speeds[i]?.Label ?? "STOP"}"))+" jams "+string.Join(",",known.Jams));
    if (nearest is uint best)
    {
        int bestCost = level.Editable.Count(i => level.WheelAt(best,i)!=level.WheelAt(level.InitialState,i));
        // Independently check all arrangements strictly closer than the hint's solution.
        bool Closer(int at, uint s, int distance)
        {
            if (distance >= bestCost) return false;
            if (at == level.Editable.Count) return Transmission.Trace(level,s).Solved;
            int i=level.Editable[at];
            return Enum.GetValues<Wheel>().Where(level.Mounts[i].Allows)
              .Any(w=>Closer(at+1,GearLevel.WithWheel(s,i,w),distance+(w==level.WheelAt(level.InitialState,i)?0:1)));
        }
        Check(!Closer(0,level.InitialState,0),$"{level.Name}: hint minimizes edited shafts");
    }
    bool connected = true;
    for (int start=0; start<level.Mounts.Count; start++)
    {
        var seen=new HashSet<int>{start}; var q=new Queue<int>();q.Enqueue(start);
        while(q.TryDequeue(out int i))
            foreach(var (dx,dy,_) in directions)
            { int next=level.Neighbor(i,dx,dy); if(seen.Add(next))q.Enqueue(next); }
        connected &= seen.Count==level.Mounts.Count;
    }
    Check(connected,$"{level.Name}: every shaft reachable from both seats");
}

Check(new Ratio(6,4)==new Ratio(3,2) && new Ratio(3,2).Mesh(4,6)==new Ratio(-1),"rational ratios reduce and reverse exactly");
var jam=Workshop.Levels.Single(l=>l.Name=="JAM RELEASE");
Check(Transmission.Trace(jam,jam.InitialState).Jams.Any(j=>j.LockedLoop),"a powered odd-length loop locks");
var overlap=Workshop.Levels.Single(l=>l.Name=="SWITCH YARD");
Check(Transmission.Trace(overlap,overlap.InitialState).Jams.Any(j=>!j.LockedLoop),"overlapping gear teeth jam");
var dual=Workshop.Levels.Single(l=>l.Name=="TWO DECKS");
var two=Transmission.Trace(dual,dual.SolutionState);
Check(two.Solved && two.Speeds[dual.Outputs[0]]==new Ratio(1,2) && two.Meshes.Any(m=>m.Deck==Deck.Rear),"compound axle changes speed between independent decks");
var high=Workshop.Levels.Single(l=>l.Name=="OVERDRIVE");
Check(Transmission.Trace(high,high.SolutionState).Speeds[high.Outputs[0]]==new Ratio(-9,2),"compound transmission produces a true 4.5x reverse ratio");
var speed=Workshop.Levels.Single(l=>l.Name=="SPEED UP");
var incorrect=GearLevel.WithWheel(speed.SolutionState,speed.Outputs[0],Wheel.Medium);
Check(!Transmission.Trace(speed,incorrect).Solved,"wrong output wheel is rejected even if connected or jammed");
if (failures > 0) return 1;

string? snaps=Environment.GetEnvironmentVariable("GEARWORKS_SNAP");
bool animate=Environment.GetEnvironmentVariable("GEARWORKS_ANIM")=="1";
if (snaps!=null) Directory.CreateDirectory(snaps);
var panel=new Panel();
var p1=new Pad();var p2=new Pad();
void Frame(GearWorksGame game, string? name = null)
{
    game.Draw(panel);
    panel.Record();
    if(name!=null && snaps!=null)
        File.WriteAllBytes(Path.Combine(snaps,name+".ppm"),System.Text.Encoding.ASCII.GetBytes("P6\n64 64\n255\n").Concat(panel.Pixels).ToArray());
}
void Tick(GearWorksGame game,int n=1)
{
    for(int i=0;i<n;i++){game.HandleInput(p1);game.Handle2PInput(p2);game.Update();Frame(game);}
}
void Tap(GearWorksGame g,Pad p,Buttons b)
{
    p.Buttons=b;Tick(g);p.Buttons=Buttons.None;Tick(g);
}
void Move(GearWorksGame g,int desired,int player=1)
{
    var pad=player==1?p1:p2;
    int start=g.Cursor(player);
    var seen=new HashSet<int>{start};var q=new Queue<int>();q.Enqueue(start);
    var path=new Dictionary<int,(int Parent,JoystickDirection Direction)>();
    while(q.TryDequeue(out int current))
    {
        if(current==desired)break;
        foreach(var (dx,dy,dir) in directions)
        { int next=g.Level.Neighbor(current,dx,dy); if(seen.Add(next)){q.Enqueue(next);path[next]=(current,dir);} }
    }
    var list=new Stack<JoystickDirection>();
    for(int i=desired;i!=start;){var p=path[i];list.Push(p.Direction);i=p.Parent;}
    while(list.TryPop(out var dir))
    {
        if(player==2)dir=dir switch {JoystickDirection.Right=>JoystickDirection.Left,JoystickDirection.Left=>JoystickDirection.Right,
            JoystickDirection.Up=>JoystickDirection.Down,_=>JoystickDirection.Up};
        pad.Stick=dir;Tick(g);pad.Stick=JoystickDirection.None;Tick(g);
    }
    if(g.Cursor(player)!=desired)throw new Exception("Cursor did not reach mount");
}
void Fit(GearWorksGame g,int i,Wheel wheel,int player=1)
{
    Move(g,i,player);
    for(int attempts=0;attempts<4 && g.Level.WheelAt(g.Arrangement,i)!=wheel;attempts++)Tap(g,player==1?p1:p2,Buttons.Green);
    if(g.Level.WheelAt(g.Arrangement,i)!=wheel)throw new Exception("Gear not fitted");
}

var solo=new GearWorksGame();
Frame(solo,"00-briefing");
p1.Buttons=Buttons.Green;Tick(solo,3);
Check(solo.Phase==WorkshopPhase.Briefing,"held launch button cannot also start mission");
p1.Buttons=Buttons.None;Tick(solo);Tap(solo,p1,Buttons.Green);
Check(solo.Phase==WorkshopPhase.Build && solo.Moves==0,"Green starts without placing a gear");
Frame(solo,"01-first");
int first=solo.Level.Editable[0];
uint before=solo.Arrangement;
Fit(solo,first,Wheel.Medium);
Check(solo.Result.Solved && solo.Result.Speeds[first]==new Ratio(-1),"first train really meshes and reverses the intermediate gear");
float oldAngle=solo.Angle(first);Tick(solo,3);
Check(solo.Angle(first)<oldAngle,"powered gear animation turns in the computed direction");
Tap(solo,p1,Buttons.Red);
Check(!solo.Result.Solved && solo.Arrangement!=before,"undo restores previous gear size, cancels clear");
Tap(solo,p1,Buttons.Blue);
Check(solo.Result.Solved && solo.Hints==1,"hint applies one gear edit");
Tick(solo,19);
Check(solo.Phase==WorkshopPhase.Running && solo.Score<1000,"machine starts after sustained power; hint has score cost");
Frame(solo,"02-powered");Tick(solo,90);

var coop=new GearWorksGame(true);Tick(coop);Tap(coop,p2,Buttons.Green);
Check(coop.Phase==WorkshopPhase.Build,"P2 can start co-op");
int second=coop.Level.Editable[0];
Move(coop,coop.Level.Outputs[0],2);
Check(coop.Cursor(2)!=coop.Cursor(1),"P2 has independent opposite-side cursor");
Move(coop,second,2);
p1.Buttons=p2.Buttons=Buttons.Green;Tick(coop);
p1.Buttons=p2.Buttons=Buttons.None;Tick(coop);
Check(coop.Moves==1,"simultaneous same-shaft clicks count once");
Fit(coop,second,Wheel.Medium,2);Tick(coop,19);
Check(coop.Phase==WorkshopPhase.Running,"P2 can fit gears and power shared machine");
Frame(coop,"03-coop");Tick(coop,90);

foreach(var game in new[]{solo,coop})
{
    int loops=0,lastRoom=-1;
    while(game.State==GameOverState.None && loops++<600)
    {
        if(game.Phase==WorkshopPhase.Build)
        {
            if(lastRoom!=game.LevelIndex) { Tick(game,5); Frame(game,$"room-{game.LevelIndex+1:00}-{game.HighScoreKey}"); lastRoom=game.LevelIndex; }
            var goal=game.Level.SolutionState;
            var edits=game.Level.Editable.Where(i=>game.Level.WheelAt(game.Arrangement,i)!=game.Level.WheelAt(goal,i)).ToArray();
            if(edits.Length>0)Fit(game,edits[0],game.Level.WheelAt(goal,edits[0]));
            else Tick(game,20);
        }
        else if(game.Phase==WorkshopPhase.Running)
        {
            Frame(game,$"power-{game.LevelIndex+1:00}-{game.HighScoreKey}");
            if(animate && game==solo && game.LevelIndex==Workshop.Levels.Count-1)
            {
                for(int f=0;f<28;f++){Frame(game,$"anim-{f:00}");Tick(game);}
                Tick(game,62);
            }
            else Tick(game,90);
        }
        else Tick(game,110);
    }
    Frame(game,$"finish-{game.HighScoreKey}");
    Check(game.State==(game==solo?GameOverState.ScoreComplete:GameOverState.TeamWins)&&game.LevelIndex==Workshop.Levels.Count-1&&game.Score>0,
        $"{game.HighScoreKey}: full campaign completes; {game.Score} points");
}
Check(panel.Avg <45 && panel.Peak <=44.1,$"cabinet mean max-channel brightness within budget (mean {panel.Avg:F1}, peak {panel.Peak:F1}/255)");
Check(panel.Min > 0 && panel.Frames > 100 && panel.Unique > 50,$"renderer produces distinct, nonblank bounded frames ({panel.Frames}, {panel.Unique} distinct)");
return failures==0?0:1;

sealed class Pad : IPlayerConsole
{
    public Buttons Buttons;
    public JoystickDirection Stick;
    public JoystickDirection ReadJoystick()=>Stick;
    public Buttons ReadButtons()=>Buttons;
    public void LightButtons(bool red,bool green,bool blue,bool yellow){}
}
sealed class Panel : IDisplay
{
    public int Width=>64;public int Height=>64;
    public byte[] Pixels {get;}=new byte[64*64*3];
    public int Frames {get;private set;}
    public double Peak {get;private set;}
    public double Min {get;private set;}=double.MaxValue;
    private double total;
    private readonly HashSet<uint> frameHashes=new();
    public int Unique=>frameHashes.Count;
    public double Avg=>total/Math.Max(1,Frames);
    public void Record()
    {
        double sum=0;for(int i=0;i<Pixels.Length;i+=3)sum+=Math.Max(Pixels[i],Math.Max(Pixels[i+1],Pixels[i+2]));
        sum/=4096;Peak=Math.Max(Peak,sum);Min=Math.Min(Min,sum);total+=sum;Frames++;
        uint hash=2166136261;foreach(byte b in Pixels)hash=unchecked((hash^b)*16777619);frameHashes.Add(hash);
    }
    public void SetPixel(int x,int y,Color c)
    {
        if((uint)x>=64||(uint)y>=64)throw new Exception($"Out of panel {x},{y}");
        int i=(y*64+x)*3;Pixels[i]=c.R;Pixels[i+1]=c.G;Pixels[i+2]=c.B;
    }
    public void Clear()=>Array.Clear(Pixels);
    public void Update(int? frameIntervalMs){}
    public void DrawCircle(int x,int y,int radius,Color color,Color? fillColor=null)=>throw new NotSupportedException();
    public void DrawLine(int x0,int y0,int x1,int y1,Color color)=>throw new NotSupportedException();
    public void DrawRectangle(int x,int y,int width,int height,Color color,Color? fillColor=null)=>throw new NotSupportedException();
}
