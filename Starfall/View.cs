using System.Drawing;
using System.Numerics;
using Core.Display;
using Core.Fonts;
using Sunstrike.Bits;

namespace Starfall;

/// <summary>Full-space world pass on Sunstrike's HDR Scene. Opaque surfaces write nearest depth;
/// emissive effects reuse the original glow and post-process. HUD is deliberately drawn last.</summary>
public sealed class SpaceView
{
    private readonly Scene scene = new();
    public readonly Canvas Frame = new();
    private readonly Random rng = new(1183);
    private readonly List<Spark> sparks = new();
    private readonly List<Flash> flashes = new();
    private readonly Vector3[] stars = new Vector3[100];
    private readonly float[,] nebula = new float[128,128];
    private readonly Vector3[] keys = { new(1.15f,.85f,.56f), new(1.2f,.43f,.65f), new(.82f,.92f,1.2f), new(.55f,.75f,1.1f) };
    private readonly Vector3[] ambient = { new(.20f,.24f,.33f),new(.26f,.14f,.28f),new(.17f,.23f,.33f),new(.12f,.17f,.29f) };
    private readonly Vector3[] mist = { new(.045f,.069f,.13f),new(.16f,.035f,.10f),new(.055f,.065f,.16f),new(.035f,.085f,.105f) };
    private static readonly Vector3 Cyan = new(.17f,1.2f,2.25f), Fire = new(2.2f,.42f,.08f), Hot = new(2.8f,1.2f,.20f);
    private static readonly Color Hud = Color.FromArgb(152,231,239), Red = Color.FromArgb(255,110,95),
        Gold=Color.FromArgb(255,205,111);
    private sealed class Spark { public Vector3 P,V,C; public int Life,Max; }
    private sealed class Flash { public Vector3 P; public int Life,Max; public float Size; }
    public SpaceView()
    {
        for(int i=0;i<stars.Length;i++)stars[i]=new Vector3(R(-200,200),R(-180,180),R(18,340));
        for(int y=0;y<128;y++)for(int x=0;x<128;x++)
            nebula[x,y]=Scene.Fbm(x*.075f,y*.075f);
    }
    private float R(float a,float b)=>a+(float)rng.NextDouble()*(b-a);
    public void Tick(Flight f)
    {
        foreach(var e in f.Events)
        {
            if(e.Kind!=Cue.Explosion && e.Kind!=Cue.Hit && e.Kind!=Cue.Roll)continue;
            float scale=e.Kind==Cue.Explosion?1:e.Kind==Cue.Roll?.6f:.25f;
            if(flashes.Count<16)flashes.Add(new Flash{P=e.Position,Life=(int)(18+scale*18),Max=(int)(18+scale*18),Size=scale});
            int n=e.Kind==Cue.Explosion?24:5;
            for(int i=0;i<n&&sparks.Count<120;i++)
            {
                int life=rng.Next(12,35);
                sparks.Add(new Spark{P=e.Position,V=new Vector3(R(-.6f,.6f),R(-.6f,.6f),R(-.4f,1.4f))*scale,
                    C=e.Kind==Cue.Roll?Cyan:Vector3.Lerp(Fire,Hot,R(0,1)),Life=life,Max=life});
            }
        }
        foreach(var s in sparks){s.P+=s.V;s.Life--;}
        sparks.RemoveAll(s=>s.Life<=0 || s.P.Z<f.Z-5);
        foreach(var s in flashes)s.Life--;
        flashes.RemoveAll(s=>s.Life<=0||s.P.Z<f.Z-6);
    }
    private static Vector3 KeyDirection(int sector) => Vector3.Normalize(new Vector3(sector==1?.85f:-.8f,.8f,-1));
    private void Light(Vector3 p,Vector3 c,float i,float r)
    { scene.Lights.Add(new Light(p.X,p.Y,p.Z,c,i,r)); }
    private void CollectLights(Flight f)
    {
        scene.Lights.Clear();scene.Amb=ambient[f.Sector];
        Light(f.Ship+new Vector3(0,0,-1),Cyan,.8f,12);
        foreach(var s in flashes.OrderByDescending(s=>s.Size*s.Life).Take(6))
            Light(s.P,Fire,2.8f*s.Size*s.Life/s.Max,13);
        foreach(var s in f.Shots.Where(s=>s.Homing||s.Enemy).OrderBy(s=>Math.Abs(s.P.Z-f.Z)).Take(5))
            Light(s.P,s.Enemy?Fire:Cyan,.72f,8);
        if(f.Boss is {} boss) Light(boss.P-new Vector3(0,0,4),f.BossOpen?Fire:Cyan,1.1f,16);
    }
    private Vector3 Shade(Flight f, Vector3 pos, Vector3 n, Vector3 material)
    {
        var directional=MathF.Max(0,Vector3.Dot(n,KeyDirection(f.Sector)));
        // LightAt is the shared Sunstrike point-light shading function. Add a directional
        // surface response for a stronger terminator, while keeping ambient fill readable.
        Vector3 local=scene.LightAt(pos.X,pos.Y,pos.Z);
        return material*(local+keys[f.Sector]*directional);
    }
    private void Opaque(int x,int y,float z,Vector3 c)
    {
        if((uint)x>=64||(uint)y>=64)return;
        int i=y*64+x;if(z>=scene.Zb[i])return;
        scene.Put(x,y,z,c);scene.Zb[i]=z;
    }
    private void Background(Flight f)
    {
        Array.Fill(scene.Zb,float.MaxValue);
        float cos=MathF.Cos(f.Roll),sin=MathF.Sin(f.Roll);
        float cx=f.Sector==2?2:56,cy=f.Sector==2?-8:-10,r=f.Sector==2?35:30;
        for(int y=0;y<64;y++)for(int x=0;x<64;x++)
        {
            float sx=(x-31.5f)*cos-(y-31.5f)*sin+32,sy=(x-31.5f)*sin+(y-31.5f)*cos+32;
            int nx=((int)(sx+f.X*.13f)+128)&127,ny=((int)(sy-f.Y*.13f)+128)&127;
            float n=nebula[nx,ny],band=MathF.Exp(-MathF.Pow((sy-22+MathF.Sin(sx*.11f)*8)/15,2));
            var col=new Vector3(.008f,.012f,.024f)+mist[f.Sector]*(n*n*band*2);
            if(f.Sector!=1)
            {
                float u=(sx-cx+f.X*.035f)/r,v=(sy-cy-f.Y*.035f)/r,q=u*u+v*v;
                if(q<1)
                {
                    float h=MathF.Sqrt(1-q);var normal=new Vector3(u,-v,-h);
                    float light=.15f+Math.Max(0,Vector3.Dot(normal,KeyDirection(f.Sector)));
                    float bands=.7f+.3f*MathF.Sin(v*25+MathF.Sin(u*5)*1.4f+n*2);
                    var baseColor=f.Sector==2?new Vector3(.34f,.26f,.44f):new Vector3(.13f,.26f,.45f);
                    col=baseColor*(light*bands)+new Vector3(.11f,.21f,.30f)*MathF.Pow(1-h,5);
                }
                if(f.Sector==2)
                {
                    float rx=(sx-cx)*.94f+(sy-cy)*.3f,ry=(sy-cy)*.94f-(sx-cx)*.3f;
                    float ring=MathF.Sqrt(rx*rx+ry*ry*5.2f);
                    if(ring>r*1.10f&&ring<r*1.53f&&(q>1||ry>0))
                        col=Vector3.Lerp(col,new Vector3(.33f,.36f,.42f),.2f+.4f*MathF.Abs(MathF.Sin(ring*1.8f)));
                }
            }
            int i=(y*64+x)*3;scene.Fb[i]=col.X;scene.Fb[i+1]=col.Y;scene.Fb[i+2]=col.Z;
        }
        // Moving 3D stars (the wrap is behind the camera). They stretch in jump space.
        for(int i=0;i<stars.Length;i++)
        {
            Vector3 p=stars[i];float dz=18+((p.Z-f.Z*(f.Phase==Phase.Jump?2.7f:1))%340+340)%340;
            p.Z=f.Z+dz;
            if(!f.Project(p,out float x,out float y,out _))continue;
            float v=.13f+.34f*(1-dz/360);var color=new Vector3(v*.8f,v*.9f,v);
            scene.Add(x,y,color);
            if(dz<70||f.Phase==Phase.Jump)
            { float k=f.Phase==Phase.Jump?.24f:.06f;scene.Line(x,y,x+(x-32)*k,y+(y-32)*k,color*.5f); }
        }
    }
    private void Rock(Flight f, Body b)
    {
        if(!f.Project(b.P,out var cx,out var cy,out var z))return;
        float radius=b.Radius*Flight.Focal/z;
        if(radius<.75f){scene.Put((int)cx,(int)cy,z,Shade(f,b.P,new Vector3(0,0,-1),new Vector3(.45f,.36f,.30f)));return;}
        int x0=Math.Max(0,(int)MathF.Floor(cx-radius*1.15f)),x1=Math.Min(63,(int)MathF.Ceiling(cx+radius*1.15f));
        int y0=Math.Max(0,(int)MathF.Floor(cy-radius*1.15f)),y1=Math.Min(63,(int)MathF.Ceiling(cy+radius*1.15f));
        float rot=f.Roll+b.Angle,cs=MathF.Cos(rot),sn=MathF.Sin(rot);
        for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
        {
            float u=(x+.5f-cx)/radius,v=(y+.5f-cy)/radius;
            float a=u*cs-v*sn,d=u*sn+v*cs,theta=MathF.Atan2(d,a);
            float edge=1+.08f*MathF.Sin(theta*5+b.Seed)+.07f*MathF.Cos(theta*3+b.Seed);
            float q=(u*u+v*v)/(edge*edge);if(q>=1)continue;
            float front=MathF.Sqrt(1-q),depth=Math.Max(.9f,z-b.Radius*front);
            // Seeded crater depression and mineral bands rotate with each rock.
            float crater=MathF.Exp(-((a+.26f)*(a+.26f)+(d+.15f)*(d+.15f))*22);
            float noise=Scene.Fbm(a*5+b.Seed*.1f,d*5+b.Seed*.07f);
            float rough=(noise-.5f)*.5f;
            Vector3 n=Vector3.Normalize(new Vector3(u+rough-crater*(a+.26f),-v-rough+crater*(d+.15f),-front));
            Vector3 p=b.P+new Vector3(u*b.Radius,-v*b.Radius,-front*b.Radius);
            var material=(f.Sector==1?new Vector3(.48f,.33f,.44f):new Vector3(.56f,.39f,.27f))*(.55f+noise*.65f-crater*.22f);
            Opaque(x,y,depth,Shade(f,p,n,material));
        }
    }
    private static readonly string[] ShipArt = {
        "......A......",".....ABA.....",".....ACA.....","....ABDBA....",
        "...AABDBAA...","..AABBDBBAA..",".ABBBEEEBBBA.","ABBAFEEEFABBA",
        "ABAF.FFF.FABA",".A.F.FFF.F.A.","...G..G..G..."
    };
    private static readonly string[] BossArt = {
        "..........AAAAAAA..........",".......AAAABBBBBAAAA.......",".....AAABBBCCCCBBBAAA......",
        "...AAABBBBBBBBBBBBBBAAA....",".AAABBBEEEBBBBBEEEBBBAAA...","AAABBBBBBCCCCCCCBBBBBBBAAA.",
        "AABBBBBCCCCDDDDCCCBBBBBBAA.","ABBBCCCCCDEEEEEDCCCCCCBBBA.","ABBBCCCCCDEGGGEDCCCCCCBBBA.",
        "AABBBBBCCDEGGGEDCCBBBBBBAA.","..AAABBBBCDEEEEDCBBBBAAA...","....AABBBBCCCCCBBBBAA......",
        "......AAAAAB BAAAAA........"
    };
    private void Craft(Flight f,Vector3 p,float radius,bool player,bool boss,bool open=false,bool supply=false)
    {
        if(!f.Project(p,out float cx,out float cy,out float z))return;
        var art=boss?BossArt:ShipArt;
        float rad=radius*Flight.Focal/z;
        float scale=Math.Max(.27f,rad/(boss?12:6));int w=art.Max(s=>s.Length),h=art.Length;
        if(rad<1&&!player){Opaque((int)cx,(int)cy,z,supply?new Vector3(.3f,.95f,.45f):Fire*.6f);return;}
        float angle=player?f.Bank+(f.Spin>0?MathF.Tau*(1-f.Spin/40f):0):f.Roll;
        float cs=MathF.Cos(angle),sn=MathF.Sin(angle),reach=MathF.Sqrt(w*w+h*h)*scale*.5f;
        for(int y=Math.Max(0,(int)(cy-reach));y<=Math.Min(63,(int)(cy+reach));y++)
        for(int x=Math.Max(0,(int)(cx-reach));x<=Math.Min(63,(int)(cx+reach));x++)
        {
            float dx=(x+.5f-cx)/scale,dy=(y+.5f-cy)/scale;
            int ix=(int)MathF.Floor(dx*cs+dy*sn+w*.5f),iy=(int)MathF.Floor(-dx*sn+dy*cs+h*.5f);
            if((uint)iy>=art.Length||ix<0||ix>=art[iy].Length)continue;
            char c=art[iy][ix];if(c is '.' or ' ')continue;
            var m=player?new Vector3(.62f,.74f,.87f):boss?new Vector3(.45f,.53f,.64f):supply?new Vector3(.30f,.75f,.44f):new Vector3(.70f,.34f,.32f);
            if(c=='G') { Opaque(x,y,z-.15f,boss?(open?Hot:new Vector3(.10f,.7f,1.5f)):player?Cyan:Fire);continue; }
            float face=ix<w/2?-.55f:.55f;
            Vector3 n=Vector3.Normalize(new Vector3(face,c=='A'?.75f:.2f,-1));
            var mat=m*(c switch{'A'=>1.15f,'B'=>.9f,'C'=>.6f,'D'=>.28f,'E'=>.5f,_=>.42f});
            if(c=='D'&&!boss)mat=new Vector3(.09f,.32f,.48f);
            Opaque(x,y,z,Shade(f,p,n,mat));
        }
        if(boss)
        {
            scene.Glow(cx,cy+scale*2,Math.Clamp(rad*.4f,2,6),open?Fire:Cyan,.55f);
            scene.Glow(cx-rad*.70f,cy,2,Fire,.42f);scene.Glow(cx+rad*.70f,cy,2,Fire,.42f);
        }
        else if(player)
        {
            for(int i=-1;i<=1;i+=2)
            {
                float ex=i*scale*3,ey=scale*4.8f;
                scene.Glow(cx+ex*cs-ey*sn,cy+ex*sn+ey*cs,2.7f,Cyan,.6f);
            }
        }
        else scene.Glow(cx,cy+rad*.7f,Math.Clamp(rad*.65f,1,3),supply?new Vector3(.3f,1.2f,.4f):Fire,.35f);
    }
    private void Shot(Flight f, Bolt b)
    {
        if(!f.Project(b.P,out var x,out var y,out var z))return;
        var c=b.Enemy?Fire:Cyan;
        if(x>=0&&x<64&&y>=0&&y<64&&z>scene.Zb[(int)y*64+(int)x]+1)return;
        if(f.Project(b.Old,out var ox,out var oy,out _))scene.Line(ox,oy,x,y,c,.22f);
        scene.Glow(x,y,b.Homing?2.4f:1.3f,c,b.Homing?.8f:.65f);
    }
    public void Render(Flight f)
    {
        CollectLights(f);Background(f);
        foreach(var b in f.Bodies.OrderByDescending(b=>b.P.Z))
        {
            if(b.Dead)continue;
            if(b.Kind is ObjectKind.Rock or ObjectKind.Debris)Rock(f,b);
            else Craft(f,b.P,b.Radius,false,b.Kind==ObjectKind.Boss,f.BossOpen,b.Kind==ObjectKind.Supply);
        }
        foreach(var b in f.Shots)if(!b.Dead)Shot(f,b);
        foreach(var s in sparks)
            if(f.Project(s.P,out float x,out float y,out float z) && x>=0&&x<64&&y>=0&&y<64&&z<scene.Zb[(int)y*64+(int)x]+2)
                scene.Glow(x,y,1.5f,s.C,s.Life/(float)s.Max);
        foreach(var s in flashes)
            if(f.Project(s.P,out float x,out float y,out float z))
                scene.Glow(x,y,Math.Clamp(350*s.Size/z,2,9),Hot,s.Life/(float)s.Max*.65f);
        if(f.Phase!=Phase.Lost&&(f.Invulnerable==0||f.Tick%12<8))
            Craft(f,f.Ship,1.25f,true,false);
        scene.Post(Frame.Px,1.05f);
        DrawHud(f);
    }
    private void Text(int y,string s,Color c)
    {
        for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
            TinyFont.Draw(Frame,32-TinyFont.Width(s)/2+dx,y+dy,Color.Black,s);
        TinyFont.DrawCentered(Frame,32,y,c,s);
    }
    private void Brackets(int x,int y,int d,Color c)
    {
        foreach(int a in new[]{-1,1})foreach(int b in new[]{-1,1})
        {
            Frame.DrawLine(x+d*a,y+d*b,x+(d-2)*a,y+d*b,c);
            Frame.DrawLine(x+d*a,y+d*b,x+d*a,y+(d-2)*b,c);
        }
    }
    private void DrawHud(Flight f)
    {
        Frame.DrawRectangle(0,0,64,7,Color.FromArgb(5,9,18),Color.FromArgb(5,9,18));
        Frame.DrawRectangle(0,57,64,7,Color.FromArgb(5,9,18),Color.FromArgb(5,9,18));
        TinyFont.Draw(Frame,1,1,Hud,f.Score.ToString());
        for(int i=0;i<f.Lives;i++){int x=60-i*4;Frame.SetPixel(x+1,1,Hud);Frame.DrawLine(x,2,x+2,2,Hud);}
        TinyFont.Draw(Frame,1,58,Gold,$"M{f.Missiles}");
        TinyFont.Draw(Frame,49,58,Hud,$"S{f.Sector+1}");
        int cool=(int)((150-f.RollCool)*12/150f);
        for(int i=0;i<12;i++)Frame.SetPixel(27+i,60,i<cool?Color.CornflowerBlue:Color.FromArgb(35,39,62));
        if(f.Phase is Phase.Flight or Phase.Boss)
        {
            if(f.Project(f.Ship+new Vector3(0,0,70),out var ax,out var ay,out _))
                Brackets((int)ax,(int)ay,4,Color.FromArgb(82,173,177));
            if(f.Bodies.Any(b=>b.Kind==ObjectKind.Supply&&!b.Dead))Text(12,"RESUPPLY",Gold);
            foreach(var b in f.Bodies)
                if(b.Lock>=22&&f.Project(b.P,out var x,out var y,out var z)&&x>0&&x<64&&y>7&&y<56)
                    Brackets((int)x,(int)y,(int)Math.Clamp(b.Radius*64/z+2,3,13),Red);
        }
        if(f.Boss is {} boss)
        {
            Frame.DrawRectangle(9,7,46,2,Color.FromArgb(61,39,55),Color.FromArgb(61,39,55));
            int hp=(int)(44*boss.Hp/(float)boss.MaxHp);
            if(hp>0)Frame.DrawLine(10,8,9+hp,8,f.BossOpen?Red:Color.CornflowerBlue);
            if(boss.Age<130)Text(12,Flight.BossNames[f.Sector],Gold);
            else if(!f.BossOpen)Text(12,"CORE SHIELDED",Hud);
        }
        if(f.Phase==Phase.Intro)
        {
            if(f.PhaseTick<85)Text(20,Flight.SectorNames[f.Sector],Gold);
            else if(f.PhaseTick<145){Text(17,"RED GUNS",Hud);Text(24,"GREEN MISSILES",Hud);}
            else Text(17,"BLUE ROLL",Hud);
        }
        if(f.Phase==Phase.Jump)Text(20,"JUMP GATE",Gold);
        if(f.Phase==Phase.Victory)Text(20,"SORTIE CLEAR",Gold);
        if(f.Phase==Phase.Lost)Text(22,"SHIP LOST",Red);
    }
    public void Draw(IDisplay display,Flight f,int continueSeconds=-1)
    {
        Render(f);
        if(continueSeconds>=0){Text(32,$"CONTINUE? {continueSeconds}",Gold);Text(40,"GREEN YES",Hud);Text(47,"RED END",Red);}
        for(int y=0;y<64;y++)for(int x=0;x<64;x++)display.SetPixel(x,y,Frame.Px[y*64+x]);
    }
}
