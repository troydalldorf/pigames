namespace Core.Display;

/// <summary>A display whose brightness can change while it runs (the LED panel).</summary>
public interface IAdjustableBrightness
{
    /// <summary>Brightness in percent, 1 to 100.</summary>
    int BrightnessPercent { get; set; }
}
