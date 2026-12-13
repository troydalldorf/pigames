using System.Drawing;
using Core.Display;
using Core.Effects;
using Core.Fonts;

namespace GearWorks;

public sealed partial class GearWorksGame
{
    private readonly LitCanvas lit = new() { BloomThreshold = .63f, BloomStrength = .86f, Exposure = 1f };
    private readonly PanelFrame frame = new();
    private static readonly Color Brass = Color.FromArgb(255, 176, 75);
    private static readonly Color Copper = Color.FromArgb(231, 109, 55);
    private static readonly Color Teal = Color.FromArgb(82, 246, 194);
    private static readonly Color Steel = Color.FromArgb(114, 159, 181);
    private static readonly Color Pale = Color.FromArgb(204, 219, 226);
    private static readonly Color Ink = Color.FromArgb(5, 10, 15);
    private static readonly Color Danger = Color.FromArgb(255, 76, 35);
    private static readonly Color P1 = Color.FromArgb(149, 255, 206);
    private static readonly Color P2 = Color.FromArgb(255, 209, 94);

    public void Draw(IDisplay display)
    {
        if (Phase == WorkshopPhase.Briefing) DrawBriefing();
        else
        {
            DrawBench();
            DrawHud();
            if (Phase == WorkshopPhase.Running && PhaseSteps >= 24) DrawRunning();
            if (Phase == WorkshopPhase.Complete) DrawComplete();
        }
        frame.Present(display);
    }

    private void DrawBench()
    {
        var surface = new LitSurface(lit);
        lit.Clear(.026f, .040f, .05f);
        // Dark forged workplate, subtle brush lines and machined border. No noisy full-screen
        // particles: the gleaming moving teeth and tiny machine lamps are the main subject.
        for (int y = 8; y < 56; y++)
        for (int x = 2; x < 62; x++)
        {
            float n = ((x * 37 + y * 17 + x * y * 3) & 15) * .0017f;
            float radial = .024f * (1 - Math.Min(1, MathF.Abs(x - 32) / 30f));
            float rail = y == 9 || y == 55 ? .06f : (x % 8 == 0 && y % 8 == 0 ? .045f : 0);
            lit.Set(x, y, .052f + n + radial + rail, .074f + n + radial + rail, .087f + n + radial + rail);
        }
        surface.DrawRectangle(1, 8, 62, 49, Color.FromArgb(63, 89, 98));
        surface.DrawRectangle(3, 10, 58, 45, Color.FromArgb(25, 44, 51));
        for (int x = 4; x <= 59; x += 11)
        {
            lit.Set(x, 9, .53f, .39f, .24f); lit.Set(x, 55, .42f, .31f, .21f);
        }
        // Engraved guide marks reveal near sockets without falsely implying a gear connection.
        for (int i = 0; i < Level.Mounts.Count; i++)
        {
            var a = Level.Mounts[i]; var (ax,ay)=Screen(a);
            for (int j = i + 1; j < Level.Mounts.Count; j++)
            {
                var b=Level.Mounts[j]; var (bx,by)=Screen(b);
                if (a.X == b.X && Math.Abs(a.Y-b.Y)<=12)
                    for(int y=Math.Min(ay,by)+3;y<Math.Max(ay,by)-2;y+=2) lit.Set(ax,y,.12f,.17f,.20f);
                if (a.Y==b.Y && Math.Abs(a.X-b.X)<=12)
                    for(int x=Math.Min(ax,bx)+3;x<Math.Max(ax,bx)-2;x+=2) lit.Set(x,ay,.12f,.17f,.20f);
            }
        }
        for (int i = 0; i < Level.Mounts.Count; i++) DrawMount(surface, i);

        // Rear wheels are drawn first, then the brass front plane. At a compound shaft a cyan
        // annulus and second central axle mark remain visible even when the front gear is larger.
        foreach (Deck deck in new[] { Deck.Rear, Deck.Front })
        for (int i = 0; i < Level.Mounts.Count; i++)
        {
            var m = Level.Mounts[i];
            int radius = m.RadiusAt(state, i, deck);
            if (radius == 0) continue;
            bool engaged = result.Jams.Count == 0 && result.Speeds[i] is not null;
            bool locked = result.Jams.Any(j => j.A == i || j.B == i);
            float angle = angles[i] + (deck == Deck.Rear ? .18f : 0);
            if (locked) angle += .045f * MathF.Sin(step * 1.6f);
            var (x,y)=Screen(m);
            DrawWheel(x, y, VisualRadius(radius), angle, deck, engaged, locked, editIndex == i && step - editAt < 8, radius*2);
        }

        for (int i = 0; i < Level.Mounts.Count; i++)
        {
            var m = Level.Mounts[i];
            if (m.Kind == MountKind.Compound)
            {
                // Exposed coaxial shaft collar: chrome pin and a blue rear-plane quadrant.
                var (x,y)=Screen(m);
                lit.Set(x,y,.82f,.88f,.87f);
                lit.Set(x+1,y,.13f,.64f,.93f);
                lit.Set(x,y+1,.13f,.50f,.77f);
            }
            if (m.Kind == MountKind.Output) DrawMachine(m, i);
        }

        // A warm motor lamp lights nearby metal; charged machines spill cool green light.
        lit.BeginLight(.68f, .74f, .80f);
        var motor = Level.Mounts[Level.Motor]; var (mx,my)=Screen(motor);
        lit.Light(mx, my, 22, .94f, .57f, .22f);
        foreach (int i in result.RunningOutputs)
        {
            var m=Level.Mounts[i]; var (x,y)=Screen(m); lit.Light(x,y,15, .24f, .82f, .57f);
        }
        foreach (var jam in result.Jams.Take(3))
        {
            var (x,y) = Contact(jam.A, jam.B, jam.Deck);
            lit.Light(x, y, 12, 1.2f, .25f, .035f);
        }
        if (Phase == WorkshopPhase.Build)
        {
            var selected = Level.Mounts[seats[focusedSeat].Cursor]; var (x,y)=Screen(selected);
            lit.Light(x,y,10, .26f, .42f, .39f);
        }
        lit.ApplyLight();
        lit.Glow(mx,my,5, .95f, .48f, .09f, .38f + .12f * Pulse(step * .20f));
        lit.Add(mx,my, .92f, .51f, .18f);

        if (result.Jams.Count == 0)
        {
            foreach (var mesh in result.Meshes)
            {
                if (result.Speeds[mesh.A] is null) continue;
                var (x,y) = Contact(mesh.A, mesh.B, mesh.Deck);
                float k = .22f + .31f * Pulse(step * .43f + mesh.A);
                lit.Glow(x, y, 3, mesh.Deck == Deck.Front ? 1.0f : .18f, .58f,
                    mesh.Deck == Deck.Front ? .22f : 1f, k);
                if ((mesh.A * 7 + mesh.B * 5 + step) % 17 < 3) lit.Add((int)x, (int)y, .54f, .39f, .23f);
            }
        }
        foreach (var jam in result.Jams.Take(4))
        {
            var (x,y) = Contact(jam.A, jam.B, jam.Deck);
            float k = .65f + .35f * Pulse(step * .65f);
            lit.Glow(x, y, 7, 1.5f, .18f, .015f, k);
            lit.Add((int)MathF.Round(x), (int)MathF.Round(y), 1.7f, .40f, .045f);
        }
        foreach (int i in result.RunningOutputs)
        {
            var m=Level.Mounts[i];var (x,y)=Screen(m);
            lit.Glow(x,y,5,.18f,1.1f,.62f,.45f);
            lit.Add(x,y,.28f,.95f,.65f);
        }
        if (sweep.Active)
            for (int y = 9; y < 56; y++)
            {
                float f = sweep.Intensity(y) * .075f;
                if (f <= 0) continue;
                for (int x = 4; x < 60; x += 2) lit.Add(x, y, f, f*.75f, f*.38f);
            }
        foreach (var ring in rings) ring.Draw(surface);
        sparks.Draw(surface);
        // Keep game-space particles out of the two legibility strips; HUD is composited last.
        lit.Present(frame);
        if (Phase == WorkshopPhase.Build)
        {
            if (hintIndex >= 0 && step - hintAt < 24) CursorMark(hintIndex, Teal, false, true);
            CursorMark(seats[0].Cursor, P1, false);
            if (coop) CursorMark(seats[1].Cursor, P2, true);
        }
    }

    private void DrawMount(LitSurface s, int i)
    {
        var m=Level.Mounts[i];var (x,y)=Screen(m);
        int max=VisualRadius(Math.Max(m.RadiusAt(state,i,Deck.Front),m.RadiusAt(state,i,Deck.Rear)));
        if (m.Kind == MountKind.Motor)
        {
            int r = max + 2;
            s.DrawRectangle(x-r, y-r, 2*r+1, 2*r+1, Color.FromArgb(128, 75, 40), Color.FromArgb(47,32,22));
            lit.Set(x-r, y-r, .84f, .52f, .24f);
            lit.Set(x+r,y+r,.6f,.34f,.15f);
            return;
        }
        if (m.Kind == MountKind.Output)
        {
            int r = Math.Max(3, max+2);
            // Teal quadrant and a direction flag at the target's top, physically distinct
            // from a motor's square housing. Text in the status strip names the exact ratio.
            Color c = result.RunningOutputs.Contains(i) ? Teal : Color.FromArgb(40,105,99);
            s.DrawCircle(x, y, r, c, Color.FromArgb(15,36,36));
            s.DrawLine(x-2,y-r,x+2,y-r,c);
            int direction = m.Target!.Value.N > 0 ? 1 : -1;
            s.SetPixel(x+direction*2,y-r+1,c);
        }
        else if (max == 0)
        {
            Color c = m.Deck == Deck.Front ? Color.FromArgb(128,88,45) : Color.FromArgb(43,124,153);
            s.DrawCircle(x,y,2,c,Color.FromArgb(13,25,31));
            s.SetPixel(x,y,Color.FromArgb(172,151,116));
            lit.Set(x-2,y-2,.28f,.24f,.17f);
        }
        else
            s.DrawCircle(x,y,max+1,Color.FromArgb(42,60,65));
    }

    /// <summary>Software-rendered bevelled steel and brass cog. The tooth phase comes from the
    /// real angular velocity, rather than a looping sprite; teeth are shaded by a fixed light
    /// direction so the reflection travels as their surfaces move.</summary>
    private void DrawWheel(int cx, int cy, int r, float angle, Deck deck, bool drive, bool jam, bool fresh, int teeth = 0)
    {
        int bound=r+2; teeth=teeth==0?r*2:teeth;
        float mr = deck == Deck.Front ? .90f : .34f, mg = deck == Deck.Front ? .55f : .72f,
            mb = deck == Deck.Front ? .20f : .91f;
        float power = drive ? 1f : .72f;
        if (fresh) power *= 1.2f;
        if (jam) { mr = .95f; mg = .31f; mb = .13f; }
        for (int dy = -bound; dy <= bound; dy++)
        for (int dx = -bound; dx <= bound; dx++)
        {
            float d = MathF.Sqrt(dx*dx + dy*dy), a = MathF.Atan2(dy, dx);
            float tooth = MathF.Cos(teeth * (a - angle));
            float edge = r + (tooth > .18f ? .95f : -.66f) * (Phase == WorkshopPhase.Briefing ? 1 : MathF.Sqrt(viewScale));
            float coverage = Math.Clamp(edge - d + .48f, 0, 1);
            if (coverage <= 0) continue;
            float light = .57f + .36f * MathF.Max(0, -.72f * MathF.Cos(a) - .69f * MathF.Sin(a));
            float border = d > r - 1.1f ? .19f + .22f * MathF.Max(0,tooth) : 0;
            float spoke = MathF.Cos((r == 6 ? 5 : 3) * (a - angle));
            float hole = r >= 4 && d > r * .37f && d < r * .73f && spoke < -.16f ? .31f : 1f;
            float k = (light + border) * hole * power;
            if (d < (r >= 4 ? 1.3f : .8f)) k = .21f;
            // The polished rim catches broad directional highlights; small spokes are visible
            // through dark machined cutouts instead of being painted flat bright circles.
            lit.Mix(cx+dx,cy+dy,mr*k,mg*k,mb*k,coverage);
            if (d > r-.85f && d < edge+.2f && dx+dy < 0 && tooth > .2f)
                lit.Add(cx+dx,cy+dy,.24f*coverage,.19f*coverage,.11f*coverage);
        }
        lit.Set(cx,cy,drive ? .77f : .43f,drive ? .79f : .45f,drive ? .73f : .42f);
        if (r >= 4)
        {
            int px = cx + (int)MathF.Round(MathF.Cos(angle) * (r-1));
            int py = cy + (int)MathF.Round(MathF.Sin(angle) * (r-1));
            lit.Add(px,py,.54f,.40f,.23f);
        }
    }

    private void DrawMachine(Mount m, int i)
    {
        bool on = result.RunningOutputs.Contains(i);
        int r=VisualRadius(Math.Max(m.RadiusAt(state,i,Deck.Front),m.RadiusAt(state,i,Deck.Rear)));
        var (cx,cy)=Screen(m);
        if (!on) return;
        float a = angles[i]; var s = new LitSurface(lit);
        // Each finished machine has a distinct mechanical motion at its hub: a flywheel's
        // counterweight, the alternating generator poles, or the piston crank.
        if (m.Machine == Machine.Piston)
        {
            int px = cx + (int)MathF.Round(MathF.Cos(a)*Math.Max(1,r-1));
            int py = cy + (int)MathF.Round(MathF.Sin(a)*Math.Max(1,r-1));
            int end = cx + (int)MathF.Round(MathF.Cos(a)*2);
            s.DrawLine(px,py,end,cy,Teal);
            s.DrawLine(end,cy-1,end,cy+1,Color.FromArgb(180,255,215));
        }
        else if (m.Machine == Machine.Dynamo)
        {
            for (int k = 0; k < 2; k++)
            {
                float t = a + k*MathF.PI;
                lit.Add(cx+(int)MathF.Round(MathF.Cos(t)*Math.Max(1,r)),cy+(int)MathF.Round(MathF.Sin(t)*Math.Max(1,r)),
                    .24f,1.35f,.9f);
            }
        }
        else
        {
            int x = cx+(int)MathF.Round(MathF.Cos(a)*Math.Max(1,r-1)), y=cy+(int)MathF.Round(MathF.Sin(a)*Math.Max(1,r-1));
            lit.Add(x,y,.32f,.9f,.52f);
        }
    }

    private void CursorMark(int index, Color color, bool secondary, bool hint = false)
    {
        var m = Level.Mounts[index];
        int radius=VisualRadius(Math.Max(m.RadiusAt(state,index,Deck.Front),m.RadiusAt(state,index,Deck.Rear)));
        var (cx,cy)=Screen(m);
        int r = Math.Max(4, radius+2);
        // Four corner pixels (two opposite pairs) remain legible with two cursors on one mount.
        for (int i = 0; i < 3; i++)
        {
            if (!secondary || hint)
            {
                frame.SetPixel(cx-r+i,cy-r,color); frame.SetPixel(cx-r,cy-r+i,color);
                frame.SetPixel(cx+r-i,cy+r,color); frame.SetPixel(cx+r,cy+r-i,color);
            }
            if (secondary || hint)
            {
                frame.SetPixel(cx+r-i,cy-r,color); frame.SetPixel(cx+r,cy-r+i,color);
                frame.SetPixel(cx-r+i,cy+r,color); frame.SetPixel(cx-r,cy+r-i,color);
            }
        }
    }

    private void DrawHud()
    {
        frame.Fill(0,0,64,8,Ink); frame.Fill(0,57,64,7,Ink);
        TinyFont.Draw(frame,1,1,Pale,$"L{levelIndex+1:00}");
        var scoreText=score.ToString("00000");
        TinyFont.Draw(frame,63-TinyFont.Width(scoreText),1,Brass,scoreText);
        // Individual green machine lamps indicate all the targets, even if their ratio is
        // found via an alternative valid gear train.
        for (int k=0;k<Level.Outputs.Count;k++)
        {
            int i=Level.Outputs[k];
            var c = result.RunningOutputs.Contains(i) ? Teal : Color.FromArgb(51,83,84);
            int x=16+k*5;
            frame.DrawRectangle(x,2,3,3,c,result.RunningOutputs.Contains(i)?c:Ink);
        }
        string text; Color color=Pale;
        int focus=seats[focusedSeat].Cursor; var m=Level.Mounts[focus]; int age=step-phaseAt;
        if (Phase==WorkshopPhase.Running) { text="POWER ONLINE!"; color=Teal; }
        else if (result.Jams.Count > 0) { text=result.Jams.Any(j=>j.LockedLoop) ? "LOOP LOCKED!" : "GEAR JAM!"; color=Danger; }
        else if (step-hintAt < 28) { text="HINT -190"; color=Teal; }
        else if (m.Kind==MountKind.Output)
        {
            bool actual=(step/45)%2!=0;
            text=(actual?"HAS ":"NEED ")+(actual?(result.Speeds[focus]?.Label??"STOP"):m.Target!.Value.Label);
            color=result.RunningOutputs.Contains(focus)?Teal:Brass;
        }
        else if (age < 105) { text=Level.Lesson; color=Steel; }
        else if (m.Kind==MountKind.Motor) { text="MOTOR CW 1X"; color=Brass; }
        else if (m.Kind==MountKind.Compound) { text="DUAL SHAFT"; color=Teal; }
        else { text="GREEN: "+Level.WheelAt(state,focus).ToString().ToUpperInvariant(); color=m.Deck==Deck.Front?Brass:Steel; }
        TinyFont.DrawCentered(frame,32,58,color,text);
    }

    private void DrawBriefing()
    {
        lit.Clear(.018f,.027f,.036f);
        var s=new LitSurface(lit);
        s.DrawRectangle(1,1,62,62,Color.FromArgb(46,72,80));
        lit.BeginLight(.9f,.9f,.9f); lit.Light(22,25,20,.9f,.5f,.2f);
        DrawWheel(20,29,6,step*.073f,Deck.Front,true,false,false);
        DrawWheel(30,29,4,-step*.1095f+.15f,Deck.Front,true,false,false);
        DrawWheel(38,29,4,step*.1095f,Deck.Rear,true,false,false);
        lit.ApplyLight();
        lit.Glow(25,29,9,1f,.48f,.1f,.38f);
        lit.Present(frame);
        TinyFont.DrawCentered(frame,32,4,Brass,"GEAR",2);
        TinyFont.DrawCentered(frame,32,14,Pale,"WORKS",1);
        TinyFont.DrawCentered(frame,32,37,P1,"GREEN GEAR");
        TinyFont.DrawCentered(frame,32,44,Copper,"RED UNDO");
        TinyFont.DrawCentered(frame,32,50,Teal,"BLUE HINT");
        TinyFont.DrawCentered(frame,32,57,ColorFx.Dim(Pale,.66f+.34f*Pulse(step*.15f)),"GREEN TO START");
    }

    private void DrawRunning()
    {
        frame.DrawRectangle(7,21,50,22,Teal,Ink);
        TinyFont.DrawCentered(frame,32,24,Teal,"POWER ONLINE");
        TinyFont.DrawCentered(frame,32,32,Brass,$"+{award}",2);
    }

    private void DrawComplete()
    {
        frame.Dim(.28f);
        frame.DrawRectangle(3,11,58,43,Brass,Ink);
        TinyFont.DrawCentered(frame,32,15,Pale,"FACTORY ONLINE");
        TinyFont.DrawCentered(frame,32,22,Teal,"ALL GO",2);
        TinyFont.DrawCentered(frame,32,34,Brass,score.ToString(),2);
        TinyFont.DrawCentered(frame,32,47,Pale,$"{Workshop.Levels.Count} WORKSHOPS");
    }
    private static float Pulse(float t) => .5f + .5f*MathF.Sin(t);
}
