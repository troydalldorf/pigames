# Laser Lab

An optics placement puzzle for the 64x64 table, on the Puzzle shelf, with 1P and shared-bench CO-OP.
Each chamber starts with only its fixtures; you build the light path from a small tray of parts.
No timer. Thirty chambers in four labs.

## The bench

A 9x7 grid of 7-pixel cells, with the HUD above and the tray below.

- **Emitters** fire a red, green or blue beam.
- **Targets** want an exact colour through their **window** (the open side of the ring): red, green, blue,
  or a mix — yellow (R+G), magenta (R+B), cyan (G+B), white (R+G+B). Exactly that set of bands must arrive:
  a missing band or one extra band spoils it. Light on a target's back is simply absorbed.
- **Keep-dark sensors** (grey diamonds) must get no light at all.
- **Walls** absorb. **Bolted** parts (rivets at the corners) can't be moved or turned.

## The tray

- **Mirror** (silver): turns a beam 90 degrees, either diagonal.
- **Splitter** (dotted gold): passes the beam straight on *and* reflects a copy. Two beams entering one
  splitter come out mixed on both outputs, so mixing always makes two beams — the spare one has to go
  somewhere harmless.
- **Filters** (coloured squares): pass one band in any direction, absorb the others.

Tray counts are limited, and some later chambers include a decoy part. The chamber is charged when every
target has its exact colour and every sensor is dark.

## Controls

- Stick: move the cursor (P2's stick is turned for the opposite seat).
- Green: place the selected part on an empty cell; on a placed mirror or splitter, turn it; on a placed
  filter, swap it for another filter colour still in the tray.
- Red: pick a placed part back up (it becomes the selected part).
- Blue tap: select the next part in the tray. **Hold Blue**: hint (also on the pause screen).
- Yellow (P1): the arcade pause menu.

Moving onto a fixture names it in the HUD for a moment ("WANTS YELLOW", "KEEP DARK").

## Scoring

Each chamber: 1000, +100 for every tray part left unused, -250 per hint, -10 per action past an allowance
of three per part of the shortest solution plus six; at least 50. 1P and CO-OP have their own tables
(`laser-lab-1p`, `laser-lab-coop`).

Finishing a lab opens the next one in the picker on the title screen (left/right), saved as
`laser-lab-lab.txt` beside the high scores. Starting at a later lab simply plays fewer chambers, so it scores less.

## Hints

A hint first runs the solver from the current bench, keeping every part already placed, with a 120k-node
budget (milliseconds); if that finds a finish it places its next part. Otherwise it falls back to the
stored solution: it fixes or lifts a wrong part first, then adds a missing one.

## Solver and proof

`Solver.cs` is an exhaustive search that follows the light: the first time a beam reaches an undecided
cell, that cell is decided for good — left empty or given a tray part in either orientation — and all beams
are carried on. A useful part is always lit, so this reaches every solution exactly once, and because a decided
cell never changes, a lit sensor or a wrong band through a target's window prunes the branch immediately;
a target still missing a band that no frontier beam carries, or whose window line is closed, prunes too.

`tests/LaserLabSim` runs it on every chamber and checks: solvable, the stored solution is a shortest one,
the late lab needs 6+ parts with at most two shortest builds, and the search grows across the campaign. It
prints a table (tray, minimum parts, number of solutions, solutions at the minimum, search nodes).
It also drives the real game: controls from both seats, hints solving every chamber (even from a wrong
start), the full campaign in 1P and CO-OP by scripted play, the lab picker and saved progress, and the
cabinet brightness budget.

Chambers are written in `LabCampaign.cs` as 9 two-character tokens per row with the stored solution in
upper case (stripped into the tray at load); see `LabLevel` in `Optics.cs` for the token list. Most were
drafted with a generator (random builds, targets at beam ends, sensors added where alternative solutions
shine) and cleaned of any wall or sensor that didn't change the solution count, then named and ordered by hand.

## Look

Drawn with Core's `LitCanvas`: a dark plate, a light map so every beam tints the floor around it, then emissive
beams with bloom. Bands add, so a red and a green beam on one line read yellow. Particles, rings and a sweep
mark placements, locked targets and charged chambers. The bench stays dark so bright frames don't brown out
the cabinet's supply; the sim checks mean and peak frame brightness.

```sh
dotnet run --project tests/LaserLabSim                       # full proof (about a minute)
LASERLAB_FAST=1 dotnet run --project tests/LaserLabSim       # skip the exhaustive search
LASERLAB_SNAP=/tmp/laserlab dotnet run --project tests/LaserLabSim   # 8x PNG snapshots
```
