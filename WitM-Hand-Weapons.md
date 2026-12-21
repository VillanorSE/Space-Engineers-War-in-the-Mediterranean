# WitM: Hand Weapons

Standalone WW2 Mediterranean small-arms mod for Space Engineers, built for **War in the Mediterranean** (VillanorSE) with **zero mod dependencies**. Every weapon and ammo pack works in any vanilla or modded Space Engineers world.

## Current Roster

### Rifles
- **Carcano M91/38 Rifle (WitM_CarcanoM38)** — 1939 Terni short rifle chambered in 8-round WitM_RifleAmmo clips (60 rpm, 810 m/s, 1,500 m max trajectory, 80 body / 100 headshot damage, vanilla-tuned recoil, and 2.1 s reload). Found in the **Character Weapons** G-menu tab and craftable in Assemblers under **SimpleWeapons** / **EliteWeapons**.
- **Lee-Enfield No. 1 Mk III* Rifle (WitM_LeeEnfieldSMLE)** — 1918 Enfield SMLE service rifle chambered in 8-round WitM_RifleAmmo clips (60 rpm, 810 m/s, 1,500 m max trajectory, 80 body / 100 headshot damage, vanilla-tuned recoil, and 2.1 s reload). Found in the **Character Weapons** G-menu tab and craftable in Assemblers under **SimpleWeapons** / **EliteWeapons**.

### Anti-Tank Rifles
- **Boys AT Rifle Mk I (WitM_BoysAT)** — 1937 British .55 in anti-tank rifle chambered in 5-round WitM_ATRifleAmmo magazines (24 rpm, 900 m/s, 1,800 m max trajectory, 150 body / 200 headshot / 1,000 armor-piercing mass damage, penetrates up to 3 blocks / 4 hit at 1.75 m max depth on small and large grids with 50 energy loss per pierced block, 3.8 s reload, and 16.3 kg mass). Found in the **Character Weapons** G-menu tab, craftable in Assemblers under **SimpleWeapons** / **EliteWeapons** (`24 Iron, 10 Nickel, 6 Silicon, 5 Cobalt`, `10 s`), and sold in MES Manufactory, Port, and Supply stores for `400 SC`.

### Shared Infantry Ammunition
Four standardized ammo types built to be shared across upcoming Italian, French, and British small arms:

| Item | SubtypeId | Capacity | Ballistics (m/s / Range / Health / Head) |
|---|---|---|---|
| **Rifle Ammo** | WitM_RifleAmmo | 8 rd | 810 m/s / 1,500 m / 80 / 100 |
| **SMG Ammo** | WitM_SMGAmmo | 20 rd | 400 m/s / 600 m / 30 / 45 |
| **LMG Ammo** | WitM_LMGAmmo | 30 rd | 780 m/s / 1,400 m / 55 / 75 |
| **AT Rifle Ammo** | WitM_ATRifleAmmo | 5 rd | 900 m/s / 1,800 m / 150 / 200 (1,000 AP mass dmg, multi-block pierce) |

Assembler ammo costs and build times are scaled by total magazine damage against vanilla AutomaticRifleGun_Mag_20rd.

## Local Development Setup

%APPDATA%\SpaceEngineers\Mods\WitM-Hand-Weapons is linked to this repository's WitM-Hand-Weapons/ folder via a Windows Directory Junction, so Space Engineers loads directly from the working tree. Source .blend files, textures, and generation scripts live in VillanorSE/se-mod-production under tools/assets/hand-weapons/carcano/, tools/assets/hand-weapons/lee-enfield/, tools/assets/hand-weapons/boys-at/, and tools/infantry-ammo/.
