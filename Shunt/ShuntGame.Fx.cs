using System.Drawing;
using Core.Effects;
using Core.Sounds;
using Shunt.Bits;

namespace Shunt;

/// <summary>
/// The pixel pizazz: animation of moves, the sound of everything, particles, light chases round the
/// walls, callouts, the clear light show and the yards' scenes. All of it is kept small and short: the
/// panel is capped at 70% and browns out on big bright frames.
/// </summary>
public sealed partial class ShuntGame
{
    // ---------- Sounds of its own ----------

    private static readonly Sound PushSound = Sound.Tone(Wave.Triangle, 150, 80, 0.07, 0.4f, 0.003, 2)
        .With(Sound.Noise(0.05, 1800, 500, 0.12f)).Named("shunt push");
    private static readonly Sound SeatSound = Sound.Notes("E6:0.5 B6:1.5", 0.06, Wave.Pulse25, 0.2f, 0.8).Named("shunt seat");
    private static readonly Sound SlideSound = Sound.Tone(Wave.Triangle, 900, 1500, 0.18, 0.12f, 0.003, 1.5)
        .With(Sound.Noise(0.18, 9000, 5000, 0.06f)).Named("shunt slide");
    private static readonly Sound StepSound = Sound.Noise(0.02, 2500, 1500, 0.05f, 2).Named("shunt step");
    private static readonly Sound RewindSound = Sound.Tone(Wave.Square, 700, 520, 0.035, 0.1f, 0.003, 2).Named("shunt rewind");
    private static readonly Sound HeaveSound = Sound.Tone(Wave.Saw, 90, 70, 0.12, 0.22f, 0.003, 1).Named("shunt heave");
    private static readonly Sound UnseatSound = Sound.Tone(Wave.Pulse25, 880, 440, 0.08, 0.12f, 0.003, 2).Named("shunt unseat");

    // ---------- Animation state ----------

    private struct BotAnim
    {
        public int From, To, Start, Dur;
    }

    private readonly BotAnim[] botAnims = { new() { Start = -100 }, new() { Start = -100 } };
    private readonly int[] faces = { 2, 0 };
    private readonly (int Dir, int Pallet, int Step)[] leans = { (-1, -1, -1000), (-1, -1, -1000) };
    private readonly (int Dir, int Step)[] bumps = { (0, -100), (0, -100) };
    private readonly (int Step, int Dir)[] strains = { (-100, 0), (-100, 0) };
    private readonly Dictionary<int, (int[] Path, int Start, bool Fell, CrateKind Kind)> crateAnims = new();
    private readonly Dictionary<int, (Pallet From, Pallet To, int Start)> palletAnims = new();
    private readonly Dictionary<int, int> seatFlash = new();
    private readonly List<(int Cell, int Dir, int Step)> treads = new();
    private readonly List<int> ghosts = new();

    // ---------- Effects ----------

    private readonly Particles dust = new(gravity: 0f, maxParticles: 220);
    private readonly Particles sparks = new(gravity: 0.06f, maxParticles: 260);
    private readonly List<Ring> rings = new();
    private readonly Fireworks fireworks = new(64, 64);
    private readonly List<Callout> callouts = new();
    private readonly List<(int Start, float Speed, Color Color, int Tail)> chases = new();
    private int shakeUntil = -1;
    private float power;          // how far the yard's scene is lit (its rooms cleared)
    private int shownScore;       // the HUD's score, rolling up to the real one
    private int[] perimeter = Array.Empty<int>();
    private int[] perimeterIndex = Array.Empty<int>();

    private sealed class Callout
    {
        public string Text = "";
        public float X, Y;
        public Color Color;
        public int Start, Life;
        public bool Big;
    }

    private void UpdateEffects()
    {
        dust.Update();
        sparks.Update();
        foreach (var r in rings) r.Update();
        rings.RemoveAll(r => !r.Active);
        fireworks.Update();
        fireworks.Update();
        callouts.RemoveAll(c => step - c.Start > c.Life);
        chases.RemoveAll(c => (step - c.Start) * c.Speed > perimeter.Length + c.Tail + 2);
        treads.RemoveAll(t => step - t.Step > 80);
        if (shownScore < score) shownScore = Math.Min(score, shownScore + Math.Max(7, (score - shownScore) / 9));
        else shownScore = score;
        if (!Rewinding && ghosts.Count > 0 && step % 3 == 0) ghosts.RemoveAt(0);
        // Small background life in every scene.
        BackgroundStep();
    }

    private void ClearRoomEffects()
    {
        dust.Clear();
        sparks.Clear();
        rings.Clear();
        callouts.Clear();
        chases.Clear();
        crateAnims.Clear();
        palletAnims.Clear();
        seatFlash.Clear();
        treads.Clear();
        ghosts.Clear();
        for (var b = 0; b < 2; b++)
        {
            botAnims[b] = new BotAnim { Start = -100 };
            faces[b] = b == 0 ? 2 : 0;
            leans[b] = (-1, -1, -1000);
        }
        BuildPerimeter();
    }

    /// <summary>The walls that face the room, in order round its middle: the lamps the light chases run along.</summary>
    private void BuildPerimeter()
    {
        var y = yard;
        var cells = new List<int>();
        double cx = 0, cy = 0;
        var n = 0;
        for (var i = 0; i < y.Cells; i++)
        {
            if (y.Tiles[i] is Tile.Wall or Tile.Out) continue;
            cx += y.X(i);
            cy += y.Y(i);
            n++;
        }
        cx /= Math.Max(1, n);
        cy /= Math.Max(1, n);
        for (var i = 0; i < y.Cells; i++)
            if (y.Tiles[i] == Tile.Wall) cells.Add(i);
        perimeter = cells.OrderBy(i => Math.Atan2(y.Y(i) - cy, y.X(i) - cx)).ToArray();
        perimeterIndex = Enumerable.Repeat(-1, y.Cells).ToArray();
        for (var k = 0; k < perimeter.Length; k++) perimeterIndex[perimeter[k]] = k;
    }

    private void Chase(int fromCell, Color color, float speed = 1.2f, int tail = 5)
    {
        if (perimeter.Length == 0) return;
        // Start from the wall nearest the cell.
        var best = 0;
        var bestD = int.MaxValue;
        for (var k = 0; k < perimeter.Length; k++)
        {
            var d = Math.Abs(yard.X(perimeter[k]) - yard.X(fromCell)) + Math.Abs(yard.Y(perimeter[k]) - yard.Y(fromCell));
            if (d < bestD) (best, bestD) = (k, d);
        }
        chases.Add((step - (int)(best / speed), speed, color, tail));
    }

    /// <summary>How lit a wall's lamp is by the chases running now, 0 to 1, and in what colour.</summary>
    private (float K, Color Color) ChaseLight(int cell)
    {
        if (perimeterIndex.Length != yard.Cells) return (0, Color.Black);
        var k = perimeterIndex[cell];
        if (k < 0) return (0, Color.Black);
        float best = 0;
        var col = Color.Black;
        foreach (var c in chases)
        {
            var head = (step - c.Start) * c.Speed;
            var behind = head - k;
            if (perimeter.Length > 0) behind = ((behind % perimeter.Length) + perimeter.Length) % perimeter.Length;
            if (behind < 0 || behind > c.Tail || head < k) continue;
            var v = 1 - behind / (c.Tail + 1);
            if (v > best) (best, col) = (v, c.Color);
        }
        return (best, col);
    }

    private void Say(string text, float x, float y, Color color, int life = 30, bool big = false) =>
        callouts.Add(new Callout { Text = text, X = x, Y = y, Color = color, Start = step, Life = life, Big = big });

    private void Shake(int steps) => shakeUntil = Math.Max(shakeUntil, step + steps);

    // ---------- Hooks the game calls ----------

    private void CardEffect()
    {
        chases.Clear();
        Sfx.Play(Sfx.Swish);
    }

    private void IntroEffect()
    {
        Sfx.Play(Sfx.Whoosh, 0.5f);
        for (var b = 0; b < room.Bots.Length; b++)
        {
            var (x, y) = CellCentre(room.Bots[b]);
            rings.Add(new Ring(x, y, 0.7f, 6) { Color = BotColor(b), AltColor = Scale(BotColor(b), 0.3f) });
        }
    }

    private void MoveEffect(Move m, bool seated)
    {
        var bot = m.Bot;
        var dur = m.Kind == MoveKind.Walk ? WalkSteps : WalkSteps + 1;
        botAnims[bot] = new BotAnim { From = m.From, To = m.To, Start = step, Dur = dur };
        if (m.OtherBotFrom >= 0) botAnims[1] = new BotAnim { From = m.OtherBotFrom, To = m.OtherBotTo, Start = step, Dur = dur };
        treads.Add((m.From, m.Dir, step));
        if (m.OtherBotFrom >= 0) treads.Add((m.OtherBotFrom, m.Dir, step));

        switch (m.Kind)
        {
            case MoveKind.Walk:
                Sfx.PlayVaried(StepSound, 0.6f);
                break;
            case MoveKind.Push:
            {
                crateAnims[m.CrateId] = (m.Path, step, m.Fell, m.CrateKind);
                Sfx.PlayVaried(PushSound, 0.9f, 0.06f);
                if (m.Slid > 0) Sfx.Play(SlideSound, 0.8f, 1 + m.Slid * 0.04f);
                Dust(m.To, m.Dir);
                var end = m.Path[^1];
                var arrive = step + WalkSteps + m.Slid * SlideStepsPerCell;
                if (m.Fell) PitLater(end, arrive);
                if (m.Unseated && !seated) Sfx.Play(UnseatSound, 0.6f);
                if (seated) SeatLater(end, m.CrateKind, arrive, stats.Combo, false);
                break;
            }
            case MoveKind.PalletPush:
            {
                palletAnims[m.Pallet] = (m.PalletFrom, m.PalletTo, step);
                Sfx.PlayVaried(PushSound, 1, 0.04f);
                Sfx.Play(HeaveSound, 0.6f);
                Dust(m.To, m.Dir);
                if (m.OtherBotFrom >= 0)
                {
                    Dust(m.OtherBotTo, m.Dir);
                    var (x, y) = CellCentre(m.PalletTo.A);
                    Say("HEAVE!", x + Pitch / 2f, y - 4, Gold, 24);
                    Shake(3);
                }
                if (seated) SeatLater(m.PalletTo.A, CrateKind.Plain, step + WalkSteps + 1, stats.Combo, true);
                break;
            }
        }
    }

    private readonly List<(int At, Action Act)> later = new();

    private void PitLater(int cell, int at) => later.Add((at, () =>
    {
        var (x, y) = CellCentre(cell);
        for (var i = 0; i < 16; i++)
        {
            var a = random.NextSingle() * MathF.Tau;
            var v = 0.4f + random.NextSingle() * 0.9f;
            sparks.Add(x, y, MathF.Cos(a) * v, MathF.Sin(a) * v - 0.4f, i % 3 == 0 ? Ember : Dirt, 14 + random.Next(10));
        }
        rings.Add(new Ring(x, y, 0.8f, 5) { Color = Ember, AltColor = Scale(Ember, 0.3f) });
        Sfx.Play(Sfx.Thud);
        Say("FILLED", x, y - 5, Ember, 24);
        Shake(5);
    }));

    private void SeatLater(int cell, CrateKind kind, int at, int combo, bool pallet) => later.Add((at, () =>
    {
        var id = pallet ? -1 - cell : room.CrateAt(cell) >= 0 ? room.Crates[room.CrateAt(cell)].Id : -1;
        seatFlash[id] = step;
        var (x, y) = CellCentre(cell);
        if (pallet) x += Pitch / 2f;
        var col = kind switch { CrateKind.Orange => OrangeLit, CrateKind.Blue => BlueLit, _ => Lamp };
        rings.Add(new Ring(x, y, 1.0f, 11) { Color = col, AltColor = Scale(col, 0.35f) });
        for (var i = 0; i < 12; i++)
        {
            var a = i * MathF.Tau / 12;
            sparks.Add(x, y, MathF.Cos(a) * 0.9f, MathF.Sin(a) * 0.9f - 0.3f, i % 2 == 0 ? col : Color.White, 12 + random.Next(6));
        }
        Sfx.Play(SeatSound, 0.9f, 1 + Math.Min(4, combo - 1) * 0.12f);
        Chase(cell, col, 1.4f, 6);
        if (mode == ShuntMode.Duel) return;
        var lit = Rules.SeatedCount(yard, room);
        if (combo >= 2)
        {
            Say($"COMBO X{combo}", 32, 26, Gold, 34, true);
            Sfx.Play(Sfx.Combo, 0.7f);
        }
        else if (lit < yard.PlainSockets) Say("LIT", x, y - 6, col, 22);
    }));

    private void Dust(int cell, int dir)
    {
        var (x, y) = CellCentre(cell);
        float bx = -Bits.Yard.Dx[dir], by = -Bits.Yard.Dy[dir];
        for (var i = 0; i < 3; i++)
            dust.Add(x + bx * Pitch * 0.4f + (random.NextSingle() - 0.5f) * 2, y + by * Pitch * 0.4f + (random.NextSingle() - 0.5f) * 2,
                bx * (0.2f + random.NextSingle() * 0.3f), by * (0.2f + random.NextSingle() * 0.3f), DustColor, 9 + random.Next(5));
    }

    private void BumpEffect(int bot, int dir)
    {
        if (step - bumps[bot].Step < 8) return;
        bumps[bot] = (dir, step);
        Sfx.Play(Sfx.Wall, 0.25f, 0.7f);
    }

    private void LeanEffect(int bot, int dir)
    {
        strains[bot] = (step, dir);
        Sfx.Play(HeaveSound, 0.5f, 0.8f);
        var (x, y) = CellCentre(room.Bots[bot]);
        if (callouts.All(c => c.Text != "NEED 2!")) Say("NEED 2!", x, y - 6, Warning, 26);
    }

    private void UndoEffect()
    {
        ghosts.Add(room.Bots[0]);
        if (ghosts.Count > 6) ghosts.RemoveAt(0);
        crateAnims.Clear();
        palletAnims.Clear();
        botAnims[0] = new BotAnim { Start = -100 };
        botAnims[1] = new BotAnim { Start = -100 };
        later.Clear();
        Sfx.Play(RewindSound, 0.7f, 1 + Math.Min(0.6f, ghosts.Count * 0.05f));
    }

    private void RestartEffect()
    {
        ClearRoomEffects();
        Sfx.Play(Sfx.Back);
        Say("RESTART", 32, 30, Warning, 30, true);
        IntroEffect();
    }

    private void HintEffect()
    {
        Sfx.Play(Sfx.Pickup);
        if (hintPath.Length > 0)
        {
            var (x, y) = CellCentre(hintPath[^1]);
            rings.Add(new Ring(x, y, 0.6f, 5) { Color = HintBlue, AltColor = Scale(HintBlue, 0.3f) });
        }
    }

    private void StuckEffect()
    {
        Sfx.Play(Sfx.Error, 0.7f);
        Say("STUCK", 32, 26, Warning, 60, true);
    }

    private void RespawnEffect(int from, int to, CrateKind kind)
    {
        var col = kind == CrateKind.Orange ? OrangeLit : BlueLit;
        var (fx, fy) = CellCentre(from);
        var (tx, ty) = CellCentre(to);
        sparks.Fling(fx, fy, tx, ty, col, 10);
        rings.Add(new Ring(tx, ty, 0.7f, 6) { Color = col, AltColor = Scale(col, 0.3f) });
        Sfx.Play(Sfx.Pop);
        crateAnims.Remove(room.Crates[room.CrateAt(to)].Id);
    }

    private void RoundEffect(int winner)
    {
        Sfx.Play(winner == 0 ? Sfx.PowerDown : Sfx.Bonus);
        if (winner > 0)
        {
            var col = winner == 1 ? OrangeLit : BlueLit;
            fireworks.Celebrate(5, 60, 0.7f, new[] { col, Color.White });
        }
    }

    private void SolvedEffect()
    {
        Sfx.Play(Sfx.LevelUp);
        chases.Clear();
        for (var i = 0; i < 3; i++) chases.Add((step - i * 6, 1.6f, Rainbow[i], 7));
        Say(mode == ShuntMode.Coop ? "TEAMWORK!" : "ALL LIT!", 32, 24, Gold, 40, true);
    }

    private void ClearShowStep(int since)
    {
        if (since is 10 or 22 or 34)
        {
            var lit = room.Crates.Where(c => Rules.Seated(yard, c)).ToList();
            var (x, y) = lit.Count > 0 ? CellCentre(lit[random.Next(lit.Count)].Cell) : (32f, 32f);
            var shells = new[] { FireworkShell.Peony, FireworkShell.Ring, FireworkShell.Chrysanthemum };
            fireworks.Burst(shells[since / 12 % 3], x, y, Rainbow[since / 12 % Rainbow.Length], Color.White, 0.55f);
            Sfx.Play(Sfx.Pop, 0.6f, 0.8f + since / 40f);
        }
        if (since == 20) for (var i = 0; i < 3; i++) chases.Add((step - i * 5, 2.2f, Rainbow[(i + 3) % Rainbow.Length], 6));
    }

    private void BonusCardEffect() => Sfx.Play(Sfx.Swish, 0.6f);

    private void JackpotEffect()
    {
        Sfx.Play(Sfx.BigClear);
        fireworks.Celebrate(10, 120, 0.8f);
        power = 1;
    }

    private void JackpotStep(int since)
    {
        if (since % 30 == 15) Sfx.Play(Sfx.Pop, 0.5f, 1 + since / 150f);
        if (since == 60) Sfx.Play(Sfx.Bonus);
    }

    private void TimeUpEffect()
    {
        Sfx.Play(Sfx.PowerDown);
        Say("TIME UP", 32, 28, Warning, 80, true);
    }

    private void RunLater()
    {
        for (var i = later.Count - 1; i >= 0; i--)
        {
            if (later[i].At > step) continue;
            var act = later[i].Act;
            later.RemoveAt(i);
            act();
        }
    }

    // ---------- Scenes ----------

    private int sceneTick;

    private void BackgroundStep()
    {
        sceneTick++;
        RunLater();
    }

    private static float Hash(int x, int y, int seed = 0)
    {
        var h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
        h = (h ^ (h >> 13)) * 1274126177;
        h ^= h >> 16;
        return (h & 0xffff) / 65535f;
    }

    /// <summary>The yard's scene, behind the room. Dim: it's atmosphere, not something to read.</summary>
    private void DrawScene(Canvas c, Theme t, float lit)
    {
        var tick = sceneTick;
        switch (t)
        {
            case Theme.Dockside:
            {
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var v = 4 + Hash(x, y) * 6;
                    c.Set(x, y, Color.FromArgb((int)v, (int)v, (int)(v + 3)), 1);
                }
                foreach (var ty in new[] { 8, 56 })
                {
                    for (var x = 0; x < 64; x++)
                    {
                        if (x % 3 == 0) { c.Set(x, ty + 1, Sleeper, 1); c.Set(x, ty + 2, Sleeper, 1); }
                        c.Set(x, ty, Rail, 1);
                        c.Set(x, ty + 3, Rail, 1);
                    }
                }
                // A freight train rolls along the bottom track; its wagons light up as the yard is cleared.
                var length = 12 + 5 * 9;
                var period = 64 + length + 120;
                var head = tick / 2 % period - length;
                var lamps = (int)Math.Round(lit * 5);
                for (var w = 0; w <= 5; w++)
                {
                    var x0 = head + length - 12 - w * 9;
                    var engine = w == 0;
                    var len = engine ? 12 : 8;
                    for (var i = 0; i < len; i++)
                    for (var j = 0; j < 4; j++)
                    {
                        var col = engine ? (j == 0 ? EngineTop : Engine) : (j == 0 ? WagonTop : Wagon);
                        c.Set(x0 + i, 55 + j, col, 1);
                    }
                    if (!engine && w <= lamps)
                        for (var i = 1; i < 7; i += 2) c.Set(x0 + i, 56, Lamp, 0.55f + 0.2f * MathF.Sin(tick * 0.1f + w));
                    if (engine)
                    {
                        c.Set(x0 + 11, 56, Color.White, 1);
                        for (var i = 1; i < 10; i++)
                        for (var j = -i / 3; j <= i / 3; j++)
                            c.Add(x0 + 11 + i, 56 + j, Lamp, 0.22f * (1 - i / 10f));
                    }
                }
                // Sodium lamps on poles, brighter as the yard comes on.
                foreach (var (lx, ly) in new[] { (3, 50), (60, 15) })
                {
                    c.Set(lx, ly, Lamp, 0.5f + 0.5f * lit);
                    for (var j = -6; j <= 6; j++)
                    for (var i = -6; i <= 6; i++)
                    {
                        var d = MathF.Sqrt(i * i + j * j);
                        if (d < 6 && d > 0) c.Add(lx + i, ly + j, Sodium, (0.08f + 0.12f * lit) * (1 - d / 6));
                    }
                }
                break;
            }
            case Theme.Sinkholes:
            {
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var n = Hash(x / 2, y / 2, 3) * 5 + Hash(x, y, 4) * 3;
                    var strata = (y + (int)(Hash(x / 8, 0, 5) * 4)) % 9 == 0 ? 4 : 0;
                    c.Set(x, y, Color.FromArgb((int)(10 + n + strata), (int)(7 + n * 0.7f + strata * 0.6f), (int)(5 + n * 0.5f)), 1);
                }
                // Glowing cracks: brighter (and faster) as the quarry comes back to life.
                var pulse = 0.35f + 0.65f * lit;
                for (var k = 0; k < 4; k++)
                {
                    int x = (int)(Hash(k, 1, 6) * 64), y = (int)(Hash(k, 2, 6) * 64);
                    for (var i = 0; i < 26; i++)
                    {
                        var glow = pulse * (0.6f + 0.4f * MathF.Sin(tick * (0.05f + 0.08f * lit) + i * 0.4f + k));
                        c.Lighten(x, y, CrackGlow, glow);
                        c.Add(x + 1, y, CrackGlow, glow * 0.25f);
                        var r = Hash(k, i, 7);
                        x += r < 0.5f ? 1 : -1;
                        y += Hash(k, i, 8) < 0.6f ? 1 : 0;
                        x = (x + 64) % 64;
                        y = (y + 64) % 64;
                    }
                }
                // Dust motes drift up.
                for (var k = 0; k < 14; k++)
                {
                    var x = (int)(Hash(k, 3, 9) * 64 + MathF.Sin(tick * 0.03f + k) * 2);
                    var y = (int)(64 - (Hash(k, 4, 9) * 64 + tick * 0.25f) % 64);
                    c.Add(x, y, DustColor, 0.35f);
                }
                break;
            }
            case Theme.ColdStore:
            {
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var grout = x % 8 == 0 || y % 8 == 0;
                    var frost = lit > 0 && Math.Min(Math.Min(x, 63 - x), Math.Min(y, 63 - y)) < 2 + lit * 6 && Hash(x, y, 11) < 0.25f + lit * 0.45f;
                    c.Set(x, y, frost ? Frost : grout ? Grout : Tiles, 1);
                }
                // Fans: spinning up as the plant restarts.
                foreach (var (fx, fy, k) in new[] { (7, 56, 0), (56, 12, 1) })
                {
                    var angle = tick * (0.04f + 0.35f * lit) * (k == 0 ? 1 : -1);
                    for (var r = 1; r <= 5; r++)
                    for (var b = 0; b < 3; b++)
                    {
                        var a = angle + b * MathF.Tau / 3;
                        c.Set(fx + (int)MathF.Round(MathF.Cos(a) * r), fy + (int)MathF.Round(MathF.Sin(a) * r), FanBlade, 1);
                    }
                    c.DrawCircle(fx, fy, 6, Grout);
                    c.Set(fx, fy, Color.FromArgb(150, 190, 220), 0.6f);
                }
                // Snow.
                for (var k = 0; k < 26; k++)
                {
                    var x = (int)(Hash(k, 5, 12) * 64 + MathF.Sin(tick * 0.04f + k) * 3 + 64) % 64;
                    var y = (int)(Hash(k, 6, 12) * 64 + tick * (0.15f + Hash(k, 7, 12) * 0.2f)) % 64;
                    c.Add(x, y, Snow, 0.45f);
                }
                break;
            }
            case Theme.NightYard:
            {
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var puddle = Hash(x / 6, y / 4, 13) > 0.8f;
                    var v = 2 + Hash(x, y, 14) * 3;
                    c.Set(x, y, puddle ? Color.FromArgb((int)v, (int)(v + 2), (int)(v + 6)) : Color.FromArgb((int)v, (int)v, (int)(v + 2)), 1);
                }
                // The lighthouse beam, from the corner: stronger as the yard is relit.
                var beam = 0.25f + 0.75f * lit;
                var ang = tick * 0.025f;
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    float dx = x - 62, dy = y - 62;
                    var a = MathF.Atan2(dy, dx);
                    var diff = MathF.Abs(((a - ang) % MathF.Tau + MathF.Tau * 1.5f) % MathF.Tau - MathF.PI);
                    if (diff > 0.22f) continue;
                    var d = MathF.Sqrt(dx * dx + dy * dy);
                    c.Add(x, y, Beam, beam * (1 - diff / 0.22f) * MathF.Max(0, 1 - d / 95) * 0.5f);
                }
                c.Set(62, 62, Color.White, 0.5f + beam * 0.5f);
                c.Set(61, 62, Wall, 1);
                // Rain.
                for (var k = 0; k < 22; k++)
                {
                    var x = (int)(Hash(k, 8, 15) * 64 + tick * 0.6f) % 64;
                    var y = (int)(Hash(k, 9, 15) * 64 + tick * 1.6f) % 64;
                    for (var i = 0; i < 3; i++) c.Add(x - i / 2, y - i, Rain, 0.5f - i * 0.12f);
                }
                // Ripples in the puddles.
                for (var k = 0; k < 3; k++)
                {
                    var age = (tick + k * 23) % 70;
                    if (age > 20) continue;
                    var x = (int)(Hash(k, (tick + k * 23) / 70, 16) * 64);
                    var y = (int)(Hash(k + 9, (tick + k * 23) / 70, 16) * 64);
                    var r = age / 5f;
                    for (var i = 0; i < 12; i++)
                    {
                        var a = i * MathF.Tau / 12;
                        c.Add(x + (int)MathF.Round(MathF.Cos(a) * r), y + (int)MathF.Round(MathF.Sin(a) * r * 0.6f), Rain, 0.4f * (1 - age / 20f));
                    }
                }
                break;
            }
            case Theme.Arena:
            {
                for (var y = 0; y < 64; y++)
                for (var x = 0; x < 64; x++)
                {
                    var stripe = ((x + y + tick / 3) / 4 % 2 == 0) ? 1.4f : 1f;
                    var v = (3 + Hash(x, y, 17) * 3) * stripe;
                    c.Set(x, y, y >= 32 ? Color.FromArgb((int)(v * 2.2f), (int)(v * 1.1f), (int)v) : Color.FromArgb((int)v, (int)(v * 1.2f), (int)(v * 2.4f)), 1);
                }
                break;
            }
        }
    }
}
