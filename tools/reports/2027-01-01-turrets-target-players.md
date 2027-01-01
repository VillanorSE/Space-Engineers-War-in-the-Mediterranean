# Turrets that can target players (item 280)

## Cause
1. **Definitions.** WeaponCore shows the "Biologicals" (target players) switch, and lets a turret shoot a character, only if
   the weapon's definition lists `Characters` among its threats. Most Fletcher Armaments naval guns (100 mm, 37 mm, 40 mm,
   20 mm Oerlikon, Type 96, 5-inch, 6- to 16-inch, and so on) list only Grids (plus Projectiles for the light AA). Our own
   130 mm quad did the same. Without `Characters` the switch is hidden and WeaponCore forces it off.
2. **Saved state in the prefabs.** The prefabs and local blueprints were saved with the switch set to off on those guns
   (WeaponCore stores it in each block). Adding `Characters` later does not flip a saved "off".
3. **Not the cause:** MES and RivalAI profiles (no turret target setting is used; `ChangeTurretSettings` is never set, and its
   default is "target characters"), vanilla turret settings (every vanilla-based turret in the prefabs already has
   TargetCharacters on), and server overrides (WeaponCore's server file cannot change the threat list).
   I could not see the live server's `CoreSystemsServer.cfg`.

## Fix
- `SmallTargetSpread.cs` (already forwards other packs' definitions to WeaponCore) now adds `Characters` to every gun turret
  that tracks grids and lacks it. Left out: torpedo tubes, searchlights, turrets whose blocks are all small grid.
- `WitM_130Quad_Mle1932.cs`: `Characters` added in the file itself.
- Prefabs and local blueprints: the saved "off" flipped to "on" on turret blocks only (same byte length).

## Big guns: able to, but switched off (owner's decision)
Guns of 203 mm and up keep `Characters` in their definition, so the switch shows, but it is saved **off** in every prefab
and in the matching NPC and Player blueprints. Calibre from the Fletcher definitions (workshop 2844434226):
`203mm50MLE`, `203mm50NRF`, `OTO203mm53Model1929`, `380mm45MLE`, `OTO381mm`. The next largest in use are 152 mm.
A block with no saved value counts as **on** in WeaponCore (default true), so "off" has to be written in the block. Every
big gun in these prefabs already had an explicit "off", with the current save version (34), so restoring it is enough.
A big gun added to an NPC later, or built fresh, starts **on** until someone switches it off and saves the prefab.

## Numbers (rebased on origin/main 49fbe2f)
| | small guns switched on | big guns off |
|---|---|---|
| 41 prefabs (NPC-WW2 and Player-WW2) | 340 | 30 |
| 20 local blueprints | 189 | 14 |

`python tools/check_turret_players.py --rule --blueprints <local blueprints>` now lists 44 "saved_off" blocks: those are
the big guns, as intended. No turret is blocked by its definition.

Checked: `setk --compile WitM-Block-Weapons` passes; the changed prefabs and blueprints parse as XML, keep their length,
BOM and line endings, and differ from origin/main (blueprints: from the backup) only in that saved switch.
Blueprint backup: `%APPDATA%\SpaceEngineers\Blueprints\local-backup-2027-01-01\` (20 folders, original `bp.sbc`).
Not tested in game.

## Copying into the main folder
`NPC-WW2-` Aquila, Bearn, La_Malouine, Littorio, Strasbourg and Zara differ there from origin/main: they lack the
`GyroOverride` / `TargetAngularVelocity` lines. Copying the whole file would bring those lines back; change only the saved
switches in those six.
