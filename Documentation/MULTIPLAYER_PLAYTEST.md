# Two-player playtest

Run one dedicated server and one client per person. The server can run on either
player's PC alongside their client. Use a matching protocol-14 client and server from the same playtest package.

The settlement collision pooling update uses content `survival-30`. Update both clients and the server.
It loads server save versions 1–4 and writes version 4 to preserve
EVA movement as well as in-flight recall jobs. Back up your server save before first starting this build;
older servers refuse the upgraded save.

**N** can engage orbit hold at **30 km** on the home planet. Terrain clearance
still takes priority on bodies with exceptionally high relief; visual atmosphere
height alone no longer forces a 66â€“72 km orbit. Orbit hold maintains your current
altitude when engaged; it does not automatically descend to 30 km.

The crosshair is restored in the online HUD and hides while menus/chat capture
input. The compass follows camera rotation every rendered frame. **YOUR SHIP**
uses an owner-only location beacon with no distance or planet cutoff; nearby
other ships also have markers. Distant beacons do not subscribe you to detailed
ship physics, layouts, passengers or inventories.

Reboarding after respawn/disembarking now restores full owner prediction using
the cached ship layout while any refreshed layout arrives. Camera and ship-frame
corrections are smoothed together, including interior walking at accelerated
test speeds. A death container has no player/ship movement collider and is not
used as a second seated character.

After a Home-region respawn, use **Escape â†’ CALL SHIP TO LAND NEAR ME**
(also available in the **F4** ship panel). The server finds dry, level ground
roughly 140â€“800 m from where you called, then flies your ship there and lands.
Stay near your call location: the destination does not follow your character.
The ship must be empty, powered, undocked and at the same planet as you.
Passengers, including disconnected passengers, prevent recall. Landed ships
already within 250 m do not need recall. Recall continues outside visibility
range and survives checkpoints/restarts. **CANCEL RECALL** stops the flight;
obstacles or loss of power also stop it. Move to open ground and retry if the
route or landing area is blocked. After arrival, board using the ramp as usual.
Ships farther than `shipRecallShortcutDistance` (default 10 km) first move to a checked approach 300-600 m above the landing site, then fly the final landing normally. Occupants, ownership, same-planet and landing-clearance checks still apply.
Default recall cruise speed is 1000 m/s, configurable with `shipRecallSpeed`
(10â€“10000 m/s); this uses simulation time, including enabled test acceleration.
Site searches are throttled to one per ship per ten wall-clock seconds.

The default `RunServer.bat` now starts the large-planet test world with time controls; `RunServer-LargeWorld.bat` remains an alias.
This single launcher starts the separate 100x test world and enables time controls
at 1x. It reuses `server.large-100.json` and the same large-world IDs/save as
before; no separate TestClock BAT is needed. The original `server.json` is unchanged. Alternatively, set `allowTestTimeControls` to
`true` in the server's JSON configuration. Numpad **+ / -** changes the shared server speed
through **1x, 2x, 4x, 8x**. The pilot HUD and online status show
the current test speed. Chat/menu input suppresses these shortcuts. Any connected
player can request a change on an opted-in test server; leave the flag `false`
for normal play. `testTimeScale` sets the starting speed and defaults to `1`.

Acceleration advances actual authoritative simulation, including orbits,
weather, survival needs and industry. Movement/collision and prediction use
extra ordinary fixed steps; mouse/jump/toggle edges are consumed once per input.
Input/snapshot packet frequency, bandwidth budgets, command rate limits and
save intervals retain their wall-time cadence. Speed changes reset prediction
epochs for everyone, so a brief correction can occur when changing speed.
The selected speed resets to the configuration on server restart; world state
and elapsed simulation time remain saved. High speeds cost more simulation CPU
and are diagnostic settings, not a performance acceptance mode.

The weather-recording client also includes `RunWeatherTrace.bat`. After a flicker,
press Ctrl+Shift+F10 to save the preceding render history and a screenshot in
`Diagnostics`. Recording adds overhead. Starting the executable directly leaves
recording disabled. Both testers and the server must update to protocol 13;
existing content-2 saves remain supported.

## Host

1. Extract `Server.zip`. For an update, stop the server and extract the archive
   over the existing installation so its contents land in the same `Server` folder.
2. Run `RunServer.bat`. A fresh installation creates `server.json` from the
   bundled defaults. Existing configurations and save paths are kept.
3. Wait for `Server ready` and the Relay join code. Leave the server running
   while either player is playing.

If startup fails, the launcher keeps the console open and writes the error
to `server-startup.log` beside the configuration.

With an empty `savePath`, server saves are separate from offline saves under
`%USERPROFILE%\AppData\LocalLow\DefaultCompany\project-rts\Servers\<worldId>\<instanceId>`.
The checkpoint and journal belong together. Each client retains its character
through its local Unity Authentication profile; keep that application data.

### Movement correction

Players can move freely inside the positional error allowed by their movement
mode. Outside that zone, the client eases back toward its edge. A routine hard
snap requires two nearby snapshots to confirm the error. Respawns and severe
same-tick errors can still snap immediately.

| Mode | Free error | Hard snap | Config keys |
|---|---:|---:|---|
| Walking | 1.25 m | 3 m | `walkFreeError`, `walkSnap` |
| Ground vehicles | 4 m | 10 m | `vehicleFreeError`, `vehicleSnap` |
| Spaceships | 20 m | 50 m | `shipFreeError`, `shipSnap` |

Tune these values in the server JSON and restart the server. With the default
100x launcher, edit the generated `server.large-100.json`. An omitted or zero
free-error value selects the automatic default. Clients using the updated
build apply the server settings when they join.

## World settings

New worlds share the authored planet/system/galaxy preset with Single Player.
Use `RunServer-LargeWorld.bat` for a separate 100x test world with time controls enabled; your existing
friends save retains its recorded scale. `RunSinglePlayer-LargeWorld.bat` uses a
separate offline slot. See SHARED_WORLD_PRESETS.md for authoring/export details.

The 100x server launcher defaults `terrainReliefMultiplier` to `6.6` in
`server.large-100.json`. This gives the most rugged planet in the friends world
about 20 km of peak-to-trough relief. On first startup with the new target, the
server replays its journal, writes an `industry.xml.before-terrain-relief-*.xml`
backup beside the save, and relocates landed ships and surface objects before
opening the lobby. Keep the existing server config and use the matching client
build. Set the value to `0` to keep the relief already recorded in a save.

## Join

**F4** opens the full crafting browser: search, categories, ingredient filter,
recipe outputs, time/power/water requirements, quantity and MAX controls. The
bottom queue shows server progress and cancellation with ingredient refunds.
Crafts reserve ingredients and output slots and continue with the menu closed.
Choose a nearby owned machine in **CRAFT AT** to browse its supported recipes,
set production and view status. **MANAGE INPUT / OUTPUT INVENTORY** opens the
shared slot inventory. Busy batches must finish before their recipe can change.
Use **CONSTRUCTION / MACHINES / SHIPS** for placement, logistics, ship and other
existing controls, then **BACK TO CRAFTING** to return. Search and quantity input
capture gameplay shortcuts and Enter while focused. Menus do not pause the server.
Empty crafting jobs reconstructed by Unity JSON are normalized on receipt, so
empty/completed queues do not show a phantom cancel entry or consume queue space.

Run `SyntheticFront.exe`, choose **MULTIPLAYER**, then refresh and join the host's
listing. Alternatively enter their Relay join code and choose **JOIN CODE**.
**SINGLE PLAYER** starts offline Survival. RTS and army stress modes are retired.

Default multiplayer controls:

| Action | Key |
| --- | --- |
| Text input / send | Enter, then Enter |
| Clear and cancel text | Escape |
| Proximity voice | Hold V |
| Pilot assist | U |
| Inventory / crafting and construction | I / F4 |
| Door, pilot seat, leave seat or vehicle | F, near the interaction |
| Board / disembark a landed ship | Walk up / down its ramp |
| Dock / undock as the owner pilot | J |

Voice and pilot-assist bindings can be changed in the multiplayer Escape menu.
Typing should block movement, gameplay actions and mouse look; Escape should
cancel chat before opening any menu. Multiplayer menus do not pause the server.

The ship owner pilots. Invite the other player through F4 to let them board as a
passenger. Walk onto the foot of the ramp to board; open the rear and inner
hatches with F and walk through. Boarding preserves your position instead of
teleporting into the airlock. Death drops carried items into a recoverable container. Check that
reconnecting restores the same character and inventory, and that restarting the
server restores construction, containers and ships.

Stations are player-built orbital docking gantries. Craft a docking station kit,
pilot your ship above the atmosphere and at least 20 km altitude, then deploy it
from F4. The berth permits the station owner and invited pilots. Docking requires
a free berth, alignment within 10 degrees, distance within 12 m and relative speed
below 5 m/s. Walking remains inside the moored ship.

For playtest reports, include both players' `Player.log`, the server log, the build
version, what each player did and whether reconnecting changes the problem.
Please exercise voice, physical chat controls, construction, passenger travel,
death/loot, reconnect and server restart. Automated checks supplement these tests;
they do not establish 100-player capacity or the 60 FPS survival performance target.

## World and flight presentation update

Protocol 12 includes the single-player solar-system renderer, stars and distant
planets from the server's saved universe manifest. Only your current planet gets
full terrain detail; the server runs detailed ship movement near connected players
(100 km by default), while persistent industrial work and analytic celestial/station
orbits continue independently. Players can occupy different planets in one instance.

New worlds default to `systemSizeMultiplier: 0`, inheriting the shared preset's
current 100x scale. Existing server saves retain their original scale, positions and identities.
To try the new default scale, use new world/instance IDs and an unused save path;
keep your existing checkpoint and journal together. This does not import an offline
save into the server.

Multiplayer now uses the same modular ship shell, glazing, animated hatches and
terrain-adjusted boarding ramp as single player. Owner pilots receive the shared
UI Toolkit orbit map, gravity forecast, prograde marker, landing instruments and
celestial navigation. O toggles celestial orbit guides, P cycles navigation targets,
L toggles authoritative attitude hold, and N toggles orbital velocity hold.
All multiplayer panels and text chat use UI Toolkit. Both players and the server
must update together; older packages cannot join protocol-12 sessions.

## Ramp reboarding correction

This update gives ground walking the same CPU ramp support on the client and
server before the ship attachment acknowledgement arrives. Boarding follows the
actual landed position, rotation and terrain-adjusted endpoint, including the
full supported ramp width. Both clients and server need protocol 12.

To verify, take off, land on a planet, leave the pilot seat, open the rear hatch,
walk down to the ground, then turn around and walk up again. You should stay on
the ramp and walk through the open hatch without falling through or teleporting.
Invited passengers can board; pilot control remains owner-only.

Performance investigation was deferred at the user's request after confirming
Unity Editor was also open. Retest the standalone client with the Editor closed;
no measured cause or FPS improvement is claimed by this collision fix.

## Inventory and movement presentation update

Protocol 12 restores the shared slot-based UI Toolkit inventory, ten-slot action
bar, vitals and walking compass. Press I for inventory; drag to move stacks,
right-drag to split, use number keys to select a belt slot, and drag to the drop
zone to create a recoverable ground container. Nearby containers and owned
machine storage appear in the inventory panel. F4 opens crafting/construction.
Consumables use the equipped slot; deployable selection opens placement.

Movement remains locally predicted with authoritative acknowledgements, input
replay and correction. Presentation now interpolates predicted fixed-clock
states at render frequency and applies pending walking mouse look immediately.
The server still advances at its configured fixed tick rate. Frame changes and
authorized teleports reset interpolation. Network UI data refreshes are bounded
and repeated ship physics JSON is cached to reduce client work.

## Orbit hold and compass correction

The cockpit reports the warp cutoff and landing limits as you approach the
surface. If the hull is skimming the terrain with the gear retracted, **Space**
can start an assisted landing at a clear, level site. The approach lifts away
from the terrain before settling and still checks landing speed and obstacles.

Press N once while piloting in planetary orbital space to enable orbit hold;
press N again to turn it off. Shift boosts the bounded thruster correction.
Manual translation, braking, warp, landing or docking cancels hold. Orbit hold
requires being above the planet's atmosphere/terrain and within orbital range;
it cannot launch a landed ship. Hold state, captured radius/plane and status now
survive authoritative snapshots and prediction replay. The walking compass hides
while piloting, leaving one navigation display. Both clients and server must use
protocol 12; existing world checkpoints remain compatible.

## Orbital clouds and atmosphere correction

The client update keeps air sampling stable when faint clouds appear/disappear,
filters cloud detail to its pixel/ray footprint, and stabilizes mip transitions
and bounded weather rays. It applies to offline and multiplayer rendering.
Protocol remains 12 and the existing server can stay in place. Please retry the
previously affected L-locked orbit on the same saved world; atmosphere/cloud
settings and world state are unchanged.




## EVA and neutral camps

Open the rear airlock in space and walk out to enter EVA. WASD controls suit
thrust, R/C moves up/down and Shift boosts. You inherit the ship’s orbital
velocity; releasing controls brakes suit movement without stopping your orbit.
Return through the open rear hatch below 8 m/s relative speed. Ship ownership
and invitations still apply, and suit oxygen is consumed outside breathable air.

F7 opens the camp directory, landing/launch controls and barter shops. Generated
neutral camps have two pads and three kiosks. To auto-land, pilot your own ship
within 1 km of a free pad, below 600 m clearance and 180 m/s. Select AUTO LAND;
the server reserves the pad and checks its approach. LAUNCH FROM PAD rises and
moves clear before releasing the berth. CANCEL PAD APPROACH stops an approach.

For barter, disembark and stand within 6 m of the kiosk. Choose quantity 1–20
and an offer. Shops have finite persistent stocks and accept actual items; there
is no credits balance or automatic restocking in this playtest. Camp markers
appear on the compass for the current planet. New camps are generated on first
occupation of a body when a suitable dry landing area can be found.

## Respawn cursor hotfix (2026-11-20)

The client now restores menu cursor ownership after player/ship presentation
updates and while a replacement world is loading. This prevents a visible death
menu from keeping the mouse locked or hidden. Update the client; protocol,
server configuration and save format are unchanged by this hotfix.


## Harvesting and wildlife (survival-7)

Update both clients and server together. Server save content 5 reads previous content 1-4 worlds and preserves existing world and character IDs; older servers must not reopen the updated checkpoint. Keep the existing generated `server.large-100.json` beside the new server package to continue that same test world.

Dry, breathable biomes generate different trees, stumps, food plants and wildlife. Airless locations have mineral nodes instead. Explore outside camp exclusion areas and ship landing footprints. Regions are generated progressively near on-foot players and retained in the existing world store; visibility does not own resources or wildlife.

- Aim at pebbles or kindling bushes and press **F** to bootstrap stone and wood.
- **F4 / Tools** crafts the stone axe, stone pickaxe and hunting knife. Move them to an action-bar slot and equip with **1-0**.
- **Left mouse** uses the equipped tool. Trees leave stumps; rocks/ore need a pickaxe. **F** also collects aimed plants within reach.
- Craft the hunting rifle and hunting ammunition under **Munitions**. Deer and rabbits flee; wolves and bears can attack nearby on-foot players. Animals do not attack ship occupants.
- Kill wildlife, equip the knife and harvest the carcass for finite meat/hide/bone. **Survival / Cook Meat** uses raw meat and kindling. Eating raw meat damages health.
- Food can be equipped and eaten with **left mouse** through the existing inventory. Regrowth uses simulation time and waits when its location is occupied.

The 26 Blender models are flat-shaded low-poly assets. Resource rendering is instanced; terrain remains GPU-rendered and server contact/terrain queries remain CPU-only. Two-player and performance validation results for this update are recorded separately when measured.

## Display, hunger and console

Use **Settings / Windowed mode** on the main menu or **Display** on the
multiplayer Escape menu. The client remembers the choice.

The large-world launchers default to `"hungerEnabled": false` and
`"thirstEnabled": false`, which keep both meters full. Edit either setting in
`server.large-100.json` and restart to change it. Oxygen and other damage continue.
`-EnableHunger` overrides the hunger setting for one launch. For a server started
directly, set the same keys in `server.json`. Omitted settings default to `true`.

Press the backtick key to open the in-game console, Enter to run a command, and
backtick or Escape to close it. Commands are case-insensitive.

- `god` toggles invulnerability and heals the character when enabled.
- `give item "stone axe" "1"` adds a known item to your own inventory. Item IDs
  such as `stone-axe` are also accepted. Inventory capacity still applies.
- `whoami` shows your authenticated player ID in multiplayer. Click **Copy Player ID** or run `whoami copy` to copy it.
- `world save` starts a multiplayer world checkpoint. The server log confirms completion.

Single Player permits both cheats. For multiplayer, copy the authenticated IDs
from the in-game console, add them to `adminPlayerIds` in the server's
`server.json`, and restart the server. For one or more admins, use a JSON array
of ID strings.

```json
"adminPlayerIds": ["your-player-id", "second-player-id"]
```

Both bundled launchers read the list from `server.json` on every launch and copy
it into the generated large-world configuration. The
`SURVIVAL_CONSOLE_ADMINS` environment variable also grants access to its listed
IDs. To revoke access, remove the ID from every source where it appears and
restart the server.

Multiplayer god mode ends on disconnect. Single Player god mode ends when
the save is closed. It protects health while the survival meters continue
to change.

The dedicated server creates its initial checkpoint when the world is first
created. After that, checkpoints run every real-time hour or on `world save`.
A manual save restarts the hourly timer. The recovery journal records changes
between checkpoints, including on player disconnect and server shutdown.

New multiplayer survivors start on dry land outside a settlement when a clear site is available. Existing survivors can choose **Near a settlement** on the respawn screen. Home and player-placed respawn points remain available.

## Ship droids and cargo

Press **F8** to open Ship Droids and Hold. Issue orders remotely, even from
another planet in multiplayer. While your ship is landed, assign **Harvest Wood**,
**Mine**, or **Hunt**. Each droid searches within 320 m and gathers until its
cargo is full. After unloading, it repeats the same job. If resources run out, it keeps the partial load and waits for
more. If the hold fills up, it waits aboard for space.

The droids dock at the stern. Walk to the hold in the hangar to move items
between your backpack and the ship. Select **Stop and Recall** to cancel the
job and bring the droid back with its current load. Wait for both droids to
return before taking off or calling your ship. Only the ship owner can issue
orders or transfer cargo.

## Building blueprint

Equip the **Building Blueprint** from the action bar and stand outside on the
planet. Hold **right mouse** to open the radial menu, move the mouse to select
a part, and scroll for more categories. Release to select. Press **R** to
rotate and **left-click** to place the preview. Placement consumes materials
in Survival. You can craft a replacement blueprint for two stone.

