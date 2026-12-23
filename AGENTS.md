# WW2-WitM agent rules

## Required skills

Load with the Skill tool before you read or edit what a skill covers, follow-ups included.

**Baseline** (load first for any content task; not for typos, README, CI or git housekeeping): `se-dev`, `se-dev-mod`.

**Triggers** (load only the ones your task hits):

| When you read or edit | Load |
|---|---|
| `WW2-WitM-MES/` | `se-dev-mes` |
| `WW2-WitM-Framework/Data/Scripts/WW2-WitM/WeaponCore/` or `WW2-WitM-Framework/Data/WitM_Weapons/` | `se-dev-weaponcore` |
| Ship Core config: `ShipCoreConfig_*.xml`, `Cores/` and `CubeBlocks/CubeBlocks_ShipCores.sbc` in `WW2-WitM-Framework/Data/` | `se-dev-shipcore` |
| `WW2-WitM-Framework/Data/BlockRestrictions.sbc` | `se-dev-blockrestrictions` |
| Faction reputation, including `WW2-WitM-Framework/Data/Reputation/` and MES reputation actions | `se-dev-reputation` |
| `WitM-Characters/`, or models in any mod | `se-dev-seut` and `wwii-se-assets` |
| Game engine code (lookups) | `se-dev-game-code` |
| Text players or the public read | `elements-of-style` |

## Test before you ask

Every change gets a runbook file before the owner is asked to look at it: `tests/runbook/YYYY-MM-DD-<change>.md` in
se-mod-production (one file per change; format in that folder's `README.md`). Automate each check setk or a script can
judge; mark `in-game` only what needs eyes or hands. Then run, from se-mod-production,
`python -I tools/runbook/run.py --product <your workspace> --only <change>`. Ask the owner only when it exits 0, and
hand over the in-game lines it prints.
