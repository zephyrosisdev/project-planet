# Art bible: industrial retro-futurism

Source brief: `PROJECT_PLANET_TECHNICAL_ART_DIRECTION_ILLUSTRATED.pdf` (held by the owner, not
in the repository). Its film references are for principles only. Never copy a ship, set, logo
or faction mark.

## Identity

A working future that someone manufactured and maintains: physical engineering, visible
service runs, analogue controls, painted alloy that has been used. It must hold up under neutral
light without bloom.

Core: industrial physicality, practical-miniature layering, functional engineering, elegant
curves. Other influences only for variation.

## Palette

Material slots are in `ShipHull.shader`; ship colours are set in `PaintGridHull`
(`PlanetGridShip.cs`). Change them there, never per module.

| Role | Colour | Slot |
| --- | --- | --- |
| Habitable hull | warm off-white, with small plate-to-plate warm and cool drift | 0 |
| Secondary hull | muted warm grey | 1 |
| Identification band | muted industrial orange | 2 |
| Structure | graphite | 3 |
| Bare metal | brushed aluminium, warm | 4 |
| Hot parts | dark heat-stained alloy | 5 |
| Indicator and service light | amber | 6, 7 |
| Heat exchange, propellant lines | dark copper | 9 |
| Warnings | yellow-orange paint | 10 |
| Drive exhaust | by fuel: orange rocket, blue ion, violet fusion, white jets | 11 |

The navigation hologram stays cyan so the map reads as projected light.

## Shape and detail

- Primary: tapered, rounded and faceted profiles. No module should read as a plain box.
- Secondary: service trenches, frames, engine housings, window frames.
- Hull shapes get a second tier of plate and a trench from `layer` inside `clad`, by panel size.
  Plates stay the hull colour: darker ones read as holes. Irregular outlines such as the wing
  are laid out by hand.
- Tertiary: pipes with collars, vents, dials, toggles, cable trays.
- Leave large plates plain next to dense areas.
- Use the shared helpers in `build_grid.py` (`pipe`, `grille`, `gauge`, `switches`, `trench`,
  `bulkhead`) before modelling a new detail.

Wall equipment is chosen by room: engineering spaces get gauges and risers, living spaces get
lockers, the navigation room gets instrument banks, bridge walls keep their middle free for the
live screens.

## Connection grammar

- 3 m cells. Part ids, sizes and sockets are in `IndustrialShipGrid.cs`.
- Cell faces are at +/-1.5 m. Wall collision starts 1.24 m from the centre; wall dressing must
  not come nearer than 1.15 m.
- Live screens sit 1.16 m from the centre of the bridge walls, between -0.1 and 0.4 m.
- Power conduits run on the floor. A riser hugs one corner and can be turned to another.

## Wear and markings

All of it is in `ShipHull.shader` from ship-local position, so it costs no triangles or textures.

- Floor: traffic polish down the middle of each cell, grime patches and scratches.
- Heat: straw, bronze, plum and soot around each drive and thruster.
- Markings: serial stencils on some hull plates and a two-digit ship number on wings and fins.
- `PlanetSpacecraft.MarkGridHull` passes drive positions and number placements from the parts
  (at most 16 and 8).

## Budgets

- Two-segment bevels and doubled facets on every pipe tripled the starter ship; one segment and
  extra facets only on large round parts is the setting in use.
- A box bevel costs several times the triangles of the box. Anything under about 10 cm is sharp.
- Detail that repeats per cell goes in the close level only.
- Starter ship: about 320,000 triangles close and 36,000 distant (budget 300,000), with its distortion ring and fold core.
- Drives are generated (`ShipForgeDrives.cs`): exhaust glow is orange for chemical, blue for ion, violet for fusion.
  Pipes, pumps and bolts must belong to a joint or a flow; add no loose detail.

## Module construction (from the construction-system sheet)

- Room flanks share one section, edge to edge: flared lower strake, sunk equipment belt, rolled shoulder
  (`Flank` in `ShipForgeRooms.cs`). A row of rooms must read as one fuselage, so nothing frames a single cell.
  Windows, hatches and exchangers sit in the belt. Roof and belly are two long plates with a service channel.
- Inside, walls lean in above head height, so a room is an octagon in section. Hull ribs follow the lean.
- Inner walls are upholstered: four soft rolls a panel. Undersides of white hull are painted dark (two-tone, in the shader).
- Nothing stands on the hull bare: the fold core sits in an armoured well, fins have spreading roots, gear hangs from faired pods, trusses carry strapped tanks.
- Reflections are computed in `ShipHull.shader`: cabin surfaces reflect the ceiling lamp pattern, outside ones the sky. Drive housings must stay below plate number 128 or they are lit as cabin.
- Doors are forged leaves (`ShipForgeRooms.Leaf`) in the hull material: stiles, pressed panels, a bolted port, dogs and a hand wheel. The bay shutter is ribbed.
- Command ceilings are cast frames round a lit recess (`Coffer`). Keep the two lamp strips at x = +/-0.36: the shader reflects them there.
- Contrast comes from function: white hull, grey armour blocks and cargo pods, dark undersides. 45 degree flanks carry the livery and one long dark line.
- Widen a large hull in steps. Close each step with `corner-in` beside `corner`, or a blunt block face shows. Run the outer step past the stern to shroud the drives (see `Cruiser`).
- End a knife-edged hull with `prow` above its reflection, behind a grey `armour` collar.
- Canopies, the panoramic nose and station windows are one-way glass: a dark skin (`DarkGlass`) under the panes that faces out only and casts no shadow, so the sun still gets in. From outside they must read as glass, not as an empty frame.
- Turrets are low faceted gunhouses on a barbette; the guns ride in separate dark mantlets.
- Large flat hull faces are one clean plate with an engraved line and flush fasteners.
- Curved hull is a few large raised plates over a dark body (`shell`), never a plate per facet.
- Palette on the hull: warm off-white alloy, muted grey structure and muted orange, as the art direction document asks.
  Frame time is unmeasured; measure before adding more.

## Gates

An asset is done when its Unity render shows: a readable silhouette, the
palette above, purposeful detail, correct connections and no new collision, pressure or walking
failures (`ShipGridFlightReview`). Scoring is a judgement; say who made it.

## Module status

| Family | State |
| --- | --- |
| Room walls, ceilings, exterior faces | first detail pass |
| Engines | cooling rings, hot collar, propellant lines |
| Rounded hull | identification band |
| Cockpit console | wrapping dashboard, control column, throttle, sculpted seat |
| Floor, wall coves, door sills | grated lit channel, tread plates, sloped skirting and cove |
| Navigation table | round holotable module |
| Drive nozzles | overlapping petals and actuators |
| Slopes, noses, fins, armour | layered plate and trench |
| Wings | armour panels, trailing surface, actuators, service run |
| Truss, container, dome | palette only |
| Gear, antenna, sensor, radiator, solar | palette only |

## Next

1. Concept sheets. Needs an image generation tool; none is connected, and the owner chose to
   skip it for now.
2. Named decals and per-room signage; wear that grows with use.
3. Art validation scene with neutral, stellar and hangar lighting.
4. Measure frame time in a player build.

## Flight deck and bow

The starter's flight deck is 9 by 6 m: `bridge`, `cockpit` and `station` rooms open into each other.
`panorama` is one 3-wide faceted windscreen with heavy proud framing, a two-step brow and armoured cheeks under the sill, ending on an armoured
prow. `bow-crest` and `bow-shoulder` form the roof. Keep the middle of the deck clear: consoles go
under the glass. `bow-side` and `canopy` suit narrow, one-cell noses.

## Review rules (from the art direction audit)

- Outer hull: warm off-white, muted grey and graphite. Never black or navy masses.
- Cabins: off-white walls (slot 13) over grey-olive (14), muted deck plates (15). Graphite is for recesses.
- No continuous glowing lines. Lamps are recessed fittings; live conduits show a small lamp per run.
- Floors are large plates; open grating only in corridors, engineering and reactor rooms.
- Glass always sits in a visible frame with plates around it.
- Check exterior and interior renders against these before calling a module done.

## Signature style

These four things make a ship read as ours. Every new module keeps them.

1. **Three-band livery:** rust (wide), orange, ochre (thin), 0.6 to 1.0 m up from each deck's base, inside
   and out. The hull shader paints it on slots 0, 13 and 14 by height, so player-built ships get it free.
   Doors carry the same bands. Nothing else uses three stripes.
2. **Warm practicals:** cabins are lit by their lamps, graded warm, with little sky fill (slots 13 to 15).
3. **Amber tube instruments:** dark amber glass, ruled border, scan lines, Rajdhani lettering (`ShipLettering.cs`, see below). Red is for alerts only.
4. **Heavy framed openings:** windows and doors sit in proud, ribbed, bolted frames.

## Lettering

Every ship screen, the navigation table's panel and the ship designer use Rajdhani. `ShipLettering` builds one
distance-field atlas from the font at run time and `ShipScreen.shader` draws it sharp at any distance. Figures share
one width so readings do not shuffle. Size text by cap height and measure it with `ShipLettering.Measure`.

## Surface textures

`ShipDetail.cs` generates two tiling 512 px maps at run time, so there are no art files.

- Detail map (hull shader): paint slope, grime and scratches, 2.3 m tile plus a 10.7 m grime layer.
  Painted slots get orange peel, mottling and nicks down to bare metal in grimy patches. Metal slots
  get brushing. Lamps, screens and glass stay clean.
- Coat map (doors and ramp): grime and nicks as a colour map on their lit materials.
- `_Wear` on the hull material scales the grime and chipping.

## Night, lighting and instruments

- After dark the cabin drops to night mode: lamps and painted fittings dim, and the light left is
  screens, strip fittings, skirting guide lamps and deck lamps. Never fully black: the deck keeps a faint warm floor.
- Every inner wall has a lit readout. Instruments are amber; blue appears only in the attitude sky, red only for warnings.
- Flight deck displays: drive columns, air data (speed, radar altitude, vertical speed, position),
  attitude with heading tape, terrain radar, annunciators. Stations show power and a hull plan.
- External lights are switched with **T** from the pilot seat and replicate to other players.
