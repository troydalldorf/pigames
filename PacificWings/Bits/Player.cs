using System.Drawing;
using Core;
using Core.Display;
using Core.Sounds;

namespace PacificWings.Bits;

internal sealed class Player
{
    public int X { get; private set; } = 32;
    public int Y { get; private set; } = 54;
    public int Lives { get; private set; } = 3;
    public int Weapon { get; private set; }
    public bool Vulnerable => Lives > 0 && protection == 0;
    public Rectangle Hitbox => new(X - 1, Y - 2, 3, 5);
    public List<Bullet> Bullets { get; } = new();
    private int cooldown, protection, frame;
    private float positionX = 32, positionY = 54;

    public void Fly(JoystickDirection direction)
    {
        int dx = (direction.IsRight() ? 1 : 0) - (direction.IsLeft() ? 1 : 0);
        int dy = (direction.IsDown() ? 1 : 0) - (direction.IsUp() ? 1 : 0);
        float speed = dx != 0 && dy != 0 ? 1.2f : 1.7f;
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
            if (Weapon == 0) Bullets.Add(new Bullet(X, Y - 4, 0, -3));
            else
            {
                Bullets.Add(new Bullet(X - 3, Y - 3, 0, -3));
                Bullets.Add(new Bullet(X + 3, Y - 3, 0, -3));
            }
            if (Weapon >= 2)
            {
                Bullets.Add(new Bullet(X - 4, Y - 2, -0.85f, -2.7f));
                Bullets.Add(new Bullet(X + 4, Y - 2, 0.85f, -2.7f));
            }
        }
        foreach (var bullet in Bullets) bullet.Update();
        Bullets.RemoveAll(b => b.Offscreen);
    }

    public void Hit()
    {
        Lives--;
        Weapon = 0;
        Bullets.Clear();
    }

    public void Respawn()
    {
        X = 32;
        Y = 54;
        positionX = X;
        positionY = Y;
        protection = 60;
        cooldown = 0;
    }

    public void Upgrade() => Weapon = Math.Min(3, Weapon + 1);

    public void Draw(IDisplay display)
    {
        foreach (var bullet in Bullets) bullet.Draw(display, false);
        if (protection == 0 || protection % 6 < 3)
            AircraftArt.Lightning.Draw(display, X - 5, Y - 4, frame / 3 % 2);
    }
}
