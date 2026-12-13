using Core.Sounds;
using System.Drawing;
using Core.Display.Sprites;
using PacificWings.Bits.Movements;

namespace PacificWings.Bits;

internal enum EnemyKind
{
    Fighter, Bomber, Boat, Flagship,
    Sub, TorpedoBoat, DiveBomber, Searchlight, Nest, Chaser, Turret,
    Tender, FlyingBoat, Battery, Cruiser, Fortress, Battleship
}

/// <summary>
/// Where a target is, which decides what can hit it. Air: guns from high only. Surface: guns from
/// either height (the classic rule for boats). Ground: guns from low only (strafing). Deep: a dived
/// sub, torpedoes only. Hull: a big ship's hull, torpedoes only.
/// </summary>
internal enum Layer { Air, Surface, Ground, Deep, Hull }

internal sealed class Enemy
{
    private readonly IMovementStrategy route;
    private readonly int fireInterval;
    private int fireIn, hitFlash;
    private int heading;
    private int headingX, headingY;
    public ISprite Sprite { get; }
    public int X { get; set; }
    public int Y { get; set; }
    public float Speed { get; }
    public EnemyKind Kind { get; }
    public Layer Layer { get; set; }
    public bool HasUpgrade { get; }
    public int Health { get; private set; }
    public int MaxHealth { get; }
    public bool Gone { get; private set; }
    public int Frame { get; private set; }
    public int Heading => heading;
    public bool Flashing => hitFlash > 0;
    public bool AboutToFire => fireIn <= 6;
    public int Width { get; }
    public int Height { get; }

    // For enemies with their own behaviour (see Routes): a parent they ride on, a ship they dive at,
    // a searchlight's beam angle and how long it has held the player.
    public Enemy? Parent { get; init; }
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
    public Friendly? Target { get; set; }
    public float Angle { get; set; }
    public int Lock { get; set; }
    /// <summary>Takes no damage while its children (turrets, searchlights) are still up.</summary>
    public bool Shielded { get; set; }

    public bool Airborne => Layer == Layer.Air;
    public bool Boss => Kind is EnemyKind.Flagship or EnemyKind.Tender or EnemyKind.FlyingBoat or EnemyKind.Battery
        or EnemyKind.Cruiser or EnemyKind.Fortress or EnemyKind.Battleship;
    public int Points => Kind switch
    {
        EnemyKind.Fighter => 100, EnemyKind.Bomber => 300, EnemyKind.Boat => 400, EnemyKind.Flagship => 2000,
        EnemyKind.Sub => 500, EnemyKind.TorpedoBoat => 400, EnemyKind.DiveBomber => 400, EnemyKind.Searchlight => 600,
        EnemyKind.Nest => 500, EnemyKind.Chaser => 150, EnemyKind.Turret => 800,
        _ => 5000
    };
    public Rectangle Bounds => new(X - Width / 2 + 1, Y - Height / 2 + 1, Width - 2, Height - 2);

    public Enemy(EnemyKind kind, ISprite sprite, IMovementStrategy route, float speed, int mission, int index, bool upgrade,
        int? health = null, int? interval = null, int? width = null, int? height = null)
    {
        Kind = kind;
        Sprite = sprite;
        this.route = route;
        Speed = speed;
        HasUpgrade = upgrade;
        Width = width ?? sprite.Width;
        Height = height ?? sprite.Height;
        X = headingX = (int)route.StartPosition.X;
        Y = headingY = (int)route.StartPosition.Y;
        Layer = kind switch
        {
            EnemyKind.Fighter or EnemyKind.Bomber or EnemyKind.DiveBomber or EnemyKind.Chaser or EnemyKind.FlyingBoat => Layer.Air,
            EnemyKind.Searchlight or EnemyKind.Nest or EnemyKind.Fortress or EnemyKind.Battery => Layer.Ground,
            EnemyKind.Sub => Layer.Deep,
            EnemyKind.Tender or EnemyKind.Battleship => Layer.Hull,
            _ => Layer.Surface
        };
        Health = health ?? kind switch { EnemyKind.Fighter => 1, EnemyKind.Bomber => 4, EnemyKind.Boat => 6, _ => 36 };
        MaxHealth = Health;
        fireInterval = interval ?? (kind == EnemyKind.Flagship ? 47 : 88) - mission * 4;
        fireIn = 12 + index * 7;
    }

    /// <summary>
    /// Moves and maybe fires. <paramref name="low"/>: the player is at wavetop height, where ship and
    /// ground guns fire twice as often. <paramref name="hidden"/>: the player is inside storm cloud,
    /// so aimed fire can't find them and goes straight down instead.
    /// </summary>
    public void Fly(Player player, List<Bullet> fire, bool low = false, bool hidden = false)
    {
        if (Parent is { Gone: true } || !route.Move(this))
        {
            Gone = true;
            return;
        }
        Frame++;
        if (hitFlash > 0) hitFlash--;
        if (Math.Abs(X - headingX) + Math.Abs(Y - headingY) >= 3)
        {
            heading = (int)Math.Round(Math.Atan2(headingX - X, Y - headingY) / (Math.PI / 4));
            headingX = X;
            headingY = Y;
        }

        // Searchlights only spot, dived subs can't fire, and the battery is blind until its lights are out.
        if (Kind is EnemyKind.Searchlight || Layer == Layer.Deep || Kind == EnemyKind.Battery && Shielded) return;
        if (low && !Airborne && fireIn > 1) fireIn--;
        if (X < 3 || X > 60 || Y < 10 || Y > 48 || --fireIn > 0) return;
        fireIn = fireInterval;
        float dx = player.X - X, dy = player.Y - Y;
        if (hidden && Airborne) (dx, dy) = (0, Kind == EnemyKind.Chaser ? -1 : 1);
        float length = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        float speed = Airborne ? 0.94f : 1.12f;
        fire.Add(new Bullet(X, Y, dx / length * speed, dy / length * speed));
        Sfx.PlayVaried(Sfx.EnemyShot, 0.3f);
        if (Kind is EnemyKind.Flagship or EnemyKind.FlyingBoat or EnemyKind.Cruiser or EnemyKind.Fortress or EnemyKind.Battery)
        {
            fire.Add(new Bullet(X - 3, Y + 3, -0.38f, 1.15f));
            fire.Add(new Bullet(X + 3, Y + 3, 0.38f, 1.15f));
        }
    }

    public void Hit(int damage = 1)
    {
        if (Shielded) return;
        Health = Math.Max(0, Health - damage);
        Gone = Health == 0;
        hitFlash = 3;
    }

    /// <summary>Removes an enemy without a kill (a dive bomber that has dropped its bomb and climbed away).</summary>
    public void Leave() => Gone = true;
}
