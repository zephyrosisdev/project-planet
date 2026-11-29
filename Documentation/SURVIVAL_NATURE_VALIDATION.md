# Survival ecology, recall and default server launcher

Delivery: `survival-7`, protocol 13, server save content 5. Update client and server together. Existing server save contents 1-4 migrate forward; existing world/character IDs remain unchanged. Keep existing server configurations when updating.

## Implemented behavior

- Default `RunServer.bat` uses the same 100x world and test-clock helper as `RunServer-LargeWorld.bat`, preserving its generated world/instance IDs. Numpad +/- selects 1x/2x/4x/8x; startup remains 1x.
- Empty, owned ships beyond the configurable 10 km recall threshold move to a checked 300-600 m approach, then complete normal automatic landing. Ownership, passenger, planet, obstruction and landing checks remain authoritative.
- Deterministic 160 m canonical surface cells populate progressively near on-foot players. Biomes select trees, stumps, mineral nodes, kindling, fruit and vegetables; airless regions generate minerals. Generation and timed depletion/regrowth are persisted in the existing industrial checkpoint/journal.
- Stone axe, pickaxe, knife, hunting rifle, ammunition and cooking recipes use the existing inventory, action bar and UI Toolkit crafting interface. F collects aimed plants; equipped tools/weapons use LMB. Trees leave harvestable stumps; carcasses require a knife. Existing provenance-tagged equipment keeps its identity and harvesting/weapon behavior.
- Deer/rabbits flee; wolves/bears pursue nearby players and attack with bounded cooldowns and obstruction checks. Ship occupants and disconnected players are excluded. Wildlife runs on the authoritative industrial clock in occupied areas; client poses interpolate. Hunting uses server-owned aim, catalogue damage, atomic ammunition receipts and bounded one-second canonical position history.
- Public ecology enters/exits through the existing budgeted spatial subscriptions. Natural collision shapes use canonical CPU geometry. Private inventory remains in authorized state only.
- Twenty-six Blender models (5,629 triangles across the catalogue) are included in `ArtSource/SurvivalNature.blend` and the Resources exports. Scenery renders in instanced batches inside the planet terrain pass, before atmosphere rendering. Shared lightweight directional/ambient shading omits foliage shadow casting. There is no GameObject per natural node; terrain remains on the GPU and headless contact queries remain independent.

## Validation

- 323 domain checks pass, including finite yields, duplicate/cooldown/reach rejection, tool roles, full-inventory atomic rejection, regrowth, predator obstruction/occupancy rules, passive fleeing, ammunition, equip receipts and interrupted-checkpoint recovery.
- 382 standalone headless simulation checks pass. Ecology generation, hunting and collision queries allocate no render meshes/materials/cameras. Existing movement, seats, EVA, camps, stations and recall checks remain included.
- Five conditional runtime compilations pass: Editor, client, server, graphical probe and weather-recording client. Final native builds and archive verification are recorded in `TestResults/Multiplayer/nature-validation.json`.
- Two graphical clients over production Relay with 80 ms injected one-way delay and 20 ms jitter: run `fea46ecb8a45` passes shared plant conservation, tree/stump observation/removal, server-aimed hunting, exactly one rifle round, knife rewards, visible held models and reconnect. The plant plus tree/stump produced 70 wood total; the deer produced 6 meat, 4 hide and 2 bone; 2 of the original 3 rounds remained.
- Server restart and authenticated reconnect: run `585cc3455ba3` retains the same characters, exhausted nodes and exact inventories. Two-player headless prediction/reconnect also passes in `a1fb3c0a859f`; retained inventory/crafting UI checks pass in `8c4765c0b844`.
- Launcher preparation/reuse checks pass without changing the original configuration or generated world IDs (`nature-launcher-checks.json`).

## Standalone comparison

RTX 3070; equivalent flat 12,000,000 m planet, camera and character positions; current adds a synthetic 631-node forest. One explicit 2560x1440 HDRP render per frame with GPU completion fence, co-hosted dedicated server and one headless peer; Editor open. Each run uses 20 seconds warmup and 20 seconds sampling, with no builds or compression during measurement. Baseline `61b3bb1239ea`; current `15ce0bbd03ac`.

| Metric | Archived baseline | Current forest |
|---|---:|---:|
| Client frame median / p95 | 8.364 / 10.238 ms | 9.196 / 12.177 ms |
| Server tick median / p95 | 0.720 / 3.565 ms | 2.780 / 8.695 ms |
| Server simulation rate | 29.951 Hz | 29.929 Hz |
| Snapshot median / p95 | 0.554 / 2.034 ms | 3.076 / 10.717 ms |
| Server send / receive | 48.72 / 10.74 KiB/s | 78.82 / 10.80 KiB/s |
| Server peak working set / observed private | 276.8 / 378.4 MiB | 282.1 / 378.5 MiB |
| Graphical client peak working set / observed private | 921.2 / 2535.7 MiB | 953.7 / 2561.6 MiB |
| Headless peer peak working set / observed private | 210.6 / 344.5 MiB | 213.9 / 350.1 MiB |

The archived baseline predates the camps/EVA milestone, so this comparison does not isolate ecology alone. Server timing/bandwidth windows include admission/disconnect and unequal mean populations (1.493 vs 1.516); these are whole-window observations, not steady-state capacity figures. Memory peaks were sampled at approximately 500 ms intervals. Nested timing phases must not be summed. Earlier diagnostic trials without correctly rendered scenery are excluded.

This limited scene stays below 16.67 ms at client p95. It is not a universal 60 FPS acceptance pass. Crowded hubs, difficult wildlife terrain, major excavation under established props, long-duration balance and physical-keyboard play remain playtest work. The user deferred the 100-player matrix; no full gameplay capacity or cross-shard acceptance is claimed.

![Rendered forest benchmark](../TestResults/Multiplayer/Live/15ce0bbd03ac/client-1.json.world.png)
