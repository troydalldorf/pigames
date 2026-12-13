# Laser Lab

A native 64x64 optical engineering puzzle, on the Puzzle shelf, with 1P and shared-bench CO-OP.
Rotate mirrors and beam splitters until every receiver is lit by the matching laser. There is no
time limit. The first four chambers teach reflection; later chambers introduce split beams,
crossing colors and interleaved paths.

- Stick: move the cursor (P2 is inverted for the opposite-side seat).
- Green: rotate the selected mirror/splitter; start or advance the briefing/clear screen.
- Red: undo the last rotation (shared history in co-op).
- Blue: apply one rotation from the closest solution, with a score cost.
- Yellow (P1): the standard arcade pause menu.

Every chamber awards up to 1000 points, minus 45 per extra rotation and 180 per hint
(minimum 100). Undo does not refund a move or hint. The two modes have separate high-score tables.
Receivers must stay charged briefly before the chamber locks and celebrates.

The pure optics engine is independent of rendering. A ray state is keyed by cell, direction,
and color, so split/loop networks are finite. A bounded nearest-solution search makes hints
respect alternative solutions. Campaign levels are editable as 7x6 ASCII grids in
`LabCampaign.cs`, where the zero mask is a verified solution and the initial mask scrambles it.

The native display uses the cabinet's additive pixel canvas pattern, particles, rings,
sweep, tiny font and synthesized sounds. The fixed-step runner provides 30 updates/second.
Effects are intentionally sparse and dark outside the laser paths to keep the cabinet bright
without a full-screen current spike.

Run the simulator:

```sh
dotnet run --project tests/LaserLabSim
LASERLAB_SNAP=/tmp/laserlab dotnet run --project tests/LaserLabSim
```
