# EVA and neutral camps validation — 2026-11-20

Ready for the two-player development playtest. This is not full production, 100-player, or sharding acceptance.

## Functional checks

- 295 production domain checks; 360 standalone headless checks.
- Editor, Client, Server, GraphicsProbe and WeatherTrace conditional compilation pass.
- Two authenticated Relay clients: movement, matching prediction, visibility and reconnect (`85df759500c9`).
- Graphical UI Toolkit barter, quantity clamp and pointer callbacks (`b8c0d621ba70`): each player paid four stone for one ration; durable shop stock ended at 198 rations and eight stone.
- Pad reservation, automatic landing and launch, with a real observer (`c229d1d3da12`); pilot trajectory HUD initialized. The initial diagnostic spawn was corrected to be within pilot-seat reach; authority reach checks remain intact.
- Open-airlock EVA, inherited orbital velocity, suit thrust and re-entry, observed by a passenger (`80d30f43c70b`).
- Same EVA path with 80 ms injected one-way delay and 20 ms jitter (`530e4e6037e5`); zero hard corrections reported in the owner run.
- Client and server archives: every ZIP entry matches its unpacked file SHA256, and manifest/checksum verification passes.

## Equivalent standalone comparison

Archived survival-5 binaries versus survival-6 from identical copied orbital checkpoints. One graphical 2560×1440 HDRP client with GPU completion fence, one headless peer, co-hosted server, Editor open, five-second warmup and fifteen-second sample, authorized 8x test clock. Actual archived binaries were supplied; the runner's generic baseline-flag description does not describe this invocation.

| Measurement | Before | Current |
|---|---:|---:|
| Client frame median / p95 (ms) | 7.790 / 10.326 | 7.429 / 9.801 |
| Server tick median / p95 (ms) | 12.104 / 18.132 | 13.311 / 18.697 |
| Server wall ticks / second | 29.945 | 29.931 |
| Physics steps / second (8x test clock) | 239.56 | 239.45 |
| Snapshot median / p95 (ms) | 0.736 / 2.044 | 0.988 / 2.203 |
| Server send / receive (KiB/s) | 68.65 / 7.89 | 85.88 / 9.63 |
| Server mean players in metrics window | 1.141 | 1.352 |
| Client peak working set / private (MiB) | 1136.8 / 2787.3 | 1126.6 / 2768.0 |
| Server peak working set / private (MiB) | 304.3 / 400.9 | 393.6 / 524.6 |

The client frame measurement improved in this fixture. Server tick/snapshot cost and observed process memory increased. Server bandwidth windows include different admission populations, so they do not isolate steady-state networking overhead. Unity reports zero process memory on this runtime; the table uses Windows runner measurements, including startup peaks. No long-duration memory stability or general 60 FPS pass is claimed. Crowded camps and real microphone/physical-input behavior still need friend playtesting. Future 100-player capacity and sharding remain unvalidated/deferred.

Raw results: `TestResults/Multiplayer/camps-validation.json`, `camps-package-checks.json`, native log `camps-final-native.log`, and Live runs above. Performance runs: baseline `1dc531cef083`, current `c24f9f5b9ffe`; server metrics live beside the cloned save in `7ffa75194754` and `2c4849f5d17c`.

## Package

`Builds/Playtest-20261120-224837/Client.zip` and `Server.zip`. Protocol 13, content survival-6, multiplayer save content 4. Both players and the server must update. Packaged world IDs retain `friends-survival-100x` / `friends-100x`, scale 100 and capacity two; no existing save was reset. Back up saves before upgrading and use the updated binaries together.

F7 opens camps/pad landing/launch/barter. EVA uses WASD, R/C and Shift; oxygen and owner/invitation checks remain active. `RunServer-LargeWorld.bat` now combines large planets and the test clock; normal `RunServer.bat` runs normal time.
