# Starfall

Original pseudo-3D space combat for the PiGames 64×64 cabinet. Select **Starfall** under Shooters.

- Joystick: steer left/right/up/down while cruising forward.
- Hold red to fire pulse guns; tap green to launch missiles at acquired locks.
- Tap blue to barrel roll and shake guided shots; rock collisions still count.
- Yellow: normal cabinet pause.
- Fly through glowing supply craft for ammunition. Dodge large asteroids; shoot debris.
- Clear four sectors, each ending in a capital ship with a periodically exposed core.
- Green continues from the sector checkpoint after loss; red ends. Continued scores are separate.

## Renderer

References the existing Sunstrike project and uses its actual `Scene` HDR buffer, `Light`,
`LightAt`, glow primitives, `Post` bloom/tone mapping/dither and `Canvas`. The space world
pass, opaque nearest-depth writes, procedural rock normals, spacecraft and HUD are original.
No changes are needed in Sunstrike.

## Verify

```sh
dotnet build Starfall/Starfall.csproj
dotnet run --project tests/StarfallSim
# Optionally export native 64×64 PPM frames from the real renderer:
dotnet run --project tests/StarfallSim -- /tmp/starfall-frames
```

Simulation is seeded and fixed at 60 Hz. Hardware playtesting and tuning of difficulty,
frame rate and LED brightness are still required. The sector bosses share a core-shield
mechanic with increasing attacks; distinct multi-stage boss geometry and co-op/endless
variants are future improvements.
