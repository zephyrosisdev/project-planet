# Plan: parametric ships, exotic drives and curved space

Status, 28 December 2026: all seven phases are in the project. Phase 6 missed one target: about half the generated ships are over the triangle budget. Builds on [SHIP_GRID.md](SHIP_GRID.md) and
[ART_BIBLE.md](ArtDirection/ART_BIBLE.md).

## The idea in one paragraph

Two systems carry everything. **The forge** turns a short recipe (part, dimensions, seed) into detailed
geometry: hull, bolts, pipes, instruments, drives. **The spacetime field** is one list of things that bend
space (black holes, wormhole mouths, warp bubbles, folds), read by flight physics and by one lensing
renderer. Drives are where they meet: a drive is a forged ship part that, when powered, adds an entry to
the field. The 3 m grid, the blueprint and the conduit rules stay as they are, so everything
remains modular and player-buildable.

## Rules that keep it modular

1. **A ship is only ever a blueprint.** The random generator places parts through `ShipGrid.Place`, as a
   player will. Any generated ship can be edited, and any player ship can be used as a starting point.
2. **Occupancy is whole cells.** Parameters may stretch a part to more cells or change its shape inside
   them, never give it a fractional size. The server needs only the recipe, never the mesh.
3. **Joints own the shape.** Where two hull parts meet, the shared face stores one profile (size, shape,
   edge) and both parts loft to it. That is what makes seams line up between any two parts.
4. **Detail has a cause.** Bolts come from flange size, pipes run from a real tank to a real engine, vents
   sit where there is heat, instruments show live values. No random greebles.
5. **Same recipe, same ship.** Seeds drive appearance. Collision, mass, power and thrust come from integer
   parameters, so tiny float differences between machines are only cosmetic.

## What exists and what has to change

| Today | Limit | Change |
| --- | --- | --- |
| About 40 parts modelled in Blender, stored as one 75 MB file | Every size or style variant adds megabytes | Generate at run time in C#; Blender only for hero pieces |
| `ShipPart` has cell, turn, mirror | No dimensions or style | Blueprint version 2 adds whole-number parameters and a seed; absent means today's part |
| Every bolt and pipe is merged into the ship mesh: 585,274 triangles close up | More detail means more triangles everywhere | Fasteners and repeated fittings drawn as GPU instances that fade with distance |
| Whole ship meshed on the main thread: about 0.3 s in the editor | A visible hitch per edit or arrival | Build changed chunks on worker threads |
| K gives warp to any ship with engine power | Drives do not matter | Warp comes from a fitted, powered drive |
| One black hole: 1 km wide, very heavy, excluded from navigation | See below | Keep it as the galaxy's anchor; add visitable ones |
| Sky stars are moved one by one by the warp effect | Cannot show a ring or a second image | Capture the sky to a cube map near a lens and trace rays into it |

## Part A: the forge

**Kernel.** Port the helpers that already work in `build_grid.py` (loft, clad, shell, layer, trench, pipe,
grille, gauge, readout) to plain C#, then add: revolve (nozzles, tanks, coils), sweep along a path (pipes,
cables, ducts), bolt circles and bolt rows, panel splitting by size, and cutting a trench or hatch into
a panel. Each has close and distant output.

**Parametric parts.** For example an engine takes: cells wide and long, chamber count, nozzle expansion,
cooling style, wear seed. A hull loft takes a profile at each end from its joints. A cockpit takes width,
glazing style and a list of instruments; panels are laid out by the priority of what the ship has
fitted, so a fold drive brings its own console.

**Services.** Pipes become a layer like conduits: propellant and coolant runs routed through free cells
between tanks, drives and radiators. They start as visible plumbing. Making them functional (cut the
pipe, lose the engine) is a later choice.

**Ship generator.** A brief goes in: role, size, crew, drive type, style, seed. Then:

1. Lay out the spine and rooms from the role.
2. Place drives and tanks so thrust passes through the centre of mass.
3. Route conduits and pipes.
4. Loft the hull over it, with wings, fins and booms from the style.
5. Add sensors, gear, lights, instruments and livery.
6. Check it: `ShipGrid.Problems` is empty, every room can be walked to, the pilot can see out, it is inside the
   triangle budget. If not, repair or try the next seed.

Styles come from the art bible plus rules per design family (industrial, aerospace, military,
explorer, exotic). The livery and amber instruments are common to all, so they look like one world.

## Part B: drives

| Drive | How it plays | Look | Needs |
| --- | --- | --- | --- |
| Chemical rocket | High thrust anywhere, heavy fuel use | Regenerative bells, turbopumps, gimbals, shock diamonds | Propellant |
| Ion | Weak but very efficient, vacuum only | Gridded discs, neutralisers, thin blue beam | Much power |
| Fusion torch | Sustained thrust between the two | Magnetic nozzle cage, coil stacks, long plume | Reactor, radiators |
| Distortion ring | Today's warp: continuous, spools up, blocked near mass | Coil ring segments round the hull; light bends at the bubble wall | Rings that enclose the ship, capacitors |
| Fold core | Jump between two far points: long charge, cooldown, hazards when damaged | A caged singularity in counter-rotating rings, in its own chamber with a gantry | 3 x 3 x 3 cells, very high power |

The fold core is an original design. It takes the idea of a drive that folds space and feels
dangerous, not the prop, set or story of any film.

The ring rule is good building play: more or bigger segments make a bigger bubble, and a ship that sticks out
of its bubble cannot engage. The starter ship is refitted with a distortion ring so nobody loses warp.
Autopilot hops use the same check.

## Part C: the spacetime field

One entry has a kind, position, radius, strength, axis and, for wormholes, a partner. The server owns the list.

**Black hole gravity.** Add the Paczynski-Wiita form, `a = mu / (r - Rs)^2`, inside the existing
`GalaxyModel.Acceleration`. It costs nothing extra and gives the real signature: no stable orbit inside 3 Rs.

**The current hole cannot be the one you visit.** Its pull beats the ship's 160 m/s2 boost inside 250,000 km,
where a 1 km hole is far smaller than a pixel. Its mass cannot be reduced either: it holds
every star system in orbit. So add separate holes, tuned for play:

| Distance from a 30 km hole, mu 4e12 | Gravity | Orbit | Dark disc fills | Stretch across a 40 m ship |
| --- | --- | --- | --- | --- |
| 20 Rs, 600 km | 12 m/s2 | 23 min | 15 degrees | none |
| 10 Rs, 300 km | 55 m/s2 | 8 min | 29 degrees | none |
| 6.3 Rs, 188 km | 160 m/s2: engines only just hold | 3.5 min | 45 degrees | 0.1 m/s2 |
| 3 Rs, 90 km | 1,110 m/s2: last stable orbit | 57 s | 82 degrees | 1.5 m/s2 |
| 1.3 Rs, 39 km | 49,000 m/s2 | none | 127 degrees | 440 m/s2: breaks up |

Gravity, orbit and tide come from the formula; the disc angle is an approximation. A test
integration at the game's 50 ms step held circular orbits steady at 3.2, 4, 6 and 10 Rs, and at 2.8 Rs the orbit drifted
off, as it should. Sizes scale with the world preset. New holes are appended after
existing bodies with their own seed, so saved worlds keep their planets and ids. Warp exclusion must
move from 3 to about 10 radii, or autopilot would drop ships where engines cannot save them.

**Time dilation.** All players share one server clock, so time cannot really slow for one ship. The instruments
show the local rate. Real slowing could be offered in offline play later.

**Lensing.** One full-screen pass, only while a lens is big enough on screen. It bends each ray using a small
precomputed table and looks up the captured sky, giving the dark disc, light ring and doubled stars. The accretion
disc is traced in the same pass, brighter on its approaching side. First version limit: planets and ships
behind a hole are not bent unless they are in the captured sky.

**Wormholes.** The same pass with two skies: the mouth is a sphere showing the far side. Crossing hands the ship,
crew and cargo to the partner's frame on the server, keeping speed relative to the mouth. Fixed pairs are
charted like any other body; a fold core opens a short-lived pair of its own.

**Warp bubble.** A thin shell lens that compresses the sky ahead and stretches it behind, replacing the
present star trick while keeping its look at a distance.

## Order of work

Status, 28 December 2026: phase 5 is in the project. Damaged fold cores are hazardous but never lose the ship. The core's rings are static and its mouth shows only to the ship's owner. Phase 4 is in the project. A warp bubble still adds light without bending the sky, and planets and
ships behind a hole are not bent. Holes are galaxy bodies; the shared list of space-bending entries waits for wormholes, its
second user. Phase 3 is in the project, except the bubble's lens and ion and rocket drives have no vacuum or fuel rules. Rules are in SHIP_GRID.md. Phase 2 is in the project. Every ship part is forged and the 75 MB file is gone. Fasteners are
merged rather than instanced, because the ship came in under budget with them. Phase 1 is in the project, except that the heavy engine costs more triangles than the old one
(42,840 against 26,304). Phase 0 is partly done: landed daylight frame times are in `SHIP_GRID.md`; heavy cloud, server
rate and ship record size are still to measure.

| Phase | You get | Done when |
| --- | --- | --- |
| 0. Measure | Real frame times | A standalone build reports median and p95 at 1440p: cockpit, outside, heavy cloud. The server rate and ship record size are recorded |
| 1. Forge and engines | Visibly better rockets, then ion and fusion drives, with real bolts and pipes | Engines come from recipes, match or beat the present art side by side, and cost fewer merged triangles |
| 2. Forge the ship | Hull with matching joints, then rooms and cockpits; better surfaces and lighting throughout | The starter ship is fully forged, old saves load, the 75 MB file is gone |
| 3. Drives matter | Distortion ring, charge, bubble rule, drive consoles | Warp needs a drive on server and offline; autopilot tests pass |
| 4. Black hole | A hole to visit, orbit and fall into | Orbit tests pass, lensing is inside its time budget |
| 5. Wormholes and fold core | Travel through both | A two-player crossing keeps ship, crew, cargo and speed |
| 6. Random ships | Seeded ships by role, size and style | 1,000 seeds per role pass every check; a sheet of samples is good enough to show |
| 7. In-game designer | Players edit the same recipes by hand | A generated ship can be opened, changed, saved and flown |

Phases 4 and 5 do not depend on phase 2, so they can move earlier. Phase 6 needs 1, 2 and 3.

## Budgets and risks

- **Frame time is the main risk.** The target is 16.7 ms on an RTX 3070. The cloud pass alone measured 9 to 11 ms in a
  test render, and the ship has never been measured. Phase 0 comes first for that reason. The lensing
  pass gets 2 ms as a starting limit, and clouds are off when a hole fills the view.
- **Close-up ship:** aim for 300,000 merged triangles or fewer, with fasteners instanced on top.
- **Random ships can look random.** Joint profiles, cause-driven detail and a strict check are the defence, but
  taste still needs your eye: phase 6 includes your review of sample sheets.
- **Replacing the art pipeline.** Parts move across one family at a time, old and new side by side, so the
  ship always works.
- **100 players** remains unvalidated. Recipes keep ship records small; generation cost on clients still has to be measured.

## Decisions for the owner

1. Should warp need a fitted drive? Planned: yes, with the starter ship refitted.
2. Should the fold core be dangerous when damaged or misused? Planned: yes, hazards but no instant ship loss.
3. Should pipes be functional? Planned: visible first, decide after phase 2.
