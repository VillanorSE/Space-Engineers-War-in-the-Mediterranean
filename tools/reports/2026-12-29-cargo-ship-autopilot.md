# Cargo ships that collide and run aground

Branch `VillanorSE/cargo-ship-autopilot`, based on `f7872b6`. Local commits only: nothing pushed, nothing copied into the main folder.

## Main causes

1. **Nobody was on lookout.** MES collision avoidance is switched off for cargo ships. The 43 `UseVelocityCollisionEvasion:true` entries belong to planes and warships.
2. **Switching it on would not help.** On a planet, MES 2.77.02 ignores land in this check. For other ships it looks about 60 m ahead of the Remote Control, which sits 80 m behind the bow.
3. **Ships met head-on.** Both directions of a route used the same waypoints. Two routes also share the berth at La Spezia, and two share the one at Toulon.
4. **Damage does throw them off, badly.** When the Remote Control is destroyed, MES stops but the engines stay on. In the test the ship sped up from 12 to 29.5 m/s and sailed on blind. With both gyros gone she kept sailing at normal speed and could not steer.
5. **Two shallow stretches leave little margin.** The routes past 401,15384,25866 and 1365,14345,26426 have about 9.3 m of water on the map; a Golo draws about 6.3 m.

I found no way for a ship to lose her waypoints: MES saves them in the Remote Control.

## What changed

| File (in `WW2-WitM-MES/Data`) | Change |
|---|---|
| `Behavior/Ships/Paths-Nautical.sbc` | The routes from Tripoli, Civitavecchia, Oran and Alexandria now run 400 to 600 m to the right of the outbound ones. Near Oran they do not, because the water beside the route is too shallow. |
| `Scripts/WW2-WarNews/ShipSpawnGuard.cs` | Three first waypoints updated to match. |
| `Scripts/WW2-WarNews/GoloHelm.cs` (new) | The lookout, described below. |
| `Behavior/Ships/Behaviors-CargoShip.sbc` | Only a comment: the old one blamed the sea bed. |

MES has no tag that does this, so I wrote a small server script. It works like this:

- Every 2 seconds it checks 700 m ahead for shallow water, ships and piers. If something is in the way it turns the ship, to the right first, and gives the helm back to MES once she is clear.
- Two ships that meet both turn, and hold the turn until they have passed.
- With no way round, she stops and waits. She also waits outside a berth where another cargo ship is unloading.
- **A damaged Golo** that loses her Remote Control or all gyros stops her engines within about 8 seconds and drifts. If the part works again, she sails on.
- Ships captured by players are left alone.

## What was tested

**Real MES, water, planet and Golos on the test server, 15 ships at once:**

| Case | Lookout off | Lookout on |
|---|---|---|
| Two ships head-on | passed 6 m apart, centre line to centre line | passed 304 m apart |
| Stopped ship near the course | 61 m | 85 m |
| Island 1 | ran into 2.2 m of water and nearly stopped | at least 24.6 m of water |
| Island 3 | stuck | at least 24.9 m of water |
| Remote Control destroyed | sailed off at 29.5 m/s | stopped |
| Gyros destroyed | sailed on at 11.6 m/s | stopped |
| Leaving each of the 6 ports | fine | fine, no false alarm |

A third island (Island 2) turned out not to block the course, so it proves nothing. The first server run also found a fault in my script (it could turn a ship right round); that is fixed and has its own test.

- **setk:** 12 situations on a made-up sea pass, including a bay with no way out, a pier, a taken berth and a captured ship. Deliberately broken versions of the script fail.
- **Map calculation:** all 8 routes run from start to finish without a false alarm for land.
- **Validator:** same result as the unchanged base (4 errors, 230 warnings, all there before).
- **Runbook:** all 8 automatic checks pass (`--only golo`), including a second full server run.

**Not tested**
- A whole voyage on the server. Each ship sailed about 4 minutes.
- Arriving and waiting for a berth with real MES (only in setk).
- Players watching: how smooth the turn looks, and lag.
- Heavy battle damage, such as a flooding ship or one lost propeller.
- This branch together with `npc-despawn` and `pb-cleanup`.

## Test in the game

A world reload is enough. **Cargo ships already at sea keep their old route**, so spawn new ones for step 1.

1. Spawn `/MES.Spawn.OtherNPC.WW2-CargoShip-LaSpezia-Civitavecchia` at La Spezia and `/MES.Spawn.OtherNPC.WW2-CargoShip-Civitavecchia-LaSpezia` at Civitavecchia. They should pass 400 to 600 m apart.
2. Park a large ship about 900 m ahead of a sailing cargo ship. She should turn away within half a minute, pass, and return to her route.
3. Destroy the Remote Control of a sailing cargo ship. Her propellers should stop within about 8 seconds.

## Merging with the other branches

| Shared file | Also changed in | How to merge |
|---|---|---|
| `Paths-Nautical.sbc` | `npc-despawn` | Git merges it by itself. Keep both. |
| `Behaviors-CargoShip.sbc` | `pb-cleanup` (`08788f6`) | Git merges it by itself. Keep both. |
| `ShipSpawnGuard.cs` | `npc-despawn`, `spawn-rates` | Git reports a conflict. Their copy equals the one in `f7872b6`, so take this branch's version, plus the two lines below. |
| `ShipSpawnGuard.cs` | GitHub main, after `f7872b6` | Git merges it by itself. Keep main's two new `DepotBayGuard` lines. |

- This branch starts at `f7872b6`, so none of its files differ from that main. GitHub main has moved on since (now `5b3abd0`); only `ShipSpawnGuard.cs` overlaps.
- `spawn-rates` is already in main and needs no merge.
- **Watch out in `npc-despawn`:** after 3.5 hours it tells a cargo ship to retreat. MES then steers her straight away from the nearest player, off her route and possibly toward land. The lookout does not know about this and is not tested with it.
- That branch also removes a cargo ship that has not moved for 15 minutes with no player near. That suits a ship that is stopped for good.

## Decisions for you

1. **What should a cargo ship without a helm do?** I recommend what is built: stop and drift, then let `npc-despawn` remove her.
2. **The 3.5-hour limit in `npc-despawn`:** I recommend removing the ship when no player is near, instead of the retreat order.
3. **The two shallow stretches (about 9.3 m):** I recommend leaving the routes and watching them. The best detour I found is 6 km off the route and only about 2.5 m deeper. Digging a channel in the planet map is the lasting fix.

Test files in `se-mod-production`: `tests/runbook/2026-12-29-golo-helm.md`, `tools/runbook/checks/golo_helm_server.py`, `tools/headless/probes/in-mes/GoloHelmProbe.cs`, `tools/setestkit/mes/commands/GoloHelmCommands.cs`, `tools/setestkit/mes/scenarios/golo_helm.txt`, and 4 lines in `tools/setestkit/run.py` that skip the new test for branches without the lookout. **They are not committed**, because I was told to commit in this workspace only.

Skills used: se-dev-mes, se-dev, se-dev-mod.
