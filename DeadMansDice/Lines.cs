namespace DeadMansDice;

public enum Talk { Bid, Accuse }

/// <summary>What the characters say, at most 16 letters to fit the panel. A bid's line never hints at whether it's a bluff.</summary>
public static class Lines
{
    private static readonly string[][][] All =
    {
        new[] { new[] { "" }, new[] { "LIAR!" } },
        new[]
        {
            new[] { "IT ADDS UP.", "I HAVE CHECKED.", "A FAIR FIGURE.", "ON THE BOOKS.", "NOTE THAT DOWN.", "ROUNDED DOWN." },
            new[] { "THAT IS FRAUD!", "AUDIT!", "SHOW RECEIPTS!" },
        },
        new[]
        {
            new[] { "HAR! BEAT THAT!", "SCARED YET?", "CALL ME, I DARE", "MORE! MORE!", "EASY AS RUM.", "SINK OR SWIM!" },
            new[] { "YE LYING DOG!", "BILGE! LIAR!", "WALK THE PLANK!" },
        },
        new[]
        {
            new[] { "MM. PERHAPS.", "DO YOU DOUBT?", "I FEEL THEM.", "CAREFUL, DEAR.", "SO IT SEEMS.", "TRUST ME, DEAR." },
            new[] { "LIAR, DARLING.", "I HEARD A LIE.", "OH, SWEET LIAR." },
        },
    };

    public static string[] For(int seat, Talk talk) => All[seat][(int)talk];
    public static IEnumerable<string> Everything => All.SelectMany(s => s).SelectMany(t => t);
}
