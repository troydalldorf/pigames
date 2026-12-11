namespace Overspeed;

/// <summary>
/// A computer player's habits. Times are in 60-per-second steps.
/// </summary>
/// <param name="Name">Shown on the intro and lap banners (at most 7 letters).</param>
/// <param name="ReactSteps">Average time to spot a play once the last one is done.</param>
/// <param name="Jitter">How much that time varies, as a fraction of it (0.4 = ±20%).</param>
/// <param name="FumbleChance">Chance a play is a mistake: a card that fits nowhere.</param>
/// <param name="HoardsChaos">Keeps chaos cards until the rival is down to their last 8 cards.</param>
/// <param name="Bursts">After a play, usually spots the next one at once: chases chains for junk.</param>
/// <param name="Mirrors">Prefers the pile its rival played on last, to steal it.</param>
public sealed record Rival(string Name, int ReactSteps, float Jitter = 0.6f, float FumbleChance = 0, bool HoardsChaos = false,
    bool Bursts = false, bool Mirrors = false);

public static class Rivals
{
    /// <summary>The Gauntlet, in order.</summary>
    public static readonly IReadOnlyList<Rival> All = new Rival[]
    {
        new("TUMBLE", 72, 0.5f),
        new("FLICK", 56, 0.9f, FumbleChance: 0.06f),
        new("HOARDER", 50, HoardsChaos: true),
        new("GRAVEL", 58, Bursts: true),
        new("MIRROR", 42, Mirrors: true),
        new("REDLINE", 28, 0.4f, Bursts: true),
    };

    /// <summary>A plain, even opponent for tests: both seats at this make a fair match.</summary>
    public static readonly Rival Even = new("EVEN", 36);
}

/// <summary>
/// Plays one seat through the same moves a person has: it picks a card it can see fits, walks the
/// cursor there a slot at a time, then slams. It reads only what's on the screen.
/// </summary>
public sealed class SpeedBot
{
    private readonly Random random;
    private int busyUntil;
    private Plan? plan;
    private bool quick;

    private sealed record Plan(int Slot, bool Dump, bool Leftmost);

    public SpeedBot(Rival rival, Random random)
    {
        Rival = rival;
        this.random = random;
    }

    public Rival Rival { get; }

    public void Reset()
    {
        plan = null;
        busyUntil = 0;
        quick = false;
    }

    internal void Step(OverspeedGame game, OverspeedGame.Seat s)
    {
        if (!game.InPlay) return;
        var now = game.StepNow;
        if (now < busyUntil) return;
        if (now < s.FrozenUntil)
        {
            game.CrackIce(s);
            busyUntil = now + 9;
            return;
        }
        if (now < s.LockUntil) return;

        if (plan == null)
        {
            plan = Choose(game, s);
            busyUntil = now + (plan == null ? 4 : React(game));
            return;
        }

        if (s.Cursor != plan.Slot)
        {
            game.MoveCursor(s, plan.Slot > s.Cursor ? 1 : -1);
            busyUntil = now + (now < s.FlippedUntil ? 8 : 3);
            return;
        }

        var card = s.Hand[s.Cursor];
        quick = false;
        if (plan.Dump)
        {
            if (card != null) game.Dump(s);
        }
        else if (card != null)
        {
            // Look again: the pile may have changed while the cursor travelled.
            var fits = game.Piles.Any(p => game.Fits(card, p));
            if (fits || card.Value.IsPlain && random.NextDouble() < Rival.FumbleChance)
                quick = game.Slam(s, plan.Leftmost) && Rival.Bursts && random.NextDouble() < 0.7;
        }
        plan = null;
        busyUntil = now + 2;
    }

    private int React(OverspeedGame game)
    {
        var gear = 1 - 0.07f * (game.Gear - 1);
        var t = Rival.ReactSteps * gear * (1 - Rival.Jitter / 2 + (float)random.NextDouble() * Rival.Jitter);
        if (quick) t *= 0.35f;
        return Math.Max(3, (int)MathF.Round(t));
    }

    private Plan? Choose(OverspeedGame game, OverspeedGame.Seat s)
    {
        var options = Enumerable.Range(0, OverspeedGame.HandSize)
            .Where(i => s.Hand[i] is { IsJunk: false } c && game.Piles.Any(p => game.Fits(c, p))).ToList();

        // Now and then, a mistake: a card that fits nowhere.
        if (Rival.FumbleChance > 0 && random.NextDouble() < Rival.FumbleChance)
        {
            var wrong = Enumerable.Range(0, OverspeedGame.HandSize).Where(i => s.Hand[i] is { IsPlain: true } && !options.Contains(i)).ToList();
            if (wrong.Count > 0) return new Plan(wrong[random.Next(wrong.Count)], false, true);
        }

        if (options.Count > 0)
        {
            var rival = game.SeatOf(3 - s.Id);
            var chaos = options.Where(i => s.Hand[i]!.Value.IsChaos).ToList();
            var plain = options.Except(chaos).ToList();
            // A hoarder still plays one when nothing else can move, or the game would stall.
            var hoarding = Rival.HoardsChaos && rival.Active && rival.CardsLeft > 8 && (plain.Count > 0 || game.CanMove(rival.Id));
            var useChaos = chaos.Count > 0 && !hoarding &&
                           (plain.Count == 0 || random.NextDouble() < 0.6);
            if (useChaos) return new Plan(chaos[0], false, random.NextDouble() < 0.5);
            if (plain.Count == 0)
            {
                // Only hoarded chaos cards fit: dump junk if any, else wait.
                var junk = Array.FindIndex(s.Hand, c => c is { IsJunk: true });
                return junk >= 0 ? new Plan(junk, true, true) : null;
            }

            if (Rival.Mirrors && rival.LastPile is { } stolen)
                foreach (var i in plain.OrderBy(i => Math.Abs(i - s.Cursor)))
                {
                    var targets = game.Targets(s.Id, s.Hand[i]);
                    if (targets.Contains(stolen)) return new Plan(i, false, targets[0] == stolen);
                }

            var nearest = plain.OrderBy(i => Math.Abs(i - s.Cursor)).ThenBy(_ => random.Next()).First();
            return new Plan(nearest, false, random.NextDouble() < 0.5);
        }

        var j = Array.FindIndex(s.Hand, c => c is { IsJunk: true });
        if (j >= 0) return new Plan(j, true, true);
        // Stuck: cycle a card through the stock now and then, hoping for a fit.
        if (s.Stock.Count > 0 && game.StuckSteps > 15 && random.NextDouble() < 0.4)
        {
            var any = Enumerable.Range(0, OverspeedGame.HandSize).Where(i => s.Hand[i] != null).ToList();
            if (any.Count > 0) return new Plan(any[random.Next(any.Count)], true, true);
        }
        return null;
    }
}
