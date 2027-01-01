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

## Numbers (`python tools/check_turret_players.py --rule --blueprints <local blueprints>`)
| | before | after |
|---|---|---|
| Turret blocks in prefabs (76 prefabs with turrets) | 499 | 499 |
| Able to target players | 129 | 499 |
| Blocked by the definition | 367 | 0 |
| Saved off | 3 | 0 |
| Turret subtypes used, definition without Characters | 23 | 0 (added at load) |
| Matching local blueprints (20): turret blocks / able to target | 282 / 79 | 282 / 282 |
| Saved switches flipped | | 573 (370 in prefabs, 203 in blueprints) |

Blueprint backup: `%APPDATA%\SpaceEngineers\Blueprints\local-backup-2027-01-01\` (20 folders, original `bp.sbc`).
Not tested in game or compiled: the C# change follows the file's existing patterns but no build tool exists for it here.
