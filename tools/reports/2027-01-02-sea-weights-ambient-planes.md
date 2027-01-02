# Sea spawns favor smaller ships, and planes now spawn on their own

**In short:** at every war level, the ships that level unlocks are now about 20% of ambient sea spawns; the rest are older,
mostly smaller ships. Combat planes now appear near players over land and sea, on the side that holds the territory, with the same 20% rule.
On a test server both parts worked. Not seen yet: planes leaving when nobody is near, and the whole thing with real players.

Nothing is pushed and nothing is in your main folder. Branch `VillanorSE/sea-weights-ambient-planes`.

## 1. Ships at sea

Share of ambient warships in open water, before → after:

| Gray ship | Unlocks at | WL1 | WL2 | WL3 | WL4 | WL5 |
|---|---|---|---|---|---|---|
| Gabbiano (corvette) | 1 | 100 → 100% | 33 → 80% | 25 → 31% | 17 → 25% | 0 → 20% |
| Crispi, Spica (each) | 2 | | 33 → 10% | 25 → 25% | 17 → 20% | 0 → 16% |
| Margottini | 3 | | | 25 → 20% | 17 → 15% | 0 → 12% |
| Trento, Zara (each) | 4 | | | | 17 → 10% | 14 → 8% |
| Aquila, Littorio, three destroyer pairs (each) | 5 | | | | | 14 → 4% |
| **Newest level together** | | **100 → 100%** | **67 → 20%** | **25 → 20%** | **33 → 20%** | **71 → 20%** |

| Green ship | Unlocks at | WL1 | WL2 | WL3 | WL4 | WL5 |
|---|---|---|---|---|---|---|
| La Malouine (corvette) | 1 | 100 → 100% | 50 → 80% | 33 → 44% | 20 → 33% | 0 → 25% |
| Bougainville | 2 | | 50 → 20% | 33 → 36% | 20 → 27% | 0 → 20% |
| Le Triomphant | 3 | | | 33 → 20% | 20 → 20% | 0 → 15% |
| Algerie, Emile Bertin (each) | 4 | | | | 20 → 10% | 17 → 10% |
| Bearn, Strasbourg, two destroyer pairs (each) | 5 | | | | | 17 → 5% |
| **Newest level together** | | **100 → 100%** | **50 → 20%** | **33 → 20%** | **40 → 20%** | **67 → 20%** |

- **Where carriers and battleships can't come** (under 85% water, or no big player ships or bases near): the destroyer pairs
  take the whole 20% at WL5. Each pair is then 7% (Gray) or 10% (Green). The older ships keep their shares.
- **Narrow water, about half sea:** cruisers never come there. So at WL4 nothing new appears and the older ships share 100%.
  At WL5 the pairs are the 20%.
- **Close to shore,** land sites and wrecks still compete in the same draw, as before. The shares above are among ships only.
- **How it works:** MES only has fixed weights, and no fixed set gives 20% at every level. So each spawn check first rolls
  once in the existing spawn guard: one time in five only the newest level may come, otherwise only the older ones.
- The limits are unchanged (2 ships near a player, same cooldowns). Escorts, raids, convoys and bounties are untouched.

## 2. Ambient planes

Every plane uses an existing prefab and its existing behavior.

| War level | Gray | Green | Where |
|---|---|---|---|
| 1 | Re.2000 | MS.406 | land and water |
| 2 | Re.2001, Ba.65, Ba.88, Ro.43 | D.520, Breguet 693, Loire 130 | land and water |
| 3 | FC.20, S.79 bomber | Potez 630, MB.210, V-156-F bomber | land and water |
| 3 | S.79 torpedo | V-156-F torpedo | water only (65% sea around the player) |
| 4 | flights of Re.2000 and Re.2001, pairs of Ba.65 and Ba.88 | flights of MS.406 and D.520 | land and water |

WL5 adds no plane, so it uses WL4's shares. Shares over water (over land they are nearly the same, without torpedo planes):

| Unlocked at | WL1 | WL2 | WL3 | WL4 and WL5 |
|---|---|---|---|---|
| Level 1 | 100% | 80% | 19% Gray, 20% Green | 12% Gray, 10% Green |
| Level 2 (together) | | 20% | 61% Gray, 60% Green | 39% Gray, 30% Green |
| Level 3 (together) | | | 20% | 29% Gray, 40% Green |
| Level 4 (together) | | | | 20% |

**Limits**, all in one place next to the ship limits in `DynamicSpawnGuard.cs`:
- One ambient plane group within 15 km of a player. A flight or pair counts as one group.
- At least 20 minutes between two, per area (20 km) and per player.
- Never within 3 km of any player. They appear 3 to 5 km away and already flying, so never on an installation.
- They don't count toward the 2-warship limit.

**Height:** MES places them 1,200 to 1,900 m above the ground or sea (live settings) and refuses a path that passes lower than
900 m over a mountain. After that they fly as their normal behavior does.

**Leaving:** they go after 3 minutes with every online player more than 8 km away. If the server is empty, the existing cleanup sends them
home after 15 minutes. Downed planes are cleared like any other NPC plane.

**Live server settings:** no change needed. MES tries this spawn type every 13 to 17 minutes per player. Ambient planes share
that timer with the recon patrols and base strikes, and its limit of 2 within 20 km. So expect somewhat fewer recon patrols.

**Floatplanes (added at your request):** the Ro.43 and Loire 130 use the same fighter behavior as the others, which holds them
600 to 1,000 m above ground or sea, so they come over land and water. The Ro.43 has only its tail gun: it makes attack runs but
does little damage. To keep older planes at least as common as the Green flights, all Green planes of levels 1 to 3 now have equal weight.

## 3. What was tested

**Test server, about 13 minutes of flight, 19 of 20 checks passed:**
- Newest level's share over 400 spawn checks per war level: ships 18.5 to 20%, planes 19 to 22% (100% at WL1).
- Over land: a Gray flight of three Re.2000s spawned by the normal MES rules, 1,500 m up and 4.4 km away. It flew 51 km in
  12 minutes and was never below 380 m above the ground.
- Over water: a Green V-156-F torpedo plane spawned 1,900 m up and 5.1 km away. It flew 48 km and was never below 566 m.
- A torpedo plane was refused over land 40 times out of 40. A second plane was refused 120 out of 120. Warships were still allowed.
- Floatplanes, in a second run of 5 minutes, all 5 checks passed: a Ro.43 and a Loire 130 each spawned over land by the normal MES
  rules and flew 20 km. The Ro.43 was never below 655 m and the Loire 130 never below 555 m. The Ro.43 also crossed the sea for
  52 seconds; the Loire 130 stayed over land the whole time.
- **The failed check:** the planes had not left after 12 minutes. The test server has no players, and MES's 3-minute
  rule needs at least one player online, far away. The 15-minute cleanup hadn't come due. I read both rules in the code but
  did not see either happen, so step 5 below checks it.

**File checks, all passed:** the scripts compile with the game's rules, the mod lints with 0 errors, the spawn-guard simulation
passes, and every prefab, behavior and condition named exists. `tools/check_spawn_shares.py` computes the shares from the real files.

**Not tested:** real players, combat, several players near each other (the 3 km rule for a second player), and the runbook
runner. The runner needs a file in se-mod-production, which was outside this job. The file is ready beside this report:
`2027-01-02-sea-weights-ambient-planes-runbook.md`, to copy to `tests/runbook/2027-01-02-sea-weights-ambient-planes.md`.

## 4. Test in game

Use a test world. A world reload is enough; no game restart. You need to be an admin.
To read the war level: `/MES.Debug.ChangeCounter.WarLevel.0`. To raise it: `/MES.Debug.ChangeCounter.WarActivity.100`, wait
a minute, read it again, and repeat until it is where you want it.

Repeat a spawn command if nothing comes: the one-in-five roll applies to commands too. After a plane appears, no other comes for
20 minutes; a world reload clears that wait.

1. **Plane over land.** On land in Gray territory: `/MES.Spawn.PlanetaryCargoShip.NPC-WW2-Ambient-Gray-Re2000`.
   Expect one Re.2000 at least 3 km away, high up, that doesn't drop into the hills.
2. **No second plane.** Right after, type `/MES.Spawn.PlanetaryCargoShip.NPC-WW2-Ambient-Gray-Re2000` five more times. Expect nothing.
3. **Torpedo plane.** Reload. At WL3 or higher, type `/MES.Spawn.PlanetaryCargoShip.NPC-WW2-Ambient-Gray-SM79Torpedo` ten
   times inland: expect nothing. Then far out at sea in Gray waters, up to twenty times: expect one S.79.
4. **Corvettes at WL5.** At WL5, far out at sea in Gray waters: `/MES.Spawn.PlanetaryInstallation.NPC-WW2-Gabbiano`.
   Expect a corvette within a few tries. Before this change it never came at WL5.
5. **Leaving.** With a plane up, move more than 8 km away from it (it also flies, so go 15 km) and wait 4 minutes. Expect it gone.

## 5. Files to copy into the main folder

All under `WW2-WitM-MES\Data\`. When I compared them, your main folder's copies of the six changed files matched the version I started from,
so whole files can be copied over. `Scoreboard.cs`, `PlayerKills.cs` and the prefabs are not touched.

Changed:
- `Scripts\WW2-WarNews\DynamicSpawnGuard.cs`
- `Spawning\SpawnConditions\SpawnConditions-Ships.sbc`
- `Spawning\SpawnGroups\SpawnGroups-Ships-Destroyers.sbc`
- `Spawning\SpawnGroups\SpawnGroups-Ships-Cruisers.sbc`
- `Spawning\SpawnGroups\SpawnGroups-Ships-Carriers.sbc`
- `Spawning\SpawnGroups\SpawnGroups-Ships-Battleships.sbc`

New:
- `Spawning\SpawnConditions\SpawnConditions-AmbientPlanes.sbc`
- `Spawning\SpawnGroups\SpawnGroups-Planes-Ambient.sbc`

Copy all eight together: the guard and the spawn files depend on each other.

Skills used: se-dev-mes, se-dev-mod
