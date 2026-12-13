using System.Drawing;
using Core;
using Core.Sounds;

namespace PacificWings.Bits;

internal sealed class Player
{
    public const int MaxLives = 5, MaxTorpedoes = 5, StartTorpedoes = 3;
    public int X { get; private set; } = 32;
    public int Y { get; private set; } = 54;
    public int Lives { get; set; } = 3;
    public int Weapon { get; set; }
    public bool Vulnerable => Lives > 0 && protection == 0;
    public bool Protected => protection > 0;
    public Rectangle Hitbox => new(X - 1, Y - 2, 3, 5);
    public List<Bullet> Bullets { get; } = new();
    public int Frame => frame;

    /// <summary>1 at cruising height, 0 at the wavetop; eases between the two.</summary>
    public float Altitude { get; private set; } = 1;
    public bool High => Altitude > 0.5f;
    /// <summary>Low enough to launch a torpedo or drop a bomb.</summary>
    public bool OnDeck => Altitude < 0.3f;
    public int Torpedoes { get; set; } = StartTorpedoes;
    /// <summary>Flying south on the run home: the plane faces down the screen and fires down.</summary>
    public bool Reversed { get; set; }
    /// <summary>Escort planes beside you: bit 0 the left one, bit 1 the right one.</summary>
    public int Wingmen { get; set; }

    private int cooldown, protection, frame;
    private float positionX = 32, positionY = 54;

    public void Fly(JoystickDirection direction, bool dive = false)
    {
        int dx = (direction.IsRight() ? 1 : 0) - (direction.IsLeft() ? 1 : 0);
        int dy = (direction.IsDown() ? 1 : 0) - (direction.IsUp() ? 1 : 0);
        float speed = dx != 0 && dy != 0 ? 1.2f : 1.7f;
        if (!High) speed *= 0.7f;
        var wasHigh = High;
        Altitude += ((dive ? 0 : 1) - Altitude) * 0.2f;
        if (Math.Abs(Altitude - (dive ? 0 : 1)) < 0.01f) Altitude = dive ? 0 : 1;
        if (wasHigh != High) Sfx.Play(Sfx.Whoosh, 0.35f, High ? 1.3f : 0.8f);
        positionX = Math.Clamp(positionX + dx * speed, 5, 58);
        positionY = Math.Clamp(positionY + dy * speed, 11, 59);
        X = (int)MathF.Round(positionX);
        Y = (int)MathF.Round(positionY);
        frame++;
        if (protection > 0) protection--;

        if (cooldown > 0) cooldown--;
        if (cooldown == 0)
        {
            cooldown = Weapon == 3 ? 5 : 8;
            Sfx.PlayVaried(Sfx.Shoot, 0.4f);
            int s = Reversed ? -1 : 1;
            var high = High;
            if (Weapon == 0) Bullets.Add(new Bullet(X, Y - 4 * s, 0, -3 * s) { High = high });
            else
            {
                Bullets.Add(new Bullet(X - 3, Y - 3 * s, 0, -3 * s) { High = high });
                Bullets.Add(new Bullet(X + 3, Y - 3 * s, 0, -3 * s) { High = high });
            }
            if (Weapon >= 2)
            {
                Bullets.Add(new Bullet(X - 4, Y - 2 * s, -0.85f, -2.7f * s) { High = high });
                Bullets.Add(new Bullet(X + 4, Y - 2 * s, 0.85f, -2.7f * s) { High = high });
            }
            if ((Wingmen & 1) != 0) Bullets.Add(new Bullet(X - 9, Y - 2 * s, 0, -3 * s) { High = high });
            if ((Wingmen & 2) != 0) Bullets.Add(new Bullet(X + 9, Y - 2 * s, 0, -3 * s) { High = high });
        }
        foreach (var bullet in Bullets) bullet.Update();
        Bullets.RemoveAll(b => b.Offscreen);
    }

    /// <summary>Wind: a sideways shove at height.</summary>
    public void Push(float dx)
    {
        positionX = Math.Clamp(positionX + dx, 5, 58);
        X = (int)MathF.Round(positionX);
    }

    /// <summary>Steers sideways only, for the carrier approach.</summary>
    public void Steer(JoystickDirection direction, float speed)
    {
        int dx = (direction.IsRight() ? 1 : 0) - (direction.IsLeft() ? 1 : 0);
        positionX = Math.Clamp(positionX + dx * speed, 5, 58);
        X = (int)MathF.Round(positionX);
        frame++;
    }

    public void Place(float x, float y, float altitude)
    {
        positionX = x;
        positionY = y;
        X = (int)MathF.Round(x);
        Y = (int)MathF.Round(y);
        Altitude = altitude;
    }

    public void Hit()
    {
        Lives--;
        Weapon = 0;
        Wingmen = 0;
        Bullets.Clear();
    }

    public void Respawn()
    {
        X = 32;
        Y = Reversed ? 16 : 54;
        positionX = X;
        positionY = Y;
        Altitude = 1;
        protection = 60;
        cooldown = 0;
    }

    public void Upgrade() => Weapon = Math.Min(3, Weapon + 1);
}
