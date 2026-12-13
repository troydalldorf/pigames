using System.Numerics;

namespace Starfall;

public enum ObjectKind { Rock, Debris, Fighter, Hunter, Gunship, Supply, Boss }
public enum Phase { Intro, Flight, Boss, Jump, Victory, Lost }
public enum Cue { Gun, Missile, Lock, Roll, Hit, Explosion, EnemyFire, Supply, NearMiss, Boss, Sector, Victory }
public readonly record struct Input(int X, int Y, bool Gun, bool Missile, bool Roll);
public readonly record struct Event(Cue Kind, Vector3 Position);
public sealed class Body
{
    public ObjectKind Kind;
    public Vector3 P, V, Old;
    public float Radius, Angle, OriginX, OriginY;
    public int Hp, MaxHp, Age, Lock, Seed;
    public bool Dead, Passed;
    public bool Enemy => Kind is ObjectKind.Fighter or ObjectKind.Hunter or ObjectKind.Gunship or ObjectKind.Boss;
}
public sealed class Bolt
{
    public Vector3 P, V, Old;
    public bool Enemy, Homing;
    public Body? Target;
    public int Life, Damage;
    public bool Dead;
}

/// <summary>Deterministic 60 Hz forward flight. Positions and collisions are in world space.</summary>
public sealed class Flight
{
    public const int Hz = 60;
    public const float Speed = 1.5f, Focal = 64, ShipRadius = 1.2f, ShipDepth = 9;
    public static readonly string[] SectorNames = { "SHATTERED BELT", "EMBER NEBULA", "RINGFALL", "LAST GATE" };
    public static readonly string[] BossNames = { "RAIDER CARRIER", "HUNTER GUNSHIP", "RING SENTRY", "DREADNOUGHT" };
    private Random random;
    private readonly int seed;
    public readonly List<Body> Bodies = new();
    public readonly List<Bolt> Shots = new();
    public readonly List<Event> Events = new();
    public int Tick, Sector, PhaseTick, Score, Lives = 3, Missiles = 40, RollCool, Spin, Invulnerable, Chain, LastKill = -1000;
    public int SectorDeaths, GunCool, SectorScoreStart;
    public bool Assisted { get; private set; }
    public Phase Phase = Phase.Intro;
    public float X, Y, Z, Vx, Vy, Bank;
    public bool Over => Phase is Phase.Victory or Phase.Lost;
    public Vector3 Ship => new(X, Y, Z + ShipDepth);
    public Vector3 Camera => new(X, Y + 2.6f, Z);
    public float Roll => Bank + (Spin > 0 ? MathF.Tau * (1 - Spin / 40f) : 0);
    public int LockCount => Bodies.Count(b => b.Enemy && !b.Dead && b.Lock >= 22);
    public Body? Boss => Bodies.FirstOrDefault(b => b.Kind == ObjectKind.Boss && !b.Dead);
    public bool BossOpen => Boss is { Age: var age } && age % 360 >= 115;
    public Flight(int seed = 42, int sector = 0) { this.seed=seed; Sector = Math.Clamp(sector, 0, SectorNames.Length - 1); random = new Random(seed+Sector*997); }
    private float R(float a, float b) => a + (float)random.NextDouble() * (b-a);
    private void Emit(Cue cue, Vector3 p) => Events.Add(new Event(cue, p));

    public bool Project(Vector3 p, out float x, out float y, out float depth)
    {
        var q = p - Camera; depth = q.Z; x = y = 0;
        if (depth <= .8f) return false;
        float a = q.X * Focal / depth, b = -q.Y * Focal / depth, c = MathF.Cos(Roll), s = MathF.Sin(Roll);
        x = 32 + a*c + b*s; y = 32 - a*s + b*c;
        return true;
    }
    public static float SweptDistanceSquared(Vector3 a, Vector3 b)
    {
        Vector3 delta = b-a; float len = delta.LengthSquared();
        float t = len > .00001f ? Math.Clamp(-Vector3.Dot(a,delta)/len,0,1) : 0;
        return (a+delta*t).LengthSquared();
    }
    public Body Add(ObjectKind kind, Vector3 position, float radius, int hp = 1)
    {
        var b = new Body { Kind=kind, P=position, Old=position, Radius=radius, Hp=hp, MaxHp=hp,
            OriginX=position.X, OriginY=position.Y, Seed=random.Next(10000) };
        Bodies.Add(b); return b;
    }
    private void SetPhase(Phase phase) { Phase = phase; PhaseTick = 0; }
    private void BeginSector()
    {
        Bodies.Clear(); Shots.Clear(); SectorDeaths = 0; X=Y=Vx=Vy=Bank=0;
        Missiles=Math.Max(40,Missiles); RollCool=Spin=GunCool=Invulnerable=Chain=0; LastKill=-1000;
        random=new Random(seed+Sector*997); SectorScoreStart=Score; SetPhase(Phase.Intro); Emit(Cue.Sector,Ship);
    }
    public void Continue()
    {
        if(Phase!=Phase.Lost)return;
        Assisted=true;Score=SectorScoreStart;Lives=3;Missiles=40;Events.Clear();BeginSector();
    }
    private void RockGroup()
    {
        // Each group has a guaranteed center gap; additional alternate gap via staggered ring.
        // A group arrives > 2 seconds ahead, allowing the joystick to reach it.
        float gx = R(-15,15), gy = R(-12,12), z = Z+240;
        for (int i=0;i<7+Sector;i++)
        {
            float a = i * MathF.Tau/(7+Sector)+R(-.10f,.10f);
            float ring=R(20,26), radius=R(4.5f,8.5f);
            var rock=Add(ObjectKind.Rock,new Vector3(gx+MathF.Cos(a)*ring,gy+MathF.Sin(a)*ring,z+R(-9,9)),radius);
            rock.V=new Vector3(R(-.018f,.018f),R(-.018f,.018f),0);
        }
        for(int i=0;i<3;i++)
        {
            var debris=Add(ObjectKind.Debris,new Vector3(gx+R(-25,25),gy+R(-24,24),z+R(20,70)),R(1.1f,2f));
            debris.V=new Vector3(R(-.04f,.04f),R(-.04f,.04f),0);
        }
    }
    private void Wave()
    {
        int n=3+Sector/2; float x=R(-16,16), y=R(-10,12);
        for(int i=0;i<n;i++)
        {
            var kind = i==n-1 && Sector>0 ? ObjectKind.Hunter : ObjectKind.Fighter;
            var b=Add(kind,new Vector3(x+(i-(n-1)/2f)*8,y+MathF.Abs(i-(n-1)/2f)*2,Z+220+i*17),2.6f,kind==ObjectKind.Hunter?3:2);
            b.V.Z=.25f;
        }
        if(Sector>0 && PhaseTick%960<360) Add(ObjectKind.Gunship,new Vector3(x*.6f,y,Z+260),4.8f,8+Sector);
    }
    private void SpawnBoss()
    {
        Bodies.Clear(); Shots.Clear(); SetPhase(Phase.Boss);
        Add(ObjectKind.Boss,new Vector3(X,Y+1,Z+170),19,54+Sector*16);
        Emit(Cue.Boss,Ship);
    }
    public void Step(Input input)
    {
        Events.Clear(); if(Over)return;
        Tick++; PhaseTick++;
        if(RollCool>0)RollCool--; if(Spin>0)Spin--; if(Invulnerable>0)Invulnerable--; if(GunCool>0)GunCool--;
        var oldShip=Ship;
        Vx=input.X!=0?Math.Clamp(Vx+input.X*.072f,-.65f,.65f):Vx*.85f;
        Vy=input.Y!=0?Math.Clamp(Vy+input.Y*.072f,-.65f,.65f):Vy*.85f;
        X=Math.Clamp(X+Vx,-40,40);Y=Math.Clamp(Y+Vy,-34,34);Z+=Speed;
        Bank+=(Vx*.65f-Bank)*.14f;
        if(Phase==Phase.Intro)
        {
            if(PhaseTick==1) Emit(Cue.Sector,Ship);
            if(PhaseTick==100) RockGroup();
            if(PhaseTick>=180)SetPhase(Phase.Flight);
        }
        else if(Phase==Phase.Flight)
        {
            if(PhaseTick%300==1)RockGroup();
            if(PhaseTick%420==150)Wave();
            if(PhaseTick==2100)Add(ObjectKind.Supply,new Vector3(X,Y,Z+200),7);
            if(PhaseTick>=4200)SpawnBoss();
        }
        else if(Phase==Phase.Jump)
        {
            if(PhaseTick>=180)
            {
                if(Sector==SectorNames.Length-1){SetPhase(Phase.Victory);Emit(Cue.Victory,Ship);return;}
                Sector++; BeginSector();
            }
            return;
        }
        if(input.Roll && RollCool==0)
        {
            RollCool=150;Spin=40;Emit(Cue.Roll,Ship);
            foreach(var b in Shots) if(b.Enemy&&b.Homing)b.Dead=true;
        }
        if(input.Gun&&GunCool==0)
        {
            GunCool=5; Fire(Ship+new Vector3(-.65f,0,0),new Vector3(0,0,7.5f),false,false,1);
            Fire(Ship+new Vector3(.65f,0,0),new Vector3(0,0,7.5f),false,false,1);Emit(Cue.Gun,Ship);
        }
        if(input.Missile && Missiles>0)
        {
            foreach(var b in Bodies.Where(b=>b.Enemy&&!b.Dead&&b.Lock>=22).OrderBy(b=>b.P.Z).Take(Math.Min(4,Missiles)))
            {
                var shot=Fire(Ship,new Vector3(0,0,5),false,true,6);shot.Target=b;Missiles--;b.Lock=0;Emit(Cue.Missile,Ship);
            }
        }
        foreach(var b in Bodies)
        {
            if(b.Dead)continue;
            b.Old=b.P;b.Age++;b.Angle+=.012f+(b.Seed%7)*.002f;
            if(b.Kind==ObjectKind.Boss)
            {
                float z=Z+Math.Max(55,170-b.Age*.65f);
                b.P=new Vector3(MathF.Sin(b.Age*.013f)*12,MathF.Cos(b.Age*.009f)*7+2,z);
                if(b.Age>180&&b.Age%110==0)
                {
                    for(int i=-1;i<=1;i++) EnemyShot(b.P+new Vector3(i*12,0,0),i==0&&Sector>0);
                    if(Sector>=2) { EnemyShot(b.P+new Vector3(-8,7,0),false); EnemyShot(b.P+new Vector3(8,-7,0),false); }
                }
            }
            else if(b.Enemy)
            {
                b.P+=b.V;
                b.P.X=b.OriginX+MathF.Sin(b.Age*.024f+b.Seed)* (b.Kind==ObjectKind.Hunter?12:6);
                b.P.Y=b.OriginY+MathF.Cos(b.Age*.022f+b.Seed)*4;
                float dz=b.P.Z-Z;
                if(dz>55&&dz<140&&b.Age%95==0)EnemyShot(b.P,b.Kind==ObjectKind.Hunter);
            }
            else b.P+=b.V;
            float radius=b.Radius+ShipRadius;
            float distance=SweptDistanceSquared(b.Old-oldShip,b.P-Ship);
            if(b.Kind==ObjectKind.Supply)
            {
                if(distance<radius*radius)
                { Missiles=Math.Min(60,Missiles+25);Score+=250;b.Dead=true;Emit(Cue.Supply,b.P); }
            }
            else if(b.Kind!=ObjectKind.Boss&&distance<radius*radius)
            {
                // Roll never grants rock/ship collision immunity.
                if(Invulnerable==0){Hit();b.Dead=true;}
            }
            else if(b.Kind==ObjectKind.Rock&&!b.Passed&&b.P.Z<Ship.Z&&b.Old.Z>=oldShip.Z)
            {
                b.Passed=true;
                if(distance<(radius+3)*(radius+3)&&Invulnerable==0){Score+=25;Emit(Cue.NearMiss,b.P);}
            }
            if(b.P.Z<Z-15)b.Dead=true;
            if(b.Enemy && !b.Dead)
            {
                var delta=b.P-Ship;
                bool aim=delta.Z>10&&delta.Z<240 && (new Vector2(delta.X,delta.Y)).Length()< Math.Max(b.Radius,delta.Z*.14f);
                if(aim && (b.Lock>=22||LockCount<4))
                { if(b.Lock<22&&++b.Lock==22)Emit(Cue.Lock,b.P); }
                else b.Lock=Math.Max(0,b.Lock-2);
            }
        }
        if(Over)return;
        StepShots(oldShip);
        Bodies.RemoveAll(b=>b.Dead);
        Shots.RemoveAll(s=>s.Dead);
        if(Phase==Phase.Boss&&Boss==null)
        {
            if(SectorDeaths==0)Lives=Math.Min(5,Lives+1);
            Score+=2000;Bodies.Clear();Shots.Clear();SetPhase(Phase.Jump);Emit(Cue.Victory,Ship);
        }
    }
    private Bolt Fire(Vector3 p,Vector3 v,bool enemy,bool homing,int damage)
    {
        var s=new Bolt{P=p,Old=p,V=v,Enemy=enemy,Homing=homing,Damage=damage,Life=130};
        Shots.Add(s);return s;
    }
    private void EnemyShot(Vector3 p,bool homing)
    {
        var direction=Vector3.Normalize(Ship-p);
        Fire(p,direction*(homing?1.65f:2.1f),true,homing,1);
        Emit(Cue.EnemyFire,p);
    }
    private void StepShots(Vector3 oldShip)
    {
        foreach(var s in Shots)
        {
            if(s.Dead)continue;
            s.Old=s.P;
            if(s.Homing)
            {
                Vector3? target=s.Enemy?Ship:s.Target is {Dead:false} b?b.P:null;
                if(target.HasValue)
                {
                    var d=target.Value-s.P;
                    if(d.LengthSquared()>.01f)s.V=Vector3.Lerp(s.V,Vector3.Normalize(d)*(s.Enemy?1.65f:5.8f),.1f);
                }
            }
            s.P+=s.V;s.Life--;
            if(s.Life<=0||s.P.Z<Z-15){s.Dead=true;continue;}
            if(s.Enemy)
            {
                if(SweptDistanceSquared(s.Old-oldShip,s.P-Ship)<2.3f*2.3f)
                {
                    s.Dead=true;
                    if(Invulnerable==0 && !(Spin>0&&s.Homing))Hit();
                }
                continue;
            }
            Body? closest=null;float z=float.MaxValue;
            foreach(var b in Bodies)
            {
                if(b.Dead||b.Kind==ObjectKind.Supply)continue;
                float rr=b.Kind==ObjectKind.Boss?9:b.Radius;
                if(SweptDistanceSquared(s.Old-b.Old,s.P-b.P)>rr*rr||b.P.Z>=z)continue;
                closest=b;z=b.P.Z;
            }
            if(closest is not {} hit)continue;
            s.Dead=true;
            if(hit.Kind==ObjectKind.Rock)continue;
            if(hit.Kind==ObjectKind.Boss&&!BossOpen){Emit(Cue.Hit,hit.P);continue;}
            hit.Hp-=s.Damage;Emit(Cue.Hit,hit.P);
            if(hit.Hp<=0)
            {
                hit.Dead=true;Emit(Cue.Explosion,hit.P);
                if(hit.Enemy&&hit.Kind!=ObjectKind.Boss)
                {
                    Chain=Tick-LastKill<120?Math.Min(8,Chain+1):1;LastKill=Tick;
                    Score+=(hit.Kind==ObjectKind.Gunship?500:hit.Kind==ObjectKind.Hunter?200:100)*Chain;
                }
            }
        }
    }
    private void Hit()
    {
        if(Invulnerable>0||Over)return;
        Lives--;SectorDeaths++;Chain=0;Invulnerable=140;Emit(Cue.Explosion,Ship);
        if(Lives<=0)SetPhase(Phase.Lost);
    }
}
