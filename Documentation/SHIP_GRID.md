# Ship grid: free-form modular construction

Player-built ships on a 3 m grid, after the concept sheet of 26 December. No part of the hull
is fixed. The player's ship is the `explorer` design on this grid (content `survival-80`).

## Pieces

| File | Role |
| --- | --- |
| `Runtime/Industrial/IndustrialShipGrid.cs` | Catalogue, placement, orientations, mirroring, power. Pure C# |
| `Runtime/Industrial/IndustrialShipDesigns.cs` | Five demonstration designs built through the same rules |
| `Runtime/Planetary/Player/ShipGridMesh.cs` | Design to meshes, one set per 8-cell chunk, two detail levels |
| `Runtime/Planetary/Player/ShipGridReview.cs` | Renders into `TestResults/ShipGrid`; menu `Massive Army/Ship grid` |
| `Runtime/Industrial/IndustrialShipDeck.cs` | Walking collision, hatch, ramp, seats and berths |
| `Runtime/Planetary/Player/PlanetGridShip.cs` | The flyable ship: mesh, hatch, ramp, lights, screens |
| `Runtime/Planetary/Player/ShipGridFlightReview.cs` | `PlanetSpacecraft.ReviewGridShip`: walk test and renders |
| `Runtime/Planetary/Player/ShipForge.cs` | Geometry kernel for parts made at run time, and the mesh cache |
| `Runtime/Planetary/Player/ShipForgeDrives.cs` | Rocket, ion and fusion drive recipes |
| `Runtime/Planetary/Player/ShipForgeReview.cs` | Checks and renders forged drives into `TestResults/ShipForge` |
| `Runtime/Planetary/Player/ShipFrameProbe.cs` | Standalone frame-time measurement |
| `Runtime/Planetary/Player/ShipForgeSheet.cs` | Solids to triangles: winding, smoothing, chamfers, occlusion, lamp spill |
| `Runtime/Planetary/Player/ShipForgeRooms.cs` | Rooms, doorways, cockpit, conduits, navigation table |
| `Runtime/Planetary/Player/ShipForgeHull.cs` | Hull shapes and exterior equipment |
| `Runtime/Planetary/Player/ShipForgeJoints.cs` | How neighbouring hull parts meet |
| `ArtSource/ModularShip/Grid/build_grid.py` | Retired Blender kit the parts were ported from. Reference only |
| `Runtime/Industrial/IndustrialShipGenerator.cs` | Seeded ships from a brief: role, size, style, seed |
| `Runtime/Industrial/IndustrialShipDesigner.cs` | Design codes, the review that says whether a ship may fly, and the editing board. Pure C# |
| `Runtime/Planetary/Player/ShipDesignerScreen.cs`, `ShipDesignerView.cs` | The F6 screen and its 3D view |
| `Runtime/Networking/SurvivalShipDesigner.cs` | The designer online: request, server checks, reply |
| `Tools/MultiplayerChecks/ShipGridChecks.cs` | Offline rule tests |

Detail switching takes the ship's size from its meshes (`SizeDetail`), never from `LODGroup.RecalculateBounds`. That call measures in world
coordinates, and a client joining in deep space builds the ship far from the origin: the centre came out 32 km off, so people aboard saw the
distant model, with no seat or screens. `ReviewGridShip` checks this out to 7e11 m.

## Rules

- A cell holds one solid part. A conduit or switch is a separate layer that may share a room,
  a hull piece or empty space, but not glass (`canopy`, `panorama`) or machinery. Switches stay in rooms, trusses or
  the open, where a hand can reach them. Conduits inside closed hull only show in the wiring view.
- Parts take any of 24 orientations and may be mirrored.
- A room face shows outer cladding when exposed, a plain wall when covered, a doorway next to a
  different room, and nothing next to the same room. Decks separate rooms vertically except
  between lift shafts.
- A cockpit with a glazed nose ahead of it is open to it.

## Power conduits

Conduits join their six neighbours. A source feeds everything its network touches; a device
needs a conduit on one of its ports (or inside its room). A switch breaks the run. When supply
is short, devices are shed by priority: drives are kept, then gear, weapons and shields,
avionics last. Live conduits glow. There is no signal logic, delay or distance loss.

## The designer

F6 opens it on foot or aboard, offline and online. It edits a copy: the ship changes only when its owner presses
**Fly this ship**, with the ship landed, empty and everyone clear of the old and new outlines.

- **Design code.** One line of text (`SHIP1:` and a compressed list of parts) is the save file, the clipboard, the
  journal entry and the network message. At most 1,000 parts and 12,000 characters. It is untrusted: the reader
  limits what it unpacks and refuses any part that does not fit. A journal entry this version cannot read leaves the
  ship as it was, so a save always loads.
- **`ShipDesignReview`** sorts findings into *stops* (no cockpit, no hatch, blocked ramp, loose parts, unreachable
  cockpit, no forward thrust and so on) and *notes* (weak engines, no table, off-centre weight). The screen shows
  both. The server runs the same review and only looks at the stops.
- **Server rules.** Action `ship-refit` carries a code and only ever changes the sender's ship, once every three
  seconds. Another ship, a building, a vehicle, a person or a machine in the way refuses it.
- **Free.** Parts cost no materials yet.
- **Editing.** Symmetry mirrors placing, removing and switching across x = 0. Fittings turn their mount to the surface
  pointed at until the player turns them. Finishing moves the design along its length onto its balance point.
- **Auto-wire** (W, or the button by Conduits). `ShipWiring.Plan` puts every device on one network by the cheapest route:
  through rooms, framing and hull pieces first, outside if it must, never behind the hatch. It keeps what is there, moves no parts,
  is one undo step, does not bypass open switches, and says what it could not reach or how many reactors are missing.
- **Cinematic view** (F5 in the pilot seat). `ShipCinema` cuts between nine cameras placed from the ship's own size;
  arrow keys change shot. It replaces only the eye in `PresentCamera` and `ApplyNetworkShipView`, so controls and the
  server are untouched. Cameras stay above ground, skip blocked angles, and hide the instruments until a menu opens.
- **Files.** `ShipDesigns/*.ship` under the persistent data path. Closing keeps unsaved work as "Unsaved draft".
- **Review.** `ShipDesignerReview.Run` works the real screen with pointer events and saves pictures to
  `TestResults/ShipDesigner`.

An edit rebuilds the whole picture (a median of 29 to 65 ms for the 119-part starting ship in the editor, over four runs), so large ships
pause briefly on each change. Rebuilding only the chunks around the edit is the fix if that gets in the way.

## Flying

`ShipAssembly.blueprint` with parts makes a ship a grid ship. `Refit()` gives a ship the
explorer design on server load, when its owner connects and in offline play, and replaces an
older stock design (`ShipDesigns.StockVersion`). The old modules
and wires stay in the save: clearing the blueprint restores the socketed ship.

- Cells are centred at `y = -3.5 + 3 * cell.y`; the deck floor is at -4.75.
- Airlock: the rear hatch and ramp open into the `hatch` room, and an inner door at its
  forward face seals it from the ship. With the outer hatch open only that room loses pressure.
- Vehicle bay: `garage` rooms under the deck, 6.3 x 2.75 x 11.8 m of vehicle space beside the
  stair ramp. A quad or jeep fits. A bay door closes the front; vehicles and walkers pass when
  it is open, and on a server takeoff shuts it.
- Navigation room: `navroom` cells around the corridor hold the holographic table in their
  middle. A ship without one keeps the table on its bridge. The map camera is pulled in under
  the deck ceiling.
- Stairs: two `stairs` rooms on the port side hold a ramp from the bay up to the deck, with a
  stair door at its head. The bay and stairs are one pressure space: with the bay door open and
  the stair door shut, the cabin still holds pressure.
- Doors are listed in `ShipAccess.doors` (rear hatch, inner airlock, bay door, stair door);
  `ShipDeck.Pressurized` holds the pressure rule for server and client.
- Server vehicles driven into a landed ship's bay move into the ship's frame and are carried;
  driving out returns them to the ground. Offline play parks them as the old hangar did.
- Thrust scales from the grid's powered drives; mass comes from the parts.
- Furniture and wall collision is in `IndustrialShipDeck.cs` and must be kept in step with
  `ShipForgeRooms.cs`. Corner piers are art only: they stand where a walker's radius already keeps the camera out.

## Lights and instruments

- **T** (pilot seat) switches the floodlights: a roof long beam, two landing beams, side floods,
  a belly flood and a ramp flood, all shadowless spots placed from the ship's bounds
  (`ShipExternalLights.cs`). The state is `SurvivalShipState.lightsOn`, content version survival-51.
- `ShipInstruments.cs` draws the grid ship's displays into one mesh, up to 12 times a second for the
  piloted ship. The radar sweeps a few terrain samples per refresh. Frame-time cost is unmeasured.
- `PlanetLighting.Night` drives the cabin's night mode.

## Pilot view

- Hold **left Alt** to look around from the seat; releasing it eases the view forward again (`CockpitLook`).
- Attitude and air data are a separate mesh redrawn every frame and eased between simulation steps.
  The other displays refresh about five times a second.
- Orbit and approach displays on either side of the seat replace the grid ship's screen overlay. The reticle,
  prograde marker and body labels stay on screen because they track the view.
- Trajectory gates are recalculated around the ship from double positions every frame.

## Warp: the distortion ring

Held warp will not start with a planet, moon or star within 5,000 km ahead of the nose (`WarpCourseBlocked`): at 100,000 km/s
it would end in one step and look like a teleport. The server logs each warp, landing and takeoff (`LogShipMove`).

Warp (held K, autopilot jumps, clearance hops and landing jumps) needs a distortion ring. `ShipField`
(`Runtime/Industrial/IndustrialShipField.cs`) holds the rule and `PlanetWarpDrive.cs` applies it. Both run in the shared
flight code, so the server, client prediction and offline play agree. Socketed ships from before the grid warp as they did.

- **Parts:** `coil` is one straight segment along the part's X axis; `coil-corner` is a 2x2 bend that counts as two and
  leaves its inside cell free. Each counted segment draws 2 kW. Coils that touch share power, so one conduit feeds a ring.
- **Bubble:** 3 m of radius per powered segment, centred on the powered coils. Every cell of the ship must be inside.
  The ring does not have to be closed. A ring that cannot work is listed by `ShipGrid.Problems()`.
- **Charge:** `warpCharge` in the simulation snapshot. It fills from spare power (12 kW seconds per segment, never faster
  than 3 s), is spent when warp starts, and refills after. Batteries raise the spare power. Losing the ring ends held warp;
  an autopilot jump already under way completes.
- **Without a working ring:** courses are flown conventionally, or refused with the reason if that would take over two hours.
- **Showing it:** the starboard station is the drive console (hull plan in its bubble, charge, drives by capability), the
  pilot has a RING column and a WARP lamp, and the coils glow with charge. `WarpBubble.shader` draws the bubble wall. It adds
  light only; it does not bend the sky behind it.
- **Tests:** `ShipGridChecks.cs` (rule), `PlanetNavigationValidation.RunRingBatch` (courses, landings, charge, failures).

The starting ship has 11 segments round its engines, open below for the ramp: bubble 33 m, ship 32.1 m, 48 kW spare. The
other demonstration designs have no ring.

## Black holes

`BlackHole.cs` holds the rules, `PlanetGravityWell.cs` what happens to a ship, `SurvivalBlackHoles.cs` the server side.

- **Where:** one in the home system (on the chart from the start) and one in about one in eight others (found by survey). They are
  appended after every older body with their own seed, so saved worlds keep their planets and ids.
- **Size:** horizon radius (Rs) 200 km and mu 1.78e14, times the world size and its square: 40,000 km across at 100x, wider than any
  planet or star. Until `survival-73` it was 30 km. Accelerations at a given number of radii are unchanged; orbit times grow
  with the square root of the size. Gravity is `mu / (r - Rs)^2`: no stable circular orbit inside 3 Rs.
- **Reality:** Rs = 2GM / c2, so width grows in step with mass. At 100x this hole would weigh about 6,800 Suns, which is what the
  navigation table shows (`SolarMasses`). Its pull in the game is about 500,000 times weaker, or nothing could orbit it and leave.
  The last stable orbit, the shadow, the bent light and the clock reading follow the real rules for a hole that does not spin.
- **Reach:** the pull fades out between 80 and 160 Rs (`Reach`), short of the planets. They ride fixed paths and do not feel it, so ships
  orbiting them would otherwise be dragged away.
- **Limits:** no warp inside 10 Rs, and held warp stops there. Autopilot parks at 11 Rs and refuses courses inside 4 Rs. Assist lets go
  where the pull beats it (about 8.5 Rs for the starting ship); engines can just hold the ship at about 6 Rs.
- **Falling in:** off the safe path (below), a ship is lost at 1.05 Rs, or where tides across 60 m pass 400 m/s2 if that is further out. Connected crew aboard die;
  the ship, cargo and dropped inventories are set down near the owner's spawn point, or left hovering if no level ground is found.
  Survivors who had logged off aboard are spared. Swimmers feel the pull and die at the horizon.
- **Orbits:** bodies ride fixed paths, so a ship within 60 Rs is given the hole's own mismatch with gravity. Without it, a 10 Rs orbit
  wandered by 10%.
- **Showing it:** `BlackHoleLens.cs` and `BlackHoleLens.shader`. Each pixel integrates its photon orbit back to a 1536-pixel cube map of the
  sky, refreshed one face a frame, and meets the gas disc (3 to 8 Rs) on the way. The cube uses about 60 MB while a hole's shadow is
  bigger than a pixel. Planets, ships and terrain are not bent, and the disc lights nothing. Within 60 Rs the terrain scope becomes a
  hole scope: red ring last stable orbit, dashed ring engine limit, pale ring warp limit, plus clock rate. Clocks are not really slowed.
- **Cost:** RTX 3070, 2560x1440, sky alone in an editor test render, 28 December 2026: lens 0.2 to 0.8 ms from 1,000 to 3.2 Rs, plus about
  0.1 to 0.3 ms for the sky capture. Not yet measured in the game.
- **Tests:** `PlanetNavigationValidation.RunBlackHoleBatch` (three laps at 3.2, 4, 6 and 10 Rs, a fall from 2.8, assist, warp limit and an
  autopilot visit, at 1x and 100x) and `CheckBlackHoleRecovery` in `SurvivalRegionChecks.cs`.

## Through a black hole, and white holes

Every visitable black hole has a white hole in another system (`GalaxyModel.WhiteNodes`, appended after the mouths, `passage` on both).
Rules are in `BlackHole`/`WhiteHole`, flight in `PlanetHolePassage.cs`.

- **Why it works:** in the mathematics of a spinning hole the singularity is a ring, and a path down the axis misses it. Nothing suggests real
  holes can be crossed: the inside is thought to be unstable, and no white hole has been seen.
- **Safe path:** within 20 degrees of the spin axis, over either pole, square to the gas disc. It needs a powered fold core that is not
  locked, and closes any wormhole that core was holding. Anyone else, and any other way in, is lost as before.
- **Flying it:** a fold to a black hole comes out over the nearer pole. Warp holds along the path down to 2 Rs (10 Rs elsewhere), then the ship
  falls for about 75 s at 100x. The hole scope is seen side on with the axis upright and shows the path as two cones, with degrees
  off axis. Hoops mark it through the window: green on the path, amber off it.
- **The trip:** `ShipHolePassage` in the ship snapshot, 6 s inside and 16 s being thrown out to 12 radii. The ship moves between the two holes half way
  through the dark, counted in `passages`. Controls are off throughout; the ship ends at rest under assist. Everyone aboard charts the white hole.
- **White holes:** as wide as their black hole. They push at 20 m/s2 at the edge, fading out by 12 radii, and a ship cannot get inside 1.05.
  No warp within 4 radii. Suited survivors die at the edge. They do not light ships or planets.
- **Showing it:** `BlackHoleLens` draws a white hole with the black hole's bending, a bright face and no gas, and the inside as its last pass.
- **Tests:** `CheckHolePassage` in `PlanetNavigationValidation` (both poles, both scales, replayed prediction, every way to fail) and in
  `SurvivalRegionChecks` (server, crew aboard).

### Which universe a survivor is in

`Worldline` (`IndustrialWorldline.cs`) keeps one letter per black hole crossed, on each `SurvivalPlayerRecord.worldline` and on
`IndustrialWorld.worldline` offline. It is an address only: everyone still shares one galaxy. Everyone starts at `U-0`.

| Entered | Over the north pole | Over the south pole |
| --- | --- | --- |
| Within 7 degrees of the axis (through the ring) | Antiverse `A-n` | Parallel antiverse `PA-n` |
| 7 to 20 degrees (past the ring) | Universe `U-n` | Parallel universe `P-n` |

`n` counts crossings. Wormholes, folds and death leave it alone. Everyone aboard gets the step when they chart the white hole.
Other players receive the short code in `SurvivalPlayerProxy.universe`; it shows on name tags (within 60 m) and invite buttons.
The port console's **Spacetime map** (`ShipSpacetimeMap.cs`) draws the chain as a Penrose diagram with the traveller's path,
and the hole scope shows `LEADS TO` while on the safe path.

## Wormholes

`GalaxyModel.MouthNodes` lists the mouths, added after every older body so existing planets keep their ids. Home has one;
an eighth as many further pairs as there are systems follow. Partners are always in different systems. A mouth has a
radius of 400 m times the world\'s size multiplier, with 1 m/s² of pull at its surface.

- **Crossing** (`Wormhole.Cross`) happens inside shared ship flight, so server, prediction and offline agree. Speed relative
  to the mouth is kept. The ship comes out rolled half a turn about the line through the middle, which is what makes the view
  before and after match. Everything aboard stays in the ship's frame. Nobody crosses while landed, docked or landing.
- `passages` on the ship counts crossings. When it changes, skip path sweeps and presentation blending: no path joins the ends.
- Held warp ends 3 radii out. Autopilot leaves warp at 4, flies through and lets assist stop the ship beyond.
- Everyone aboard charts the far mouth. A suited survivor can cross alone.
- `BlackHoleLens` draws a mouth from two captured skies, one from the partner's position. It shows stars and nebula only.
- **A black hole and a mouth together:** each has its own slot in `BlackHoleLens` (`Hole`, `Mouth`), so an open fold no longer turns the hole
  back into its icon. Light is traced past the nearer one and then the other, and the largest hole at the far end is traced through the
  mouth. Only the largest of each kind is drawn this way; any others in view keep their icons.

## The fold core

A 3 x 3 x 3 drive (`fold-core`) that opens a wormhole of its own. Rules are in `ShipFold`, flight in `PlanetWormholeFlight.cs`.
Choose a charted or located body at the navigation table and press Fold here.

| Rule | Value |
| --- | --- |
| Standing demand | 20 kW |
| Charge | 9,000 kW seconds from spare power, 45 s at best, about 132 s on the explorer |
| Cooldown | 90 s |
| Strain | +30% per fold, up to +35% if power fails part way, sheds fully in 15 minutes |
| Damaged | from 55% strain |
| Locked | from 95% strain |

It takes spare power before the distortion ring does. It opens only in free flight, clear of planets' warp boundaries, with the autopilot
off; a full charge waits until then. It ends in a held orbit. A damaged core still arrives above the safe boundary but farther
out, loses engines and thrusters for 12 s, empties the ring and costs those aboard up to 35 health, never below 10. The ship is never lost.

`PlanetNavigationValidation.RunWormholeBatch` checks all of this at both world scales; the two-player crossing is in `SurvivalRegionChecks`.
At 1440p on an RTX 3070 a mouth cost 0.2 to 1.2 ms and its two sky captures 0.2 to 0.3 ms, in an editor render of the sky alone.

The cage is separate meshes (`ShipFoldCage.cs`), each ring hung in the one outside it. It idles at 16 degrees a second with power,
speeds up with charge and spins fastest with a mouth open. Nothing turning may reach past `ShipForgeDrives.FoldReach`.

## Lift jets

`lift` (260 kN, 2 kW) and `lift-heavy` (1.3 MN, 6 kW, 2x1x2) push straight up and only when climbing; the autopilot's courses
ignore them. The designer's **Fit lift jets** (L) adds a balanced set and wires it. The starting ship has four. Saves older than
version 19 have them fitted once on load (`ShipLift.Upgrade`), adding parts and moving none.

## Generated ships

`ShipGenerator.Create(new ShipBrief(role, size, style, seed))` returns an ordinary `ShipBlueprint`, placed through
`ShipGrid.Place` like any other. The same brief gives the same ship until `ShipGenerator.Version` changes. Its `stock`
is `ShipBlueprint.Custom`, so `Refit` never replaces it with the starting design.

- Roles: fighter, scout, explorer, freighter, warship. Sizes: small, medium, large. Styles: aerospace, industrial,
  military, frontier, exotic. Crew follows size; drives follow role, size and style. Neither is a separate input.
- `Plan.Build` lays out deck, bow, vehicle bay, drives, jets, gear, flanks, roof, belly, ring, fittings and conduits.
  A layout that breaks a rule is dropped and the next one tried, up to 60.
- `ShipGenerator.Faults` is the full test: construction rules, power, airlock, navigation table, every main deck room
  reachable on foot, a clear view ahead, thrust in line with the centre of mass, and size.
- Only explorers always get a distortion ring. The others may not be able to warp.

To fly one, use the in-game console (`` ` ``). Offline it is always available; on a server only `adminPlayerIds` may use it.

    ship random [role] [size] [style] [seed]
    ship starter

Words go in any order and missing ones are chosen at random. The reply names the full brief so it can be repeated. The
ship must be landed and undocked with nobody aboard, no vehicles, machinery, respawn points or loose items in it, and
everyone clear of it. `ship starter` restores the starting design. The journal records the brief, not the parts, and a
server saves the world straight after; a brief a later version cannot build leaves the ship unchanged on replay.

**Massive Army > Ship grid > Render random ships** draws 25 into `TestResults/RandomShips`.

Known limits, from seed 7 of that sheet and 1,000 seeds per role:

- 13 of the 25 ships are over the 300,000 triangle budget. The largest has 581,000. Triangles are not part of `Faults`.
- Small ships repeat. Of 200 seeds, 121 small fighters and 116 small scouts were different; medium and large ships of
  the other roles almost never repeat.
- Upper decks are hull only, as on every grid ship.

## Forged drives

`engine`, `engine-heavy`, `ion` and `fusion` are generated, not modelled. A recipe is the part id, a chamber
count, one of four finishes taken from the part id number, and a detail level. Equal recipes give the same mesh.

| Part | Cells | Thrust | Power | Mass | Chamber counts (usual first) |
| --- | --- | --- | --- | --- | --- |
| Main engine | 1x1x2 | 420 kN | 60 | 5 t | 1, 2, 3 |
| Heavy engine | 2x2x3 | 2,100 kN | 200 | 22 t | 4, 1, 3, 5 |
| Ion drive | 1x1x1 | 70 kN | 45 | 0.9 t | 4, 1, 7 grids |
| Fusion torch | 2x2x4 | 3,600 kN | 260 | 34 t | 6, 5, 7 field rings |

- `ShipPart.chambers` is the only saved parameter. Zero means the usual count and is left out of XML saves,
  so older blueprints load unchanged. It changes looks only.
- A fusion torch needs more than one reactor (240). `ShipGrid.Problems` reports a shortage.
- There is no propellant, and an ion drive also works in air. Fuel and vacuum rules for drives are not written yet.

To add a drive: add its spec with `chambers` in `IndustrialShipGrid.cs`, a case in `ShipForgeDrives.Make`, and its
id in `ShipForgeReview.Run`, which fails if the mesh leaves its cells.

## Measuring frame time

Build with `-executeMethod MassiveArmy.EditorTools.SurvivalBuild.ShipFrameProbeClient`, then run
`TestResults/ShipPerformance/Client/ShipFrameProbe.exe -ship-frame-probe <folder> -screen-width 2560
-screen-height 1440 -screen-fullscreen 1`. It uses a new save slot each time.

28 December 2026, RTX 3070, 2560x1440, offline, landed, daylight, light cloud. Frame time in ms, median / p95:

| Scene | Forged ship (261,480 triangles) | Modelled ship, forged engines (584,250) | Forged ship, clouds off |
| --- | --- | --- | --- |
| Cabin | 14.6 / 15.6 | 13.4 / 14.4 | 14.0 / 15.3 |
| Pilot seat | 10.7 / 11.9 | 10.6 / 11.6 | 7.4 / 8.3 |
| Outside, 28 m | 15.6 / 16.7 | 15.5 / 16.3 | 12.7 / 13.6 |
| Outside, 108 m | 17.5 / 18.5 | 17.4 / 18.2 | 14.0 / 15.0 |
| Behind the engines | 13.2 / 14.4 | 13.0 / 13.9 | 10.3 / 11.2 |
| Open sky | 7.5 / 8.5 | 7.5 / 8.5 | 2.2 / 2.7 |

Halving the triangles bought no frame time: the cost is per pixel. One run each; the cabin varied by up to 1.5 ms between
earlier runs of the same ship, so its 1.1 ms rise is only partly established.

The GPU is the limit throughout; the main thread takes about 2 ms. At 108 m the 16.7 ms target is missed, and hiding
the ship does not help. Heavy cloud, night, flight, multiplayer, server rate and ship record size are not measured.

## Adding a part

1. Add its entry in `IndustrialShipGrid.cs`.
2. Add a case under the same id in `ShipForgeHull.Shape` or `System`, or in `ShipForgeRooms`, and list the id in
   `Shapes`, `Equipment` or `Names`.
3. If it closes off a cell face, describe its solid in `ShipForgeHull.Fills`, or neighbours keep their cladding.
4. If its edge should meet other hull shapes, give it an outline in `ShipForgeJoints`.
5. Run `ShipForgeReview.Run`. It fails if a part cannot be made, is not repeatable, or has faces turned inward.

## Forged parts

No ship art is loaded from disk: every part is made in C# the first time a ship needs it, on worker threads, and cached
by part, joints and detail level.

- **Joints:** slope, round, corners, bow shoulder, cylinder, nose and taper each state the outline they show on a cell
  face. Where two different outlines share a face, both parts bend to their average over the last 1.5 m, so they
  close exactly. Square parts (armour, rooms) stay stepped against sloped ones. Joints are worked out from the grid while
  meshing and are never saved.
- **Skin:** a covered face keeps its cladding only if the neighbour leaves some of it in view.
- **Vertex colour:** red is the material slot (high four bits) and lamp spill (low four), green is occlusion, blue is a plate
  number (128 and up are cabin fittings; on drive glow it is the fuel), alpha is zero on a chamfer, where paint wears.

## Not done

- Material costs for designs, and wearing or losing parts.
- Reaching the upper deck.
- Play-mode testing of flight, landing and two-player boarding, and of any black hole visit or the offline recovery of a lost ship.
- Stairs, ramps, large doors; only the lift shaft joins decks, and it is visual.
- Triangle budget: the ring station is still about 756,000 triangles at full detail. Chunks need distance switching.
- Play-mode testing of wormholes and folds. Passengers who do not own the ship, and players nearby, do not see a fold mouth.
- Generated ships get no lift jets by themselves (Fit lift jets adds them). Planets and ships beyond a mouth are not drawn through it.
- Server simulation rate is unmeasured. The explorer is about 320,000 triangles, 7% over its 300,000 budget; it was 306,000 with its distortion ring (261,000 when timed above; the ring and bubble are untimed)
  triangles at full detail, and its ship record is several times larger on the network.
- `ShipHullReview` and the play-mode ship validation assume the socketed ship.

## Navigation hologram scale

The hologram's scale must stay even on all three axes (`ShipNavigationStation.GridScale`): planets are spheres, and
clicks are cast through that scale by `OntoTable`. The walk test projects 25 landing sites and picks each one back.

## Pilot's screens

The five front screens stand `PanelLift` (0.16 m) above the original dashboard, which is built to match. The walk test keeps their
top edge 9.5 to 15 degrees below eye level, so they cover the nose and not the glass, and keeps the side screens clear of them.

## Exhaust

`ShipExhaust.cs` and `ShipArt/ShipExhaust.shader` draw every nozzle of a ship as one mesh and one draw: a
12-step ray march per plume, and particles animated on the GPU. Presentation only.

- **Output:** `RecordBurn` notes after each flight step how hard each ship axis is driven. Boost, autopilot burns and
  warp are 100%, normal thrust 65%, idle 8%. Flight assist, the brake and turning fire the jets that push that way.
- **Players:** the six values travel packed in `PlanetShipSimulationSnapshot.burn`, so autopilot and other ships show it.
  It also feeds the THR gauge, which stayed at zero online before.
- **Fuel:** rocket (orange, shock diamonds in air, opens out in vacuum), ion (thin blue beams), fusion (violet, twisting
  strands), attitude jet (short white puff). The last 30% of output adds extra length, brightness and particles.
- **Light:** up to four spots facing astern light the ground; `ShipHull.shader` lights the stern itself from `_Plume`, so
  nothing leaks into cabins.
- **Limits:** 128 nozzles a ship, engines first. No smoke or dust. A ship with no downward thrusters shows nothing
  underneath when it lifts off.
- **Cost:** 1.7 ms astern at 28 m and 2.3 ms inside the plume, starter ship, full output, 2560x1440, RTX 3070. Measured in
  an editor render by stacking 24 copies; not a game frame time.
- **Review:** `-executeMethod MassiveArmy.Planetary.PlanetSpacecraft.ReviewExhaust` writes `TestResults/ShipExhaust`.

## Fitting a warp ring for the player

**Fit warp ring** (E) in the designer runs `ShipRing.Plan`, then auto-wire, as one undo step. It adds the lightest hoops,
four at most, that make the bubble hold the whole ship, on framing from the hull. A hoop keeps out of drive flames, the
ramp and the pilot's view, and is refused if it adds anything to the "Fix before flying" list. It never moves or removes
a part. Auto-wire now also says when a ring is too small.

## Where a fold ends

Folding to a planet, moon or black hole ends in a held orbit round it. Folding to a star ends in a held circular orbit
round the star, or round both stars of a pair, at least four times their separation out and at most half way to the first
planet. While that hold is on, `FlightReference` steers by the star; before `survival-65` it switched to the nearest planet
and dropped the hold at once. A hazardous fold gets the hold too, which trims the orbit when the drives return.

## Upgrading a ship already in the world

Save content 18 (`survival-66`): the first time a server loads an older save, `ShipRing.Upgrade` finishes the ring and
wiring of every custom ship that has coils but cannot warp. It works in flight, because it only adds parts and never
re-centres the design. The change is journaled as an ordinary `ship-design` command. It runs once per save, so a ship
later flown with a deliberately small ring is left alone. Offline worlds use the designer's **Fit warp ring** instead.

## Crossing without a jump

- **One instant.** `presentationLag` (`SurvivalClientPresentation`) sets the galaxy clock back to the moment the ship is drawn
  at. The ship was drawn between two steps but wormholes and stars at the last step, so at orbital speed a mouth jumped to
  and fro by hundreds of metres or more.
- **The throat.** `Wormhole.Depth` turns flat distance into length through an Ellis throat, and `Wormhole.Width` is what the
  lens draws. Positions stay in double precision; only the light path is curved. The view now changes evenly through the middle.
- **The ship, not the eye (`survival-68`).** A ship crosses all at once, when its middle reaches the throat, but the pilot sits
  about 30 m ahead of that. The lens measured from the camera, so the view reached the throat 0.2 s early, stood still, then
  jumped. Aboard, `BlackHoleLens.ToMouth` now measures from the ship. The part of a step left over after crossing is flown on
  the far side instead of being lost.
- **One side's things fade.** `ThroatLight` is 0 in the middle of a throat. It scales starlight, speed streaks and orbit
  guides, which belong to a different star or planet on each side. The pilot's horizon rolls over to the new planet in about 1.6 s.
- **No switch in the lens.** The bent patch grows and shrinks with a soft edge. It used to go full screen in a single frame.
- **Folds.** The mouth stays open behind the ship and closes over `FoldLeaveSeconds`. The lens swaps its two skies on crossing.
- **Loading.** `FarSide` picks the planet beyond a nearby mouth or a charging fold, and the client loads it early and reports
  `region-ready`. `HoldRegion` keeps the ship in its old region for at least 6 s, then until everyone aboard is ready, 20 s at
  most. It never waits close to the ground.
- **Time.** An Ellis throat has no time dilation, and a shared world has one clock. Only black holes show a slowed clock.

Checks: `CheckThroat`, `CheckPilotThroat` and `CheckDelayedCrossing` in `PlanetNavigationValidation`, `CheckCrossingPresentation` in
`SurvivalRegionChecks`. The delayed check replays ship flight from old snapshots; it does not open a real connection.

**For the people aboard (`survival-69`).** Three client faults showed only over a connection:

- Someone on their feet sends where they face. In flight that is now along the deck, not in space: the ship rolls half a
  turn in the throat, and the two ends read a direction in space against different ship rotations.
- For a moment after a crossing the server's news is still from the near side. Replaying it must not move the client's
  clock (`SameJourney`), and the newest step still blends from the far side (`BlendFromPassage`).
- A replay numbers a pilot's last-but-one step so that it blends with the newest. Pilots used to lose the blend on every
  snapshot, which at orbital speed is kilometres.

`SurvivalFoldPresentationChecks` replays whole folds with a server, 200 ms of round trip and the client's own picture:
standing, walking and piloting, to a planet and to a star. It is part of the session checks. Inputs
go through the packet format and `SurvivalInputQueue`: `survival-69` shipped with a heading flag that `SurvivalInput.Valid`
refused, which froze everyone on foot in flight on the server, and a check that skipped the queue missed it. A walk to the
navigation table, a fold and a course asked for there, and a walk back to the seat are covered too. It does not cover the change
of region that can follow a crossing, or a real scene.

## Arriving by warp

Planets move at up to hundreds of kilometres a second, so what a ship is at rest with matters more than its speed.

- **Speed:** a warp that ends beside a planet leaves the ship at rest with it, unless it is already slow enough to orbit
  there (`WarpArrivalVelocity`, called from `EndCruise`). "Beside" is 30 of its radii or 20,000 km. A hop that stays by one
  planet keeps its speed up to 10 km/s. Until `survival-71` only offline play did this, through `InterceptArrival`: on a
  server the ship kept its speed from the planet it left and slid away from the new one.
- **Region:** a ship keeps the region it entered warp in until warp ends (`TransitionShipRegion`). Changing on the way cut
  the warp and rebuilt the scene in mid flight.
- **Loading:** a client loads the first planet near the line of its warp from the start (`WarpCourse`). Warp crosses the
  distance at which planets otherwise begin to load in under half a second. A warp shorter than the load can still hitch.

`SurvivalWarpArrivalChecks` flies these on a server fixture and is part of the session checks. The older
`-planet-arrival-gravity-check` covers offline arrival only, needs a standalone build, and is not part of the routine checks.

## Keeping a wormhole open

**Keep wormhole open** at the navigation table makes the next fold stay open (`PlanetHeldWormhole.cs`). The mouth opens 900 m
ahead and takes the ship through by itself, as any fold does. It then stays open, and the pilot can fly back and forth as often as they like. It closes on the same button, after
`ShipFold.HoldSeconds` (10 minutes), or if the core or cockpit loses power. The cooldown starts when it closes, and the strain
of one fold is taken when it opens.

- **Motion:** each end circles its body as the ship did when it opened, or as `FoldExit` says, so it stays beside a ship in orbit.
  If the ship was coasting (no assist, no orbit hold), the near end falls freely under the same gravity (`adrift`). Turning it at a fixed rate
  instead left it 23 km behind in a minute at 195 km/s.
- **First pass:** `taking` closes the near end on the ship at 150 m/s until it crosses, or is more than 40 radii away. The approach is
  added just before the crossing check and is not part of the end's own velocity, so assist does not chase it.
- **Assist:** within 40 mouth radii (5.2 km) flight assist keeps the ship still against the mouth. When the mouth closes or is left
  behind, a ship by an orbiting end goes over to orbit hold.
- **Timing:** opening and "beside" are settled at the end of a step (`SettleHeld`). During a step the bodies have moved and the ship
  has not, which between star systems is a gap of kilometres.
- **Drawing it:** from the drawn ship plus `apart` and `parting`, recorded as each step ends. Never place it from the galaxy and the ship
  separately: smoothing once drew a coasting ship 590 m from its true place, and the mouth beside it instead of ahead. That smoothing is
  now limited to `shipSnap` for every ship in flight. `SurvivalFoldPresentationChecks` follows the drawn mouth, standing and piloting.
- **Limits:** a ship in warp passes through without crossing. Only the ship that holds it can see it or use it.
