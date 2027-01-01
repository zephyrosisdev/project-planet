# Modular ship exterior hull

> Superseded: the player's ship is now built on the grid ([SHIP_GRID.md](SHIP_GRID.md)).
> This describes the socketed ship, which is used only by ships with no blueprint.

First slice of the spacecraft overhaul: an exterior hull that is independent of the
structural grid, applied to the existing expedition ship.

## Architecture decisions

- **Presentation only.** The hull is derived from the `ShipAssembly` module graph.
  Saves, network messages, server collision (`solids`) and flight physics are unchanged,
  so existing saved ships load and gain the hull with no migration.
- **Per-module pieces with socket conditions.** Each piece is `always`, `socket free` or
  `socket occupied`. A nose appears only on a free forward socket; a port wing or armour
  belt disappears when engineering is plugged in there.
- **Shared joint profiles.** Corridor and cockpit start and end on `NECK`, so chains meet
  without a step. `BODY` is the hangar section. A raised collar marks each joint.
- **Hybrid authoring.** Geometry is generated in Blender from shared cross-sections
  (`hull_kit.py`, `build_hull.py`), not modelled piece by piece and not lofted at runtime.
- **One mesh, one material, one draw per level.** `ShipHullLibrary.Build` combines the
  pieces into one ship-local mesh per LOD under a `LODGroup`.

| File | Role |
| --- | --- |
| `ArtSource/ModularShip/Hull/hull_kit.py` | Loft, box, plate, blade, tube, nozzle tools; bevels; vertex AO; export |
| `ArtSource/ModularShip/Hull/build_hull.py` | Profiles and module builders; writes the catalogue |
| `ArtSource/ModularShip/Hull/preview_hull.py` | EEVEE renders of the starter ship |
| `ArtSource/ModularShip/Hull/check_hull.py` | Offline clearance and normal check |
| `Resources/MassiveArmy/ShipArt/HullCatalogue.bytes` | Exported pieces |
| `Resources/MassiveArmy/ShipArt/ShipHull.shader` | Panel lines, wear, lights, drive glow |
| `Runtime/Planetary/Player/ShipHullLibrary.cs` | Loads and combines pieces |
| `Runtime/Planetary/Player/ShipHullReview.cs` | Editor acceptance review and screenshots |

## Asset standards

- Units are metres. Coordinates are Unity module-local: X right, Y up, Z forward.
  Blender receives (x, z, y); export swaps back and flips triangle winding.
- Piece origin is the module origin used by `ShipModules`. Only yaw is applied.
- Vertex colour: `r = slot * 16 + 8`, `g` = baked ambient occlusion, `a = 255`.
  Slots: PAINT, PAINT_2, ACCENT, ARMOUR, METAL, CERAMIC, GLOW, WINDOW, GLASS,
  RADIATOR, WARNING, DRIVE.
- No UVs or textures: panel lines, fasteners and wear are computed from ship-local position.
- LOD0 has bevels and detail, LOD1 and LOD2 are silhouette only.
- No hull inside habitable rooms or across the rear hatch and ramp. Ground is at world
  y = -8; only landing gear goes below about -6.3.

Catalogue format (little endian): `"SHUL"`, int32 version 1, int32 piece count; per piece
a byte-length module id, byte condition, byte-length socket id, byte LOD, int32 vertex
count, int32 index count, vertices (6 floats + 4 bytes), int32 indices.

## Adding or changing a module hull

1. Add a builder to `build_hull.py` that returns `Piece` objects for a LOD, using the
   module id from `ShipModules`, and add it to `BUILDERS`.
2. Export (PowerShell, from the project root, Blender 5.2):

   ```powershell
   & "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" -b --factory-startup --python-exit-code 1 -P ArtSource\ModularShip\Hull\build_hull.py
   ```

3. Check clearance: `python -I ArtSource\ModularShip\Hull\check_hull.py` (add `port` for
   the engineering layout). Extend `ROOMS`, `STARTER` and `OCCUPIED` for a new module.
4. Run the Unity review with `-batchmode -executeMethod
   MassiveArmy.Planetary.PlanetSpacecraft.ReviewHull` (graphics device required).
   It writes screenshots and `review.json` to `TestResults/ShipHull/`.
5. Look at the screenshots. A passing check does not judge the art.

## Completed

- Hull for hangar, corridor, cockpit, engineering, main engine and thruster: wings, nose,
  nacelles, nozzles, tail fins, gear, radiators, sensor mast, windows.
- Hull shader using HDRP lighting, with a drive glow that follows thrust and boost.
- Three hull levels of detail.
- Editor review covering the starter, port-engineering and long-neck layouts.
- Art pass on the stern (overhang, buttresses, radiator bays), nose (canopy pillars, chined
  sponsons, canards) and wings (cranked airfoil, control surfaces, pods, winglets).
- The review places the real navigation table prefab in the cockpit. The game creates it at
  runtime, so earlier review renders did not show it.

## Interior and bridge

Used industrial style. `build_interior.py` writes `InteriorCatalogue.bytes` (LOD0 only) and
`ShipInterior.shader` draws it.

- Rooms have their own floor plans (waisted corridor, octagonal engineering, chamfered bridge and
  hangar corners) and arched ceilings. Dressed rooms draw their own shell; the old shell mesh is kept
  for distant levels and, shadows only, to keep sunlight out.
- The bridge window is curved and leaning, with outer chin and brow built from the same outline.
- `ShipBridge.cs` holds the window outline and wall plans for offline and server collision;
  `build_interior.py` holds the same points (`OUTLINE`, `PLANS`). Change both together.
- The navigation table is in the middle of the bridge, inlaid in the deck under a projector ring.
- `ShipScreens.cs` draws five world-space instrument panels (flight, drive, ship state, power,
  status) as one mesh, refreshed at most four times a second.
- A saved position behind the new walls or window is moved back inside on rejoin
  (`ShipBridge.Inside`).
- Collision changed, so content is `survival-43`. Saves hold only the module graph.
- Arched wall bays, waisted ribs that run into the ceiling, elliptical portals, a sculpted pilot
  seat and console and a round navigation table. These are art only; collision is still boxes.
- About 149,000 triangles on the starter ship, not drawn at LOD1 and LOD2.
- `hull_kit.two_sided` gives open exterior surfaces (nozzles, bands) back faces; without them
  they look see-through. The starter hull went from 76,546 to 103,786 triangles at LOD0.
- Vehicle parking does not know about the hangar's chamfered corners; untested.

## Curved carapace pass (26 December)

- The bay is wrapped in a rounded carapace: `STATIONS` in `build_hull.py` set width, crown,
  keel and chine along its length, and roof detail follows the skin through `crown`/`flank`.
- A separate piece flows forward over a neck module; a rounded cap closes a free socket.
- A halo wing joins the tail fins. Neck, pod and drive sections are rounded, and the bow
  outlines and sponsons are splines.
- The hangar has elliptical shoulders, ringed ceiling coffers and curved deck inlays. The
  shoulders start 6.7 m above the deck and are visual only; tall vehicles parked at a wall
  can clip them.
- Starter ship: 98,306 / 12,962 / 5,436 hull triangles at LOD0/1/2 and 155,004 interior
  triangles. These replace the figures below. Unity review passes; frame time unmeasured.

## Saucer and drive pods (26 December)

- An original disc-and-pod layout replaces the wings, tail fins and halo wing above. No
  franchise ship or blueprint was copied.
- `brim` adds the saucer edge to the bay. It sits above the side modules and outside the rooms.
- `nacelle` puts a flattened, open-intake pod on a curved pylon. It appears only while the
  engine socket on that side is filled, so it follows the modular build.
- The bow is shortened. Starter ship: 119,024 / 13,854 / 6,048 hull triangles at LOD0/1/2.
  Unity review passes; frame time unmeasured.

## Rounded bridge (26 December)

- The long scoop, cheek sponsons and canards ahead of the cockpit are gone. A short rounded
  chin and two swelling pillars frame the curved window instead.
- The hull now covers 9.1% of the windshield sample grid (was 18.2%), all below eye level.
  Starter ship LOD0 is 120,430 hull triangles. Unity review passes; frame time unmeasured.

## Observation bridge and hull parts (26 December)

- The glass runs from z 8.35 back down both sides to z -3, sill -2.45, header 2.75. The hull
  opens to match. Walking collision changed, so content is `survival-44`.
- Exterior shapes are separate modules on the bay: `saucer-` or `wing-` on the flank sockets,
  `pod-` or `fin-` on the crown sockets, each `port` or `starboard`. They have no mass,
  collision or overlap, cost 4 hull panels and are built in the ship assembly panel.
  `wing-port` needs the engineering socket clear.
- New starter ships carry saucers and pods. Saved ships have none until they are built.
- The bay carapace, bow and engine fairings are still part of their modules.

## Remaining, in suggested order

1. Play-test in game: flight, landing, walking, hatch, cockpit view.
2. Standalone frame time at 2560x1440 on the RTX 3070, hull on and off.
3. Exterior collision for EVA and flight (the hull is visual only today).
4. Colour scheme UI and persistence (the shader already exposes the colours).
5. Interior hidden at LOD1 and LOD2.
6. Hull families and multi-cell hull parts, surface attachment sockets.
7. Smaller module sizes, needed before a light fighter is possible.
8. Cockpit and engine variants, then the other demonstration ships.
9. Construction UI: symmetry, variants, previews.

## Known limits

- Only one design language and only the existing module set.
- Wing and port belt selection is by socket, not by neighbouring geometry.
- Customisation is material properties only.
- The nose now covers 21.9% of the windshield sample grid, all below eye level (was 16.6%).
- Interior wall striping is visible with or without the hull, so it predates this work.

## Validation results

Measured 2026-12-25 in the Unity 7000.0.0b1 editor. None of this is a frame-rate result.

| Check | Result |
| --- | --- |
| Hull review (starter, port engineering, long neck) | PASS |
| Windows client and dedicated server player builds | Both built, with the interior |
| Offline simulation checks | **FAIL** after 168 passing checks (see below) |
| Starter triangles, LOD0 / 1 / 2 | 76,546 / 4,994 / 2,856 |
| Starter hull build, median, LOD0 / 1 / 2 | about 6.78 / 0.43 / 0.28 ms (on construction change) |
| Starter hull mesh memory, all levels | 3.84 MiB |

- The simulation check failure is `SurvivalNetworkSession.Setup` calling `DontDestroyOnLoad`
  outside play mode from the leave check. This work does not touch those files. Checks
  listed after it did not run.
- Render cost is **not measured**. An editor hull on/off timing at 2560x1440 exhausted GPU
  memory or gave inconsistent numbers, and was removed. Measure it in a standalone player.
- Not tested: playing in game, flight, landing, walking, doors, multiplayer, server
  simulation rate, network cost.

The latest review output is in `TestResults/ShipHull/review.json`.
