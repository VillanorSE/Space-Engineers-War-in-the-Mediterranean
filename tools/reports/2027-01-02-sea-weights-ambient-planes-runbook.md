# Sea spawn weights and ambient planes

Runbook file for se-mod-production: copy it to `tests/runbook/2027-01-02-sea-weights-ambient-planes.md`.

## Encounters scripts compile
- action: compile WW2-WitM-MES with the game's rules
- expect: no errors
- check: compile WW2-WitM-MES
- status: auto
- after: reload

## Sea spawns favor the smaller ships
- action: sail through one side's waters for an hour or two at War Level 5 and note each warship that appears
- expect: corvettes and single destroyers are back and common; a carrier, battleship or destroyer pair is about one in five
- check: in-game
- status: open
- after: reload
- where: NPC warship

## An ambient plane over land
- action: on land in Gray territory, type /MES.Spawn.PlanetaryCargoShip.NPC-WW2-Ambient-Gray-Re2000 (again if nothing comes; above War Level 1 about one try in five gives nothing)
- expect: one Re.2000 appears 3 km or more away, high above the ground, and flies without dropping into the hills
- check: in-game
- status: open
- after: reload
- where: plane

## A torpedo plane only over water
- action: at War Level 3 or higher, type /MES.Spawn.PlanetaryCargoShip.NPC-WW2-Ambient-Gray-SM79Torpedo ten times inland, then up to twenty times far out at sea in Gray territory
- expect: nothing inland; one S.79 at sea
- check: in-game
- status: open
- after: reload
- where: plane
