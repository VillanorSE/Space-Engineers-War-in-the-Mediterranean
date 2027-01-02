#!/usr/bin/env python3
"""Share of each ambient warship and ambient plane, per side, War Level and terrain, worked out from the mod's own files.

  python -I tools/check_spawn_shares.py            tables and rule checks (exit 0 all good, 1 a rule is broken)
  python -I tools/check_spawn_shares.py --before   the warship table of the version before this change (git 854831c)

How MES 2.77 picks (Spawning/SpawnGroupManager.cs, SpawnGroupCollection.cs): territory, war level, water, threat and the mod's
own gate are checked first; every group left gets round(Frequency x 10) tickets in one draw. The gate (DynamicSpawnGuard.cs)
rolls once per check: NewestLevelShare of the time only the newest level's groups pass, otherwise only the older ones.
"""
import glob
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA = 'WW2-WitM-MES/Data/'
BEFORE = '854831c' if '--before' in sys.argv else None
SHIPS, PLANES = 'WitM_DynamicShipGate', 'WitM_AmbientPlaneGate'
bad = []


def files(folder):
    if BEFORE:
        return subprocess.run(['git', 'ls-tree', '-r', '--name-only', BEFORE, DATA + folder], cwd=ROOT,
                              capture_output=True, text=True).stdout.split()
    return [os.path.relpath(f, ROOT).replace('\\', '/') for f in glob.glob(os.path.join(ROOT, DATA, folder, '*'))]


def read(path):
    if BEFORE:
        return subprocess.run(['git', 'show', BEFORE + ':' + path], cwd=ROOT, capture_output=True, text=True,
                              encoding='utf-8').stdout
    return open(os.path.join(ROOT, path), encoding='utf-8-sig').read()


def tags(text):
    got = {}
    for k, v in re.findall(r'\[(\w+):([^\]]*)\]', text):
        got.setdefault(k, []).append(v)
    return got


def blocks(folder, kind):
    for f in files(folder):
        for b in re.findall(r'<%s\b.*?</%s>' % (kind, kind), re.sub(r'<!--.*?-->', '', read(f), flags=re.S), re.S):
            yield re.search(r'<SubtypeId>(.*?)<', b)[1], b


conds = {name: tags(b) for name, b in blocks('Spawning/SpawnConditions/', 'EntityComponent')}
groups = []
for name, b in blocks('Spawning/SpawnGroups/', 'SpawnGroup'):
    t = tags(b)
    for c in t.get('SpawnConditionsProfiles', []):
        gate = conds.get(c, {}).get('CustomApiConditions', [''])[0]
        if gate in (SHIPS, PLANES):
            groups.append(dict(name=name, c=conds[c], cond=c, gate=gate, side=t['PersistentConditions'][0].rsplit('-', 1)[1],
                               tickets=round(float(re.search(r'<Frequency>(.*?)<', b)[1]) * 10),
                               prefabs=re.findall(r'Prefab SubtypeId="(.*?)"', b),
                               behaviors=re.findall(r'<Behaviour>(.*?)<', b)))
guard = read(DATA + 'Scripts/WW2-WarNews/DynamicSpawnGuard.cs')
code = dict(re.findall(r'{ "([^"]+)", new ShipMeta\("\w+", "\w+", (\d)\) }', guard))


def const(name):
    hit = re.search(name + r' = ([\d.]+)', guard)
    return float(hit[1]) if hit else 0


NEWEST, CRUISER, DESTROYER = const('NewestLevelShare'), const('CruiserWaterCoverage'), const('DestroyerWaterCoverage')


def number(c, key, default):
    return float(c.get(key, [default])[0])


def level(g):
    return int(number(g['c'], 'CustomSandboxCountersTargets', 1))


def eligible(g, wl, water, threat):
    c = g['c']
    if level(g) > wl or ('WW2-WarLevel5' in c.get('FalseSandboxVariables', []) and wl >= 5):
        return False
    if ('PlanetaryInstallation' in c or 'MustSpawnUnderwater' in c) and water < number(c, 'MinWaterCoverage', 0):
        return False
    return threat or 'UseThreatLevelCheck' not in c


def draw(pool, part, out):
    total = sum(g['tickets'] for g in pool)
    for g in pool:
        out[g['name']] = out.get(g['name'], 0) + part * g['tickets'] / total


def shares(gate, side, wl, water, threat, last):
    """name -> share of spawns, and the share of checks that give nothing"""
    pool = [g for g in groups if g['gate'] == gate and g['side'] == side and eligible(g, wl, water, threat)]
    top, out = min(wl, last), {}
    if not NEWEST or top <= 1:
        draw(pool, 1, out)
        return out, 0
    new, old = [g for g in pool if level(g) >= top], [g for g in pool if level(g) < top]
    p = 0 if gate == SHIPS and water < (CRUISER if wl == 4 else DESTROYER) else NEWEST
    if new:
        draw(new, p, out)
    if old:
        draw(old, 1 - p, out)
    lost = 1 - sum(out.values())
    return {k: v / (1 - lost) for k, v in out.items()}, lost


def short(name):
    return re.sub(r'^NPC-WW2-(Ambient-(Gray|Green)-)?', '', name).replace('_', ' ')


def table(title, gate, side, cases, last):
    """cases: (War Level, water around the player 0-1, enough player threat for carriers and battleships)"""
    print('\n**%s, %s**\n' % (title, side))
    names = sorted((g for g in groups if g['gate'] == gate and g['side'] == side), key=lambda g: (level(g), g['name']))
    by = {g['name']: level(g) for g in names}
    print('| Unlocks at | Name | ' + ' | '.join('WL%d' % c[0] for c in cases) + ' |\n|---|---|' + '---|' * len(cases))
    cols = []
    for wl, water, threat in cases:
        got, lost = shares(gate, side, wl, water, threat, last)
        new = sum(v for k, v in got.items() if by[k] == min(wl, last))
        cols.append((got, new))
        if BEFORE:
            continue
        where = '%s, %s, WL%d: ' % (title, side, wl)
        if lost > 1e-9:
            bad.append(where + '%.0f%% of the checks give nothing' % (100 * lost))
        if wl > 1 and new and not 0.18 <= new <= 0.22:
            bad.append(where + 'the newest level is %.0f%%' % (100 * new))
        bad.extend(where + '%s is rarer than %s' % (short(a), short(b))
                   for a in got for b in got if by[a] < by[b] and got[a] < got[b] - 1e-9)
    for g in names:
        print('| %d | %s | ' % (level(g), short(g['name']))
              + ' | '.join('%.0f%%' % (100 * got[g['name']]) if g['name'] in got else '-' for got, _ in cols) + ' |')
    print('| | **Newest level together** | ' + ' | '.join('**%.0f%%**' % (100 * new) for _, new in cols) + ' |')


for side in ('Gray', 'Green'):
    table('Warships, open water', SHIPS, side, [(w, 1, True) for w in (1, 2, 3, 4, 5)], 5)
    table('Warships, 70% water, or no big player grids near', SHIPS, side, [(4, .7, False), (5, .7, False)], 5)
    table('Warships, 55% water', SHIPS, side, [(w, .55, True) for w in (3, 4, 5)], 5)
if any(g['gate'] == PLANES for g in groups):
    for side in ('Gray', 'Green'):
        table('Planes over land', PLANES, side, [(w, 0, True) for w in (1, 2, 3, 4, 5)], 4)
        table('Planes over water', PLANES, side, [(w, 1, True) for w in (1, 2, 3, 4, 5)], 4)

if not BEFORE:
    ships = [g for g in groups if g['gate'] == SHIPS]
    if len(ships) != len(code):
        bad.append('%d ambient warship groups, %d in DynamicSpawnGuard.cs' % (len(ships), len(code)))
    for g in ships:
        if int(code.get(g['name'], 0)) != level(g):
            bad.append('%s unlocks at %d, DynamicSpawnGuard.cs says %s' % (g['name'], level(g), code.get(g['name'])))
        need = number(g['c'], 'MinWaterCoverage', 0)
        want = CRUISER if level(g) == 4 else DESTROYER if level(g) in (2, 3) or g['name'].endswith('-Pair') else need
        if need != want:
            bad.append('%s needs %s water, DynamicSpawnGuard.cs says %s' % (g['name'], need, want))
    behaviors = ''.join(read(f) for d in ('Behavior/Planes/', 'Behavior/Ships/') for f in files(d))
    for g in groups:
        for p in g['prefabs']:
            path = os.path.join(ROOT, DATA, 'Spawning', 'Prefabs', p + '.sbc')
            if not os.path.isfile(path) or p not in open(path, encoding='utf-8-sig').read(3000):
                bad.append('%s: no prefab %s' % (g['name'], p))
        bad.extend('%s: no behavior %s' % (g['name'], b) for b in g['behaviors'] if '<SubtypeId>%s<' % b not in behaviors)
        if g['gate'] == PLANES:
            if not g['name'].startswith('NPC-WW2-Ambient-%s-' % g['side']) or not g['cond'].endswith('-WL%d' % level(g)):
                bad.append('%s: the gate needs the name NPC-WW2-Ambient-<side>- and a condition ending in -WL<level>' % g['name'])
            if ('Torpedo' in g['name']) != ('MustSpawnUnderwater' in g['c']):
                bad.append('%s: torpedo planes, and only they, need water' % g['name'])
print()
for line in bad:
    print('BAD ' + line)
n = sum(g['gate'] == SHIPS for g in groups)
print('FAIL' if bad else 'PASS: %d ambient warship groups, %d ambient plane groups' % (n, len(groups) - n))
sys.exit(1 if bad else 0)
