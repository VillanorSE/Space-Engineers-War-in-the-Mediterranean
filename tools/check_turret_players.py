#!/usr/bin/env python3
"""Count turrets that can and cannot target players (characters), in definitions and in prefabs.

Usage: python tools/check_turret_players.py [--root <repo>] [--rule] [--fix-prefabs] [--list]

What it reads
  - every WeaponCore weapon definition (.cs with a Threats list): our own mods in the repo, plus the Workshop mods
    named in $TEMP/wc_threat_files.txt (a list of .cs paths; the script builds it on first run, a few minutes).
  - every prefab .sbc in WW2-WitM-MES/Data/Spawning/Prefabs and WW2-WitM-Framework/Data/Prefab.
  - vanilla-style turrets: the <TargetCharacters> element of the block.
  - WeaponCore turrets: the saved "Biologicals" switch in the block's ModStorage (see wc_prefab_biologicals.py).

--rule        (torpedo tubes, searchlights and small-grid-only guns are left out in both counts) count "after" as if SmallTargetSpread.cs had added Characters to every turret definition
              (the rule the mod applies while it forwards the packs' definitions to WeaponCore).
--fix-prefabs flip a saved Biologicals=false to true, only on blocks of turret subtypes, in place (byte exact).
--list        print one line per turret subtype.
"""
import os, re, sys, glob, base64, collections

root = os.getcwd()
if '--root' in sys.argv:
    root = sys.argv[sys.argv.index('--root') + 1]
RULE = '--rule' in sys.argv
FIX = '--fix-prefabs' in sys.argv
LIST = '--list' in sys.argv
BP = sys.argv[sys.argv.index('--blueprints') + 1] if '--blueprints' in sys.argv else None
BACKUP = sys.argv[sys.argv.index('--backup') + 1] if '--backup' in sys.argv else None

WS = r'C:\Program Files (x86)\Steam\steamapps\workshop\content\244850'
GUID = '75bbb4f5-4fb9-4230-beef-bb79c9811501'
# small grid blocks that share a gun's definition (same list as SmallTargetSpread.cs)
SMALL_HINT = re.compile(r'Small$')

prefab_dirs = [os.path.join(root, 'WW2-WitM-MES', 'Data', 'Spawning', 'Prefabs'),
               os.path.join(root, 'WW2-WitM-Framework', 'Data', 'Prefab')]


# ---------- definitions ----------
def cs_files():
    files = []
    for md in ('WitM-Block-Weapons', 'WW2-WitM-Framework'):
        for dp, dn, fn in os.walk(os.path.join(root, md, 'Data', 'Scripts')):
            files += [os.path.join(dp, f) for f in fn if f.endswith('.cs')]
    lst = os.path.join(os.environ.get('TEMP', '.'), 'wc_threat_files.txt')
    if os.path.exists(lst):
        files += [l.strip() for l in open(lst, encoding='utf-8') if l.strip()]
    else:
        print('note: %s missing, Workshop definitions not read' % lst)
    return files


thr_re = re.compile(r'Threats\s*=\s*new\s*\[\]\s*\{(.*?)\}', re.S)
sid_re = re.compile(r'SubtypeId\s*=\s*"([^"]+)"')
turret_re = re.compile(r'TurretAttached\s*=\s*(true|false)')
part_re = re.compile(r'PartName\s*=\s*"([^"]+)"')
defs = {}  # subtype -> dict
for p in cs_files():
    try:
        if os.path.getsize(p) > 2_000_000:
            continue
        t = open(p, encoding='utf-8-sig', errors='replace').read()
    except OSError:
        continue
    m = thr_re.search(t)
    if not m or 'MountPoints' not in t:
        continue
    code = re.sub(r'//[^\n]*', '', t)  # drop comments
    m = thr_re.search(code)
    if not m:
        continue
    threats = re.findall(r'[A-Za-z]+', m.group(1))
    tm = turret_re.search(code)
    pn = part_re.search(code)
    mod = 'repo' if p.startswith(root) else p.replace(WS + os.sep, '').split(os.sep)[0]
    for sid in sid_re.findall(code):
        if sid in defs and defs[sid]['mod'] == 'repo':
            continue
        defs[sid] = dict(threats=threats, turret=bool(tm and tm.group(1) == 'true'),
                         part=pn.group(1) if pn else '?', mod=mod, file=os.path.basename(p))

# ---------- prefabs ----------
block_re = re.compile(r'<MyObjectBuilder_CubeBlock\b[^>]*?xsi:type="([^"]+)"[^>]*>(.*?)</MyObjectBuilder_CubeBlock>', re.S)
sub_re = re.compile(r'<SubtypeName>([^<]*)</SubtypeName>')
tc_re = re.compile(r'<TargetCharacters>(true|false)</TargetCharacters>')
item_re = re.compile(r'(<Key>' + GUID + r'</Key>\s*<Value>)([^<]*)(</Value>)')


def varint(b, i):
    r = s = 0
    while True:
        c = b[i]; i += 1
        r |= (c & 0x7f) << s; s += 7
        if not c & 0x80:
            return r, i


def fields(b, lo, hi):
    i = lo
    while i < hi:
        tag, i = varint(b, i)
        fn, wt = tag >> 3, tag & 7
        if wt == 0:
            s = i; _, i = varint(b, i); yield fn, s, i
        elif wt == 2:
            ln, i = varint(b, i); yield fn, i, i + ln; i += ln
        elif wt == 1:
            yield fn, i, i + 8; i += 8
        elif wt == 5:
            yield fn, i, i + 4; i += 4
        else:
            raise ValueError(wt)


def find(b, lo, hi, fn):
    for f, s, e in fields(b, lo, hi):
        if f == fn:
            return s, e


def saved_bio(b):
    """'true' | 'false' | 'absent' (= default true) | 'n/a' (no WeaponCore repo) ; and byte offset."""
    r = find(b, 0, len(b), 1999)
    if not r: return 'n/a', None
    r = find(b, r[0], r[1], 2)
    if not r: return 'n/a', None
    r = find(b, r[0], r[1], 2)
    if not r: return 'absent', None
    r = find(b, r[0], r[1], 6)
    if not r: return 'absent', None
    r = find(b, r[0], r[1], 10)
    if not r: return 'absent', None
    return ('true' if b[r[0]] else 'false'), r[0]


per = collections.defaultdict(collections.Counter)
tot = collections.Counter()
files = []
for d in prefab_dirs:
    files += glob.glob(os.path.join(d, '*.sbc'))
nprefab = len(files)
bpfiles = 0
if BP:
    for f in list(files):
        cand = os.path.join(BP, os.path.splitext(os.path.basename(f))[0], 'bp.sbc')
        if os.path.exists(cand):
            files.append(cand); bpfiles += 1
changed = 0
flipped = [0]
b5n = [0]
prefabs_with_turret = set()
prefabs_blocked = set()
for f in files:
    raw = open(f, 'rb').read()
    t = raw.decode('utf-8-sig')
    bom = raw.startswith(b'\xef\xbb\xbf')

    def visit(m):
        inner = m.group(2)
        nb = visit_inner(m)
        if nb == inner:
            return m.group(0)
        a, b = m.start(2) - m.start(0), m.end(2) - m.start(0)
        return m.group(0)[:a] + nb + m.group(0)[b:]

    def visit_inner(m):
        typ, body = m.group(1), m.group(2)
        sub = (sub_re.search(body) or [None, '?'])[1] if sub_re.search(body) else '?'
        tc = tc_re.search(body)
        it = item_re.search(body)
        d = defs.get(sub)
        kind = None
        if d and d['turret'] and 'Searchlight' not in sub and not d['part'].startswith('Mk-15') and 'Grids' in d['threats']:
            kind = 'wc'
        elif tc and 'Searchlight' not in typ and 'TurretControl' not in typ:
            kind = 'vanilla'
        if kind is None:
            return body
        if kind == 'wc':
            st = 'n/a'
            if it:
                b = bytearray(base64.b64decode(it.group(2)))
                st, off = saved_bio(b)
            else:
                off = None
            can_def = ('Characters' in d['threats']) or (RULE and not SMALL_HINT.search(sub))
            if not can_def:
                state = 'definition_blocks'
            elif st == 'false':
                state = 'saved_off'
            else:
                state = 'ok'
            if FIX and st == 'false' and can_def:
                b[off] = 1
                body = body[:it.start(2)] + base64.b64encode(bytes(b)).decode() + body[it.end(2):]
                nchg_list.append(1)
                flipped[0] += 1
        else:
            state = 'ok' if tc.group(1) == 'true' else 'saved_off'
        per[(kind, sub)][state] += 1
        tot[(kind, state)] += 1
        prefabs_with_turret.add(os.path.basename(f))
        if state != 'ok':
            prefabs_blocked.add(os.path.basename(f))
        return body

    nchg_list = []
    new = block_re.sub(visit, t)
    if FIX and nchg_list:
        data = new.encode('utf-8')
        if bom:
            data = b'\xef\xbb\xbf' + data
        # keep line endings exactly: re-read raw text without newline translation
        if BACKUP:
            import shutil
            dst = os.path.join(BACKUP, os.path.basename(os.path.dirname(f)) if os.path.basename(f) == 'bp.sbc' else 'prefabs', os.path.basename(f))
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            shutil.copy2(f, dst)
        open(f, 'wb').write(data)
        b5 = f + 'B5'
        if os.path.exists(b5):
            os.remove(b5); b5n[0] += 1
        changed += 1

print('mode:', 'after the rule' if RULE else 'as the files are now', '| weapon definitions read:', len(defs),
      '| prefab files:', nprefab, '| matching local blueprints:', bpfiles)
print()
print('%-8s %-42s %-6s %s' % ('kind', 'turret block subtype', 'blocks', 'states (ok = can target players; '
      'definition_blocks = definition lacks Characters; saved_off = switch saved off)'))
if LIST or True:
    for (kind, sub), c in sorted(per.items()):
        if LIST or c.get('definition_blocks') or c.get('saved_off'):
            d = defs.get(sub, {})
            print('%-8s %-42s %-6d %s  [%s]' % (kind, sub, sum(c.values()), dict(c), d.get('mod', '')))
print()
n = sum(tot.values())
ok = sum(v for (k, s), v in tot.items() if s == 'ok')
print('TURRET BLOCKS in prefabs: %d   able to target players: %d   blocked by definition: %d   switch saved off: %d'
      % (n, ok, sum(v for (k, s), v in tot.items() if s == 'definition_blocks'),
         sum(v for (k, s), v in tot.items() if s == 'saved_off')))
print('PREFABS with a turret: %d   with at least one blocked turret: %d' % (len(prefabs_with_turret), len(prefabs_blocked)))
tsubs = {s for (k, s) in per}
nd = [s for s in tsubs if 'Characters' not in defs.get(s, {}).get('threats', ['Characters'])]
print('TURRET SUBTYPES used in prefabs: %d   definitions without Characters: %d' % (len(tsubs), len(nd)))
# all turret definitions (used or not)
allt = [(s, d) for s, d in defs.items() if d['turret']]
miss = [(s, d) for s, d in allt if 'Characters' not in d['threats']]
print('TURRET DEFINITIONS found (block subtypes): %d   without Characters: %d' % (len(allt), len(miss)))
if FIX:
    print('files changed (prefabs + blueprints):', changed, '| .sbcB5 deleted:', b5n[0])
    print('blocks flipped:', flipped[0])
