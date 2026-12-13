# Gear Works

A native 64×64 mechanical engineering campaign, on the Puzzle shelf with solo and shared-bench CO-OP.
Fourteen workshops progress from fitting a single idler to powering a whole factory with compound
transmissions. There is no countdown: players can experiment freely.

- Stick: select the next shaft (P2 is inverted on the opposite side).
- Green: cycle the wheel on the selected editable mount: empty, small, medium, large.
- Red: undo the last edit (shared history in co-op).
- Blue: apply one edit from a nearest winning arrangement, with a score cost.
- Yellow (P1): the cabinet's standard pause menu.
- Select a teal-outlined output shaft to see its required and actual speed/direction in the lower strip.

Each normal gear has a pitch radius of 2/4/6 and 4/8/12 teeth (1:2:3). Touching pitch circles mesh;
the driver radius divided by the driven radius gives the angular speed ratio, and each external mesh
reverses direction. Overlapping pitch circles or a driven inconsistent loop jam the bench. A compound
shaft has a brass front gear and a steel-blue rear gear that turn together, transmitting power between
two independent physical decks. Outputs accept any valid arrangement with the exact signed speed.
This is a kinematic transmission solver, not a torque/friction simulation.

A workshop earns up to 1000 points, minus 35 per extra gear-cycle press and 190 per hint (minimum 100).
Undo restores the last arrangement without refunding moves. Separate solo/CO-OP high-score tables.

The game draws gears procedurally from angular phase using the shared `Core.Display.LitCanvas`: metal
bevels, cutout spokes, moving specular highlights, two-plane material colors, dynamic motor/receiver
lights, emissive sparks, bloom, tone mapping and dither. The first small layouts are zoomed to fill the
64px bench. Machine wheels animate with their solved speed, while piston cranks and dynamo poles
make powered outputs recognizable. A final frame budget caps mean maximum-channel brightness at
44/255, matching Laser Lab's cabinet constraint.

## Run the tests

```sh
dotnet run --project tests/GearWorksSim
GEARWORKS_SNAP=/tmp/gears dotnet run --project tests/GearWorksSim
GEARWORKS_SNAP=/tmp/gears GEARWORKS_ANIM=1 dotnet run --project tests/GearWorksSim
dotnet run --project tests/MenuSim
```

The headless simulator checks authored and alternative solutions, minimum edit hints, reachability
of every shaft, odd-loop/overlap jamming, compound ratios, both controllers, the full campaign in
both modes, and pixel brightness. Snapshots are actual native panel frames.
