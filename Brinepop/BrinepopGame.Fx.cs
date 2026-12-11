using System.Drawing;
using Core.Effects;
using Core.Scores;

namespace Brinepop;

// Scoring extras, the high-score table, and the effects that need game state: shake, hit-stop,
// pixel shatters, the rolling score readout and the tide between rooms.
public sealed partial class BrinepopGame : IHighScoreGame
{
    internal const int ExtraLifeEvery = 10000, MaxHearts = 5;

    public string HighScoreKey => Mode == BrinepopMode.Coop ? "brinepop-coop" : "brinepop-1p";
    public string HighScoreTitle => Mode == BrinepopMode.Coop ? "BRINEPOP CO-OP" : "BRINEPOP";
    public int FinalScore => Score;

    // Points from speed bonuses so far, and the last room's.
    internal int Bonuses { get; private set; }
    internal int LastBonus { get; private set; }
    // What the score readout shows; it rolls up toward Score.
    internal int ShownScore { get; private set; }
    private int nextLifeAt = ExtraLifeEvery;

    // Shattered axolotls fall toward their own floor, so each seat has its own particles.
    private readonly Particles shards = new(gravity: 0.09f), shardsUp = new(gravity: -0.09f);
    private readonly ScreenShake shake = new();
    private readonly HitStop hitStop = new();
    private readonly Afterimage trails = new(0.4f);
    private int heartFlash, edgeFlash, introLength;
    private Color edgeColor = Color.White;

    private void AddScore(int points)
    {
        Score += points;
        while (Score >= nextLifeAt)
        {
            nextLifeAt += ExtraLifeEvery;
            if (Hearts >= MaxHearts) continue;
            Hearts++;
            heartFlash = 45;
            Core.Sounds.Sfx.Play(Core.Sounds.Sfx.ExtraLife);
            foreach (var p in Players) Note(p, "1UP", p.X, p.Y - 4, Gold);
        }
    }

    // A quick clear earns 20 points for every second left before the hurry-up, in steps of 10.
    private void AwardSpeedBonus()
    {
        var secondsLeft = Math.Max(0, HurryAt - RoomTicks) / 30;
        LastBonus = secondsLeft * 20;
        if (LastBonus == 0) return;
        Bonuses += LastBonus;
        AddScore(LastBonus);
    }

    // Where each seat's score readout sits on the real screen.
    private static (float X, float Y) ScoreSpot(Axolotl who) => who.Gravity > 0 ? (26f, 61f) : (37f, 2f);

    private void TickEffects()
    {
        foam.Update();
        shards.Update();
        shardsUp.Update();
        trails.Update();
        shake.Update();
        foreach (var note in notes) note.Update();
        foreach (var ring in rings) ring.Update();
        rings.RemoveAll(r => !r.Active);
        if (heartFlash > 0) heartFlash--;
        if (edgeFlash > 0) edgeFlash--;
        // The readout rolls quickly toward the real score.
        if (ShownScore < Score) ShownScore = Math.Min(Score, ShownScore + Math.Max(10, (Score - ShownScore) / 4));
    }

    // Ambient life while a room is being played: steam off angry crabs, foam sucked into the Undertow.
    private void TickAmbience()
    {
        foreach (var c in Crabs)
            if (c.Angry && !c.Trapped && (tick + (int)c.X) % 9 == 0)
                foam.Add(c.X + (tick % 2 == 0 ? -2 : 2), c.Y - 2 * c.Gravity, 0, -0.35f * c.Gravity, ColorFx.Dim(AngryClaw, 0.6f), 10);
        if (Whirlpool is { } w && tick % 2 == 0)
        {
            var angle = rng.NextSingle() * MathF.Tau;
            float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            // In from a ring around it, with a sideways twist so it spirals.
            foam.Add(w.X + cos * 10, w.Y + sin * 10, -cos * 0.7f - sin * 0.4f, -sin * 0.7f + cos * 0.4f,
                tick % 4 == 0 ? Foam : UndertowBlue, 13);
        }
    }

    // A caught axolotl breaks into the pixels of its own sprite, which tumble toward its floor.
    private void ShatterPlayer(Axolotl p)
    {
        var pieces = p.Gravity > 0 ? shards : shardsUp;
        int cx = (int)MathF.Round(p.X), cy = (int)MathF.Round(p.Y);
        for (int y = cy - 3; y <= cy + 3; y++)
        for (int x = cx - 3; x <= cx + 3; x++)
        {
            var part = SpritePixel(p, x, y);
            if (part == '.') continue;
            var push = (x - cx) * 0.25f + (rng.NextSingle() - 0.5f) * 0.4f;
            pieces.Add(x, y, push, -(0.6f + rng.NextSingle() * 0.9f) * p.Gravity, PixelColor(p, part), 26 + rng.Next(14));
        }
        shake.Start(10, 1, sidewaysOnly: true);
        Edge(Color.FromArgb(255, 70, 70), 14);
    }

    // A bursting bubble's rim flies outward pixel by pixel.
    private void PopRim(float x, float y, float radius, float speed, Color color, int life)
    {
        for (int i = 0; i < 12; i++)
        {
            var angle = i * MathF.Tau / 12;
            float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            foam.Add(x + cos * radius, y + sin * radius, cos * speed, sin * speed, color, life);
        }
    }

    // Lights the left and right screen edges for a moment: the panel-friendly stand-in for a full-screen flash.
    private void Edge(Color color, int frames)
    {
        edgeColor = color;
        edgeFlash = Math.Max(edgeFlash, frames);
    }

    // How much of the screen the tide covers, 0 to 1: rising after a room is cleared, draining as the next begins.
    internal float TideCover()
    {
        if (Stage == Phase.Results && Hearts > 0 && Room < Grotto.Rooms.Length - 1)
            return Math.Clamp((40 - phaseTicks) / 40f, 0, 1);
        if (Stage == Phase.Intro)
            return Math.Clamp(1 - (introLength - phaseTicks) / 30f, 0, 1);
        return 0;
    }
}
