using Core.Display.Sprites;
using PacificWings.Bits.Movements;

namespace PacificWings.Bits;

internal record EnemyWaveInfo(EnemyKind Kind, SpriteAnimation Sprite, int Count, float Speed, IMovementStrategyFactory Route, bool Supply);
