# War in the Mediterranean: mod list

Add the mods in **Required** and **World rules** to your world (the official world already has them). Each one brings
in its own requirements, listed under **Pulled in automatically**, so you don't add those yourself.

## Required

| Mod | Workshop ID | What it does here |
|---|---|---|
| WW2-WitM-MES | 3793633400 | The encounters: ships, aircraft, ground vehicles, ports, airfields, garages and hangars. Brings in the Framework, WitM-Block-Weapons and every weapon and part pack the vehicles use. |
| WW2-WitM-Planet | 3788435958 | The Mediterranean planet with its historic locations and roads. |
| Fletcher Armaments [Weaponcore Edition] | 2844434226 | Naval guns on the warships. |
| (IAP) Inconvenient Additions Pack | 2883075089 | Blocks used by several vehicles. |
| ModAdjusterV2 | 3017795356 | Applies the Framework's tech costs (military components for weapons, propellers, wheels). |
| AiEnabled | 2596208372 | Bot crews. |

## World rules (part of the scenario)

| Mod | Workshop ID | What it does here |
|---|---|---|
| Suppress Vanilla Cargo Ships | 888457124 | No vanilla cargo ships. |
| Suppress Vanilla Encounters | 888457381 | No vanilla space/planet encounters. |
| Suppress Vanilla Planetary Installations | 3796756949 | No vanilla planetary installations. |
| Hostile Takeover | 2694751775 | Hacking and taking over grids. |
| Block Restrictions | 2053202808 | Keeps out-of-period blocks out of the G-menu. |
| Relative Top Speed | 1359618037 | Raises the speed cap to 150 m/s; Ship Core then gives each class its own top speed. In the world's `RelativeTopSpeed.cfg` set `SpeedLimit` and `RemoteControlSpeedLimit` to 150, LargeGrid `MaxBoostSpeed` to 120, and SmallGrid `MaxBoostSpeed` 150 and `ResistanceMultiplier` 0.04. |
| AllianceRepHelper | 3660799548 | Pick your side: a faction leader types `/alliance GRAY` or `/alliance GREEN` to ally with one side and become the other's enemy. New player factions start hostile to both. |
| Gauge's Grid Garage | 1893742731 | Players store their ships in a Grid Garage block and bring them back later. A save without it still works; the Littorio and Zara prefabs just lose the block. |

## Optional (nice for the scenario, not required)

Disabled Collision Damage - Vehicles & Players (3252194102), Resource Nodes Filters (3422654770), Pipelines
(2499720849), VAP - Vehicles Addon Pack (3409154935), AE NPC Dummies - Interactable NPC Blocks (2289675817).
Aerodynamic Control Surfaces (800500312) if you want Draygo's movable surfaces on planes you build; WitM planes steer by
gyro and don't use them.

Quality of life: Build Info (514062285), HUD Compass (1469072169), Colorful Icons (801185519), Edge Be Gone!
(2042716312), Screen Gunk Be Gone! (1289657379), AutoCloseDoors (1843256487), GV Inventory Sorter/Assembly Quota (3082595868).

## Pulled in automatically

WW2-WitM-Framework, WitM-Block-Weapons (3852211496; the glazed plane turrets, Breda 20/65 and 38, SA 18 and 130 mm quad;
it must load before the Framework and MES), WitM-Hand-Weapons (3850975169), Modular Encounters Systems, WeaponCore 3.0, Water Mod, Ship Core Framework, [CAP] Consty's Aircraft
Pack, Consty Aircraft Pack - Ordnance, Thin Wings Plane Parts & Control Surfaces, Plane Parts, Aerodynamic Control
Surface Mod Component, Carrier Landing - Arrestor Cable and Tailhook, Boat Parts, AQD - Armor Expansion,
ArmourEssentials, SETB Community Tank Parts, KONTAKT Ground Systems, Yakobe's Machinations, Terran Titans - Naval Blocks,
Terran Titans - Naval Advanced Systems, Terran Titans - WW2 Weapons Pack, Scope Framework, Definition Extension API,
[Mexpex] Thruster FX Framework, Text HUD API, Fix LCD support, Camera Panning, Bot_spawner (RobotBots).

Load order for the gun sounds: to hear the guns of Fletcher Armaments, Consty Aircraft Pack - Ordnance, KONTAKT Ground Systems,
Yakobe's Machinations and Terran Titans - WW2 Weapons Pack a second after the flash from afar, add those five and
WW2-WitM-Framework to your world yourself, with the Framework above all five on the mod screen (it then loads after them).
