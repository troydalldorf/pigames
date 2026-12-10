namespace Core.Effects;

/// <summary>
/// Removes cells of a grid in waves over a few steps instead of all at once: full rows in a
/// falling-block game dissolving from the centre out, a Connect Four win, a Minesweeper reveal.
/// The game keeps its own grid; this says which cells are gone yet, and calls back as each one
/// goes so the game can throw particles from it.
/// </summary>
public class GridDissolve
{
    private readonly List<(int X, int Y, int Wave)> pending = new();
    private readonly HashSet<(int X, int Y)> gone = new();
    private Action<int, int>? onRemove;
    private int delay;
    private int stepsPerWave = 1;
    private int elapsed;

    /// <summary>True from <see cref="Start"/> until the last cell has gone.</summary>
    public bool Active => pending.Count > 0;

    /// <summary>
    /// Starts dissolving <paramref name="cells"/>. <paramref name="wave"/> gives each cell's wave
    /// (0 goes first); see <see cref="CentreOut"/> and <see cref="LeftToRight"/>. Nothing goes for
    /// the first <paramref name="delay"/> steps, then one wave every <paramref name="stepsPerWave"/>.
    /// </summary>
    public void Start(IEnumerable<(int X, int Y)> cells, Func<int, int, int> wave, Action<int, int>? onRemove = null,
        int delay = 0, int stepsPerWave = 1)
    {
        pending.Clear();
        gone.Clear();
        foreach (var (x, y) in cells) pending.Add((x, y, wave(x, y)));
        this.onRemove = onRemove;
        this.delay = delay;
        this.stepsPerWave = Math.Max(1, stepsPerWave);
        elapsed = 0;
    }

    /// <summary>Call once per game step.</summary>
    public void Update()
    {
        if (pending.Count == 0) return;
        elapsed++;
        if (elapsed <= delay) return;
        var wave = (elapsed - delay - 1) / stepsPerWave;
        for (var i = pending.Count - 1; i >= 0; i--)
        {
            var (x, y, w) = pending[i];
            if (w > wave) continue;
            pending.RemoveAt(i);
            gone.Add((x, y));
            onRemove?.Invoke(x, y);
        }
    }

    /// <summary>True once the cell at (x, y) has dissolved; draw it as empty.</summary>
    public bool IsGone(int x, int y) => gone.Contains((x, y));

    /// <summary>Forgets everything: call when the game removes the cells for real.</summary>
    public void Clear()
    {
        pending.Clear();
        gone.Clear();
    }

    /// <summary>Waves spreading sideways from the middle of a grid <paramref name="columns"/> wide.</summary>
    public static Func<int, int, int> CentreOut(int columns) =>
        (x, _) => (int)MathF.Abs(x - (columns - 1) / 2f);

    /// <summary>One column a wave, from the left.</summary>
    public static Func<int, int, int> LeftToRight => (x, _) => x;
}
