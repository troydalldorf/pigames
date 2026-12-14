# Gear Works

A mechanical placement puzzle for the 64×64 table cabinet, on the Puzzle shelf with solo and
shared-bench CO-OP. Each workshop is a pegboard bench with a motor, machines that must turn at an
exact speed and direction, and far more pegs than you need. You get a small tray of gears and
compound shafts; fit them on the right pegs so every machine runs. 31 workshops in four halls.

## Controls

- Stick: move between pegs (P2's stick is inverted: that seat faces the other way).
- Green: on an empty peg, fit the selected part. On a full peg, swap in the next part (or the other
  face of a compound) that is in stock and fits.
- Red: lift the part on this peg back into the tray; on an empty peg, undo the last edit.
- Blue tap: select the next part in the tray. Hold Blue: a hint (costs score).
- Yellow (P1): the cabinet's standard pause menu.

The part under the cursor is previewed as a faint gear: green if it fits, red if it would clash
(with a gear, a bolt or bar, or the edge of the bench); its would-be meshes glint. The tray at the
bottom shows each kind of part with a column of pips for how many are left; the selected one sits
on a lit pad (P1 green, P2 amber). On the title, the stick picks the hall to start from.

## Mechanics

- Gears have pitch radius 2/4/6 px (small/medium/large; 4/8/12 teeth). Two gears in the same deck
  mesh when their centres are exactly r1 + r2 apart, on a row, a column, or the (6,8) diagonal for
  a medium and a large (6² + 8² = 10²). Any other overlap of their tips is refused.
- Each mesh reverses direction and scales speed by driver radius / driven radius. Speeds are exact
  rationals, so a machine labelled 9/4 needs exactly 9/4 turns per motor turn.
- Compound shafts carry a brass front gear and a blue rear gear that turn together. The decks are
  independent planes: a rear gear only meshes rear gears (compounds and rear-deck machines). Flip a
  compound (Green on it) to swap its faces. Two compound stages multiply their ratios.
- Machines show their wanted speed as a label and their wanted direction as an arrow (right is
  clockwise); a lamp orbits the housing at the wanted speed. A machine driven wrongly flashes its
  actual speed and direction in red.
- Bells must stay still: any driven gear meshing a bell rings it and the bench can't be finished.
- Fixed idlers are bolted to the bench; they carry power (or send it the wrong way round).
- A loop that disagrees with itself (an odd loop, mismatched ratios, or two motors fighting) locks
  the whole train; nothing turns until it's broken.
- Some workshops have a second motor turning the other way.

Placed gears are tinted by their direction (gold clockwise, bronze counter-clockwise; light and deep
blue on the rear deck), so neighbours in mesh always contrast. Undriven parts are dull.

## Halls

1. Apprentice (7): fitting, reversal, speed is size, the diagonal mesh, bolts, scarce stock,
   sharing one gear between two machines.
2. Clockroom (8): bells, stray idlers and locks, a counter-rotating second motor, three machines.
3. Gearbox Hall (8): compound shafts, flipping, rear-deck machines, two-stage ratios.
4. Foundry (8): six to ten parts with compound trains, several bells, two motors, three machines.

## Scoring

A workshop is worth 400 / 600 / 800 / 1000 points in halls 1–4: full value at par (the proven
fewest parts), 20% less per extra part on the bench when it runs, 30% less per hint (at least 15%).
Starting at a later hall skips the earlier workshops' points. High scores: `gear-works-1p`,
`gear-works-coop`.

## How the workshops were made

`Solver` (in the game) searches pegs × tray parts exhaustively. A part that isn't driven does
nothing, so it grows trains outward from the motors, breadth first by part count, merging
arrangements reached in different orders and pruning clashes, locks, ringing bells and machines
already at the wrong speed (adding parts can't repair those).

The benches were generated offline by `tests/GearWorksSim/Designer.cs` from the briefs in
`Drafts.cs`: grow an intended train from the motor (with compounds and diagonals as briefed), put
the machines at its ends, add bells and stray idlers as lures (a peg a turning gear could drive,
with the bell meshing whatever sits there) and bolts, then add decoy pegs one by one, keeping each
only if the solver still finds the same minimum and a single minimal solution. Of many seeds, the
bench with the largest search is kept. The specs in `Workshop.cs` store each workshop's minimal
solutions; hints walk towards the one closest to the bench (lift a wrong part, else fit a missing
one that will be driven), with no search on the Pi.

## Run the tests

```sh
dotnet run --project tests/GearWorksSim                        # all checks + the solver table
dotnet run --project tests/GearWorksSim -- table               # just the per-workshop table
GEARWORKS_SNAP=/tmp/gears dotnet run --project tests/GearWorksSim               # PNG frames
GEARWORKS_SNAP=/tmp/gears GEARWORKS_ANIM=1 dotnet run --project tests/GearWorksSim
dotnet run --project tests/GearWorksSim -c Release -- design 12 # re-run the designer for workshop 12
dotnet run --project tests/MenuSim
```

The simulator proves, for every workshop, that the search completes, par is the minimum, the stored
solutions are exactly the minimal ones and fit the tray, and every peg is reachable with the stick.
It checks the mechanics on small benches (odd-loop lock, fighting motors, bells, compounds, the
diagonal, bolts and the bench edge), that hints alone solve every workshop from empty or cluttered
benches, both seats' controls (P2 inverted), simultaneous presses, wrong turns (lock, bell, wrong
speed) shown through the controls, the full campaign in 1P and in CO-OP with both seats fitting
parts, the hall picker, and the frame-brightness budget (44/255 mean max-channel, the cabinet's
brown-out limit).
