# NPC work combined (2026-12-29)

Branch `VillanorSE/npc-combined`, 28 local commits on top of today's GitHub main (`a1230ff`, with the torpedo and referral changes). Nothing was pushed, published or copied into the main folder.

**In short:** the three jobs and the small changes work together on the test server with the Workshop MES of December 18. The last run passed all 7 automatic checks, and the full golo voyage passed too. I need one decision from you.

## What works

Seen on the dedicated server, unless it says "setk" (the game's code without the game).

- **No scripts, still level.** Warships, golos and trucks stay upright. The Spica is the weak one while she waits without a target: five of them stayed under 4 degrees, but in five other runs she leaned up to 3, 11, 14, 15 and 21 degrees. She never capsized. The one run with main's files gave 5 degrees, too few to say whether this is new.
- **A golo that can't steer** stops and drifts. Her beacon is gone within 90 seconds if the Remote Control or all gyros are destroyed, and after 10 minutes if she only has no power. With no player within 4 km she is removed after 10 minutes. A short power dip does nothing (setk).
- **A stuck golo** is removed after 15 minutes on one spot.
- **Full voyage, La Spezia to Civitavecchia:** 23.4 km in 34 minutes, then 6 minutes of unloading. A second golo waited outside the berth until the first had left, then docked.
- **Going home:** planes after 15 minutes and warships after 30 minutes without damage from a player. A hit at minute 13 gave a plane another full 15 minutes (setk, with a stand-in player). Hits by NPCs and ramming don't count.
- **Buildings:** hangars go after 3 hours, factories after 4.
- **Hangar planes, all 18 types:** engine on, beacon powered, scripts off, no creeping. In 3 hours a plane uses under a fifth of her fuel. If her battery starts empty, filling it takes more, at worst about half the tank (Ba.88).
- **Scripts come back** the first time a player sits in the driver's or pilot's seat of a parked vehicle (setk, also as a dedicated server). Docked neighbours and NPCs are left alone.
- **Server load:** 178 % of one processor core with this branch, 193 % with main, in one 2-minute measurement each. Simulation speed was about 1.0 in both.
- **Logs:** no errors from our mods. Two Workshop mods report errors, on main as well (Thin Wings, Inconvenient Additions Pack).

To save time the tests moved the clean-up clock forward. The real times in the mod are unchanged.

## Found and fixed on the way

1. **Two golos in one berth.** The current carries an unloading golo about 1 m/s out of the berth. After 3 minutes the lookout called the berth free and the next golo sailed in beside her. The next one now waits.
2. **Anchored recon ships at random heights.** MES put the same ship up to 9 m higher or lower from one spawn to the next. Margottini, Le Triomphant, Crispi and Spica now always come up at the depth at which they float. The tide and waves still move the sea up to 3 m around them.
3. **Dead ships hidden by Concealment.** Concealment leaves a hidden ship in the world, so the clean-up still sees and removes her. But a ship that died near a player, and was hidden when the player left, was no longer counted as dead and could stay for good. That is fixed. I tested it in setk with the mark Concealment puts on ships, not with the plugin itself.
4. **Breguet 693:** she has no battery, so MES never started her engine. A small script of ours now does it for every hangar plane.

## Limits you should know

- Vehicles already parked in your world don't get their scripts back by themselves; only newly placed ones do.
- If the Remote Control of a parked vehicle is destroyed, switch her scripts on by hand.
- If a player switches a script on and off again before sitting down for the first time, it comes on once more.
- The turret script (`PB - MART`) on trucks stays off, as before.
- NPCs already in the world keep some old behaviour until they respawn.
- The old standing check `npc_upright.py` now fails. It looks for a levelling script that was removed on purpose.

## Not tested

- The game itself with real players: how it looks, sounds and lags.
- The Concealment plugin itself, and the live Torch server.
- Trucks driving. With no player online MES removes convoy trucks within seconds, so I checked only that they stand upright.
- A voyage on the long routes.

## Check in the game

A world reload is enough. Spawn new NPCs for these.

1. **Hangar:** the engine runs, the beacon shows, the plane does not creep.
2. **Same plane:** capture her and sit in the pilot's seat. Her scripts switch on. Switch one off, get out and in again: it stays off.
3. **Golo:** shoot away her Remote Control. She drifts to a stop and her beacon disappears within about a minute.
4. **Fighter:** follow one for 15 minutes without hitting it. It leaves.
5. **Recon contract with an anchored ship:** she lies at about her normal waterline.

## Decision for you

**Raise the golo time limit from 3.5 to 4 hours?** I recommend yes. Toulon to Alexandria is about 125 km including the way out of port, not 118. At the measured 11.3 m/s that takes 3 h 5 min, plus 6 minutes of unloading. That leaves about 19 minutes for waiting or steering round something. It is one number (`GoloMaxVoyageSeconds` in `NpcCleanupSession.cs`).

## Where the times are

All in `NpcCleanupSession.cs`: `PlaneUndamagedSeconds` (15 min), `WarshipUndamagedSeconds` (30 min), `HangarMaxAgeSeconds` (3 h), `FactoryMaxAgeSeconds` (4 h). The new plane rule replaces the three old fixed 15-minute plane timers. Fighters still break off when their flight is beaten, and recon planes still flee.

## Files to copy

Copy whole files. I compared them with your main folder: every file that exists there is the same as on GitHub, so no work of yours is overwritten. Both mods need publishing.

**`WW2-WitM-Framework/`**

- `Data/EntityComponents_ParkedScripts.sbc` (new)
- `Data/Scripts/WW2-WitM/ParkedScripts/ParkedScriptsSession.cs` (new)

**`WW2-WitM-MES/`**

- `Data/Behavior/Behaviors-Bounty.sbc` (new)
- `Data/Behavior/Depot/Depot-Units.sbc`
- `Data/Behavior/Installations/Behaviors-FactoryPlane-Display.sbc`
- `Data/Behavior/Installations/Behaviors-FactoryVehicle.sbc`
- `Data/Behavior/Installations/Behaviors-GarageVehicle.sbc`
- `Data/Behavior/Installations/Behaviors-HangarPlane.sbc`
- `Data/Behavior/Planes/Behaviors-AirCargo.sbc`
- `Data/Behavior/Planes/Behaviors-CargoPlane.sbc`
- `Data/Behavior/Planes/Behaviors-Fighter.sbc`
- `Data/Behavior/Planes/Behaviors-ReconPatrol.sbc`
- `Data/Behavior/Planes/Behaviors-Strike.sbc`
- `Data/Behavior/Ships/Behaviors-Battleship.sbc`
- `Data/Behavior/Ships/Behaviors-CargoShip.sbc`
- `Data/Behavior/Ships/Behaviors-Carrier.sbc`
- `Data/Behavior/Ships/Behaviors-Corvette.sbc`
- `Data/Behavior/Ships/Behaviors-Cruiser.sbc`
- `Data/Behavior/Ships/Behaviors-Destroyer.sbc`
- `Data/Behavior/Ships/Paths-Nautical.sbc`
- `Data/Behavior/Triggers/CargoPlane/Triggers-AirCargo.sbc`
- `Data/Behavior/Triggers/CargoPlane/Triggers-Destination_Plane.sbc`
- `Data/Behavior/Triggers/Fighters/Triggers-FighterSwitch-Fighter.sbc`
- `Data/Behavior/Triggers/Fighters/Triggers-FlightMorale-Fighter.sbc`
- `Data/Behavior/Triggers/Fighters/Triggers-Formation-Fighter.sbc`
- `Data/Behavior/Triggers/Fighters/Triggers-PatrolSwitch-Fighter.sbc`
- `Data/Behavior/Triggers/Shared/Triggers-LeaveUndamaged.sbc` (new)
- `Data/Behavior/Triggers/Shared/Triggers-PlacedPbsOff.sbc` (new)
- `Data/Behavior/Triggers/Shared/Triggers-ShareAll.sbc`
- `Data/Behavior/Triggers/Ships/Triggers-Sinking.sbc`
- `Data/Behavior/Triggers/Strikes/Triggers-StrikeOrbit.sbc`
- `Data/Scripts/WW2-WarNews/Bounties.cs`
- `Data/Scripts/WW2-WarNews/GoloHelm.cs` (new)
- `Data/Scripts/WW2-WarNews/HangarEngines.cs` (new)
- `Data/Scripts/WW2-WarNews/NpcCleanupSession.cs` (new)
- `Data/Scripts/WW2-WarNews/ReconContracts.cs`
- `Data/Scripts/WW2-WarNews/Scoreboard.cs`
- `Data/Scripts/WW2-WarNews/ShipSpawnGuard.cs`
- `Data/Spawning/SpawnConditions/SpawnConditions-Recon.sbc`
- `Data/Spawning/SpawnGroups/SpawnGroups-Bounty.sbc`
- `Data/Spawning/SpawnGroups/SpawnGroups-Depots.sbc`
- `Data/Spawning/SpawnGroups/SpawnGroups-Recon.sbc`
- the 50 files in `Data/Spawning/Prefabs/` listed below

If there are `.sbcB5` files beside the changed prefabs, move them aside after copying, or the game loads the old version.

## Prefabs changed

Your local blueprints need the same change later. I did not touch them.

- **Scripts emptied, `NPC-WW2-`:** AB41, AB43, Algerie, Aquila, Ba65, Ba88, Bearn, Bougainville, Breguet693, Ca310, Char_B1, Comandante_Margottini, D520, Emile_Bertin, F222, FC20, Fiat626-Convoy, Francesco_Crispi, Gabbiano, Golo_French, Golo_Italian, Ju52, L6_40, La_Malouine, Le_Triomphant, Littorio, Loire130, M13_40, MB210, MS406, P26_40, Panhard178, Potez630, Potez6311, R35, Re2000, Re2001, RenaultAHN-Convoy, Ro43, SM79_Bomber, SM79_Torpedo, Somua_S35, Spica, Strasbourg, Trento, Zara
- **Script blocks given a name:** Player-WW2-Ju52, Player-WW2-RenaultAHN-AA, Player-WW2-V-156-F_Bomber, Player-WW2-V-156-F_Torpedo

## Tests kept for later

In `se-mod-production`, not committed: `tests/runbook/2026-12-29-npc-combined.md`, `tools/runbook/checks/npc_combined_setk.py`, `tools/runbook/checks/npc_combined_server.py`, `tools/headless/probes/in-mes/NpcCombinedProbe.cs`, `tools/setestkit/npccombined/`, and new lines in `tools/setestkit/mes/scenarios/golo_helm.txt`.

Skills used: se-dev, se-dev-mod, se-dev-mes.
