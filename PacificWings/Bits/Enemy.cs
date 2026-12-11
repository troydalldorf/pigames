using Core.Sounds;
using System.Drawing;
using Core.Display;
using Core.Display.Sprites;
using PacificWings.Bits.Movements;

namespace PacificWings.Bits;

internal enum EnemyKind { Fighter, Bomber, Boat, Flagship }

internal sealed class Enemy
{
    private readonly IMovementStrategy route;
    private readonly SpriteAnimation sprite;
    private readonly int fireInterval;
    private int fireIn, frame, hitFlash;
    private int heading;
    private int headingX, headingY;
    public int X { get; set; }
    public int Y { get; set; }
    public float Speed { get; }
    public EnemyKind Kind { get; }
    public bool HasUpgrade { get; }
    public int Health { get; private set; }
    public bool Gone { get; private set; }
    public bool Airborne => Kind is EnemyKind.Fighter or EnemyKind.Bomber;
    public int Points => Kind switch { EnemyKind.Fighter => 100, EnemyKind.Bomber => 300, EnemyKind.Boat => 400, _ => 2000 };
    public Rectangle Bounds => new(X - sprite.Width / 2 + 1, Y - sprite.Height / 2 + 1, sprite.Width - 2, sprite.Height - 2);

    public Enemy(EnemyKind kind, SpriteAnimation sprite, IMovementStrategy route, float speed, int mission, int index, bool upgrade)
    {
        Kind = kind;
        this.sprite = sprite;
        this.route = route;
        Speed = speed;
        HasUpgrade = upgrade;
        X = headingX = (int)route.StartPosition.X;
        Y = headingY = (int)route.StartPosition.Y;
        Health = kind switch { EnemyKind.Fighter => 1, EnemyKind.Bomber => 4, EnemyKind.Boat => 6, _ => 36 };
        fireInterval = (kind == EnemyKind.Flagship ? 47 : 88) - mission * 4;
        fireIn = 12 + index * 7;
    }

    public void Fly(Player player, List<Bullet> fire)
    {
        if (!route.Move(this))
        {
            Gone = true;
            return;
        }
        frame++;
        if (hitFlash > 0) hitFlash--;
        if (Math.Abs(X - headingX) + Math.Abs(Y - headingY) >= 3)
        {
            heading = (int)Math.Round(Math.Atan2(headingX - X, Y - headingY) / (Math.PI / 4));
            headingX = X;
            headingY = Y;
        }

        if (X < 3 || X > 60 || Y < 10 || Y > 48 || --fireIn > 0) return;
        fireIn = fireInterval;
        float dx = player.X - X, dy = player.Y - Y;
        float length = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        float speed = Airborne ? 0.94f : 1.12f;
        fire.Add(new Bullet(X, Y, dx / length * speed, dy / length * speed));
        Sfx.PlayVaried(Sfx.EnemyShot, 0.3f);
        if (Kind == EnemyKind.Flagship)
        {
            fire.Add(new Bullet(X - 3, Y + 3, -0.38f, 1.15f));
            fire.Add(new Bullet(X + 3, Y + 3, 0.38f, 1.15f));
        }
    }

    public void Hit()
    {
        Health--;
        Gone = Health == 0;
        hitFlash = 3;
    }

    public void Draw(IDisplay display)
    {
        if (X < -8 || X > 71 || Y < 0 || Y > 72) return;
        var animation = frame / 3 % 2;
        if (Kind == EnemyKind.Fighter)
            AircraftArt.DrawFighter(display, X, Y, heading, animation);
        else
            sprite.Draw(display, X - sprite.Width / 2, Y - sprite.Height / 2, animation);
        if (HasUpgrade) display.SetPixel(X, Y - 1, Color.Gold);
        if (fireIn <= 6 || hitFlash > 0)
            display.SetPixel(X, Y + 1, hitFlash > 0 ? Color.White : Color.OrangeRed);
    }
}
