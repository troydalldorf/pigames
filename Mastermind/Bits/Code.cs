namespace MastermindGame.Bits;

public class Code
{
    public const int Length = 4;
    protected static readonly int MaxCodeValue = System.Enum.GetValues<CodeValue>().Length;
    private readonly CodeValue?[] sequence;

    public Code()
    {
        sequence = new CodeValue?[Length];
    }
    
    public static Code GenerateRandomCode()
    {
        var code = new Code();
        for (var i = 0; i < Length; i++)
        {
            code.sequence[i] = (CodeValue)Random.Shared.Next(MaxCodeValue);
        }
        return code;
    }
    
    public bool AnyNull() => sequence.Any(s => s == null);
    
    public CodeValue? this[int index]
    {
        get => sequence[index];
        set => sequence[index] = value;
    }
}