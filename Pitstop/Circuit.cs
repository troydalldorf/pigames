using System.Drawing;

namespace Pitstop;

// Each entry describes an eighth of a lap. Blend adjoining sectors so the
// horizon and the outward pull on the car agree as it enters a bend.
internal sealed record Circuit(string Name, Color Sky, Color Grass, float[] Bends)
{
    public const float Length = 960;
    public const int Laps = 3;
    public const float Finish = Length * Laps;

    public static readonly Circuit[] All =
    {
        new("MONACO", Color.FromArgb(37, 72, 108), Color.FromArgb(29, 86, 75),
            new[] { 0f, .95f, -.7f, .55f, -1f, .9f, -.4f, 0f }),
        new("ALBI", Color.FromArgb(61, 93, 122), Color.FromArgb(122, 153, 158),
            new[] { 0f, -.5f, -.8f, 0f, .9f, .4f, -.6f, 0f }),
        new("LE MANS", Color.FromArgb(86, 68, 103), Color.FromArgb(50, 99, 70),
            new[] { 0f, 0f, 0f, .95f, -.6f, 0f, .7f, 0f }),
        new("JARAMA", Color.FromArgb(134, 88, 75), Color.FromArgb(148, 108, 62),
            new[] { 0f, .8f, -.9f, .85f, .4f, -.8f, -.35f, 0f }),
        new("KYALAMI", Color.FromArgb(93, 73, 105), Color.FromArgb(101, 108, 54),
            new[] { 0f, -.9f, -.4f, .7f, -.45f, 1f, .35f, 0f }),
        new("ST JOVITE", Color.FromArgb(44, 84, 101), Color.FromArgb(39, 84, 61),
            new[] { 0f, .85f, .5f, -.95f, .85f, -.95f, .65f, 0f })
    };

    public float Curve(float distance)
    {
        var sector = distance % Length * Bends.Length / Length;
        var index = (int)sector;
        var blend = sector - index;
        return Bends[index] + (Bends[(index + 1) % Bends.Length] - Bends[index]) * blend;
    }
}
