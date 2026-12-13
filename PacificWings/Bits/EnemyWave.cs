using Core.Sounds;

namespace PacificWings.Bits;

internal sealed class EnemyWave
{
    private readonly List<Enemy> enemies = new();
    private readonly List<Enemy> joining = new();
    public bool IsComplete => enemies.Count == 0 && joining.Count == 0;
    public IReadOnlyList<Enemy> Enemies => enemies;

    /// <summary>Enemy aircraft only ram a plane flying at their height.</summary>
    public bool Touches(Player player) =>
        player.High && enemies.Exists(e => e.Airborne && !e.Gone && e.Bounds.IntersectsWith(player.Hitbox));

    public EnemyWave()
    {
    }

    public EnemyWave(EnemyWaveInfo info, int mission)
    {
        for (int i = 0; i < info.Count; i++)
            enemies.Add(new Enemy(info.Kind, info.Sprite, info.Route.Create(i), info.Speed, mission, i,
                info.Supply && i == info.Count / 2));
    }

    public void Add(Enemy enemy) => enemies.Add(enemy);

    /// <summary>Adds an enemy mid-wave (a sub launched by the tender); it joins on the next step.</summary>
    public void Join(Enemy enemy) => joining.Add(enemy);

    /// <summary>Whether a gun bullet fired at this height can hit an enemy on this layer.</summary>
    public static bool GunHits(Layer layer, bool high) => layer switch
    {
        Layer.Air => high,
        Layer.Surface => true,
        Layer.Ground => !high,
        _ => false
    };

    public void Update(Player player, List<Bullet> fire, Action<Enemy> onKill, bool hidden = false)
    {
        enemies.AddRange(joining);
        joining.Clear();
        foreach (var enemy in enemies)
        {
            enemy.Fly(player, fire, !player.High, hidden);
            if (enemy.Shielded) enemy.Shielded = enemies.Exists(e => e.Parent == enemy && !e.Gone);
            if (enemy.Gone || enemy.Y < 7) continue;
            for (int i = player.Bullets.Count - 1; i >= 0; i--)
            {
                var shot = player.Bullets[i];
                var bounds = enemy.Bounds;
                if (shot.X < bounds.Left || shot.X >= bounds.Right || shot.Y >= bounds.Bottom || shot.Y + 2 < bounds.Top) continue;
                // Bullets fly over an armoured hull (only torpedoes hurt it) and on to the turrets on its deck.
                if (!GunHits(enemy.Layer, shot.High)) continue;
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
}
