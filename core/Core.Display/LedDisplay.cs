using System.Diagnostics;
using System.Drawing;
using Core.Display.LedMatrix;

namespace Core.Display;

public class LedDisplay : IDisplay, IDirectCanvasAccess, IAdjustableBrightness
{
    private readonly RgbLedMatrix matrix;
    private RgbLedCanvas canvas;
    private readonly Stopwatch stopwatch;
    private byte brightness;
    private int brightnessSwaps;
    
    /// <summary>
    /// Panel brightness in percent. At 100 a bright frame pulls enough current to sag the shared
    /// 5 V supply and brown out the Pi; 70 cuts those peaks by about a third and looks much the same.
    /// </summary>
    public const int MaxBrightnessPercent = 70;

    /// <param name="brightnessPercent">Starting brightness; capped at <see cref="MaxBrightnessPercent"/>.</param>
    public LedDisplay(int brightnessPercent = MaxBrightnessPercent)
    {
        matrix = new RgbLedMatrix(new RgbLedMatrixOptions
        {
            ChainLength = 1,
            Rows = 64,
            Cols = 64,
            Brightness = Math.Clamp(brightnessPercent, 1, MaxBrightnessPercent),
        });
        canvas = matrix.CreateOffscreenCanvas();
        brightness = (byte)Math.Clamp(brightnessPercent, 1, MaxBrightnessPercent);
        stopwatch = new Stopwatch();
    }

    /// <summary>The panel's brightness, which can change between frames; capped at <see cref="MaxBrightnessPercent"/>.</summary>
    public int BrightnessPercent
    {
        get => brightness;
        set
        {
            brightness = (byte)Math.Clamp(value, 1, MaxBrightnessPercent);
            matrix.Brightness = brightness;
            brightnessSwaps = 2;
        }
    }

    public int Width => 64;
    public int Height => 64;

    public void Clear()
    {
        canvas.Clear();
    }

    public void Update(int? frameIntervalMs = null)
    {
        frameIntervalMs ??= 33;
        var elapsed= stopwatch.ElapsedMilliseconds;
        if (elapsed < frameIntervalMs)
        {
            Thread.Sleep(frameIntervalMs.Value - (int)elapsed);
        }
        canvas = matrix.SwapOnVsync(canvas);
        // Some versions of the matrix library keep brightness per framebuffer and set only the
        // one on show; set it again after the next swaps so both buffers have it.
        if (brightnessSwaps > 0)
        {
            brightnessSwaps--;
            matrix.Brightness = brightness;
        }
        stopwatch.Restart();
    }

    public void SetPixel(int x, int y, Color color)
    {
        canvas.SetPixel(x, y, color);
    }
    
    public void DrawCircle(int x, int y, int radius, Color color, Color? fillColor = null)
    {
        if (fillColor != null)
        {
            for (var r = radius - 1; r > 0; r--)
            {
                canvas.DrawCircle(x, y, r, fillColor.Value);
            }
        }

        canvas.DrawCircle(x, y, radius, color);
    }

    public void DrawLine(int x0, int y0, int x1, int y1, Color color)
    {
        canvas.DrawLine(x0, y0, x1, y1, color);
    }
    
    public void DrawRectangle(int x, int y, int width, int height, Color color, Color? fillColor = null)
    {
        var x2 = x + width - 1;
        var y2 = y + height - 1;
        if (fillColor != null && width > 1 && height > 1)
        {
            for (var row = y + 1; row< y2; row++)
                canvas.DrawLine(x+1, row, x2-1, row, fillColor.Value);
        }
        canvas.DrawLine(x, y, x2, y, color);
        canvas.DrawLine(x2, y, x2, y2, color);
        canvas.DrawLine(x2, y2, x, y2, color);
        canvas.DrawLine(x, y2, x, y, color);
    }

    object IDirectCanvasAccess.GetCanvas() => canvas;
}