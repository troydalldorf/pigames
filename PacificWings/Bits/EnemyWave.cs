using Core.Sounds;
using Core.Display;

namespace PacificWings.Bits;

internal sealed class EnemyWave
{
    private readonly List<Enemy> enemies = new();
    public bool IsComplete => enemies.Count == 0;
    public bool Touches(Player player) =>
        enemies.Exists(e => e.Airborne && e.Bounds.IntersectsWith(player.Hitbox));

    public EnemyWave(EnemyWaveInfo info, int mission)
    {
        for (int i = 0; i < info.Count; i++)
            enemies.Add(new Enemy(info.Kind, info.Sprite, info.Route.Create(i), info.Speed, mission, i,
                info.Supply && i == info.Count / 2));
    }

    public void Update(Player player, List<Bullet> fire, Action<Enemy> onKill)
    {
        foreach (var enemy in enemies)
        {
            enemy.Fly(player, fire);
            if (enemy.Gone || enemy.Y < 7) continue;
            for (int i = player.Bullets.Count - 1; i >= 0; i--)
            {
                var shot = player.Bullets[i];
                var bounds = enemy.Bounds;
                if (shot.X < bounds.Left || shot.X >= bounds.Right || shot.Y >= bounds.Bottom || shot.Y + 2 < bounds.Top) continue;
                player.Bullets.RemoveAt(i);
                enemy.Hit();
                if (!enemy.Gone) Sfx.PlayVaried(Sfx.Hit, 0.5f);
                if (enemy.Gone)
                {
                    onKill(enemy);
                    break;
                }
            }
        }
        enemies.RemoveAll(e => e.Gone);
    }

    public void Draw(IDisplay display)
    {
        foreach (var enemy in enemies) enemy.Draw(display);
    }
}
