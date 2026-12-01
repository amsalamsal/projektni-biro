"""Builds the traffic-sign catalogue from the SketchUp export: ids, names, sizes, pole base and the front view as
coloured regions (outer loops and holes, millimetres, x right / y up, origin at the foot of the pole)."""
import json, math, re, sys, unicodedata
from collections import defaultdict
sys.path.insert(0, __import__('os').path.dirname(__file__))
from signs_map import SIGNS

SRC = '/mnt/user-data/uploads/Desktop/znakovi/izvoz'
OUT = sys.argv[1]
SNAP = 0.5  # mm

def slug(s):
    s = unicodedata.normalize('NFKD', s.replace('đ', 'dj').replace('Đ', 'Dj')).encode('ascii', 'ignore').decode()
    s = re.sub(r'[^a-zA-Z0-9]+', '-', s.lower()).strip('-')
    return s

def aci_name(rgb):
    return rgb

data = {i: json.load(open(f'{SRC}/Znakovi_0{i}.json')) for i in range(1, 8)}

def find(key):
    f, idx = key.split('-')
    d = data[int(f)]
    return d, [s for s in d['signs'] if s['index'] == int(idx)][0]

def loops_from_tris(tris):
    """Boundary of a set of triangles (x, y in mm, snapped): edges used once, chained into closed loops."""
    count = defaultdict(int)
    directed = {}
    for t in tris:
        a = [(round(p[0] / SNAP) * SNAP, round(p[1] / SNAP) * SNAP) for p in t]
        if len(set(a)) < 3:
            continue
        area = (a[1][0] - a[0][0]) * (a[2][1] - a[0][1]) - (a[2][0] - a[0][0]) * (a[1][1] - a[0][1])
        if area < 0:
            a = [a[0], a[2], a[1]]
        for i in range(3):
            u, v = a[i], a[(i + 1) % 3]
            k = (min(u, v), max(u, v))
            count[k] += 1
            directed[k] = (u, v)
    nxt = defaultdict(list)
    for k, c in count.items():
        if c == 1:
            u, v = directed[k]
            nxt[u].append(v)
    loops = []
    used = set()
    for start in list(nxt):
        for first in list(nxt[start]):
            if (start, first) in used:
                continue
            loop = [start]
            u, v = start, first
            ok = True
            while True:
                used.add((u, v))
                if v == start:
                    break
                loop.append(v)
                cands = [w for w in nxt[v] if (v, w) not in used]
                if not cands:
                    ok = False
                    break
                u, v = v, cands[0]
                if len(loop) > 100000:
                    ok = False
                    break
            if ok and len(loop) >= 3:
                loops.append(simplify(loop))
    return [l for l in loops if len(l) >= 3 and abs(area_of(l)) > 1.0]

def area_of(l):
    return sum(l[i][0] * l[(i + 1) % len(l)][1] - l[(i + 1) % len(l)][0] * l[i][1] for i in range(len(l))) / 2

def simplify(l, tol=0.25):
    """Drops points lying (almost) on the line through their neighbours."""
    while len(l) > 3:
        n = len(l)
        drop = None
        for i in range(n):
            a, b, c = l[i - 1], l[i], l[(i + 1) % n]
            cross = (b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1])
            d = math.hypot(c[0] - a[0], c[1] - a[1]) or 1
            if abs(cross) / d < tol:
                drop = i
                break
        if drop is None:
            break
        l = l[:drop] + l[drop + 1:]
    return l

catalog = []
ids = set()
seen = set()
for key, group, name in SIGNS:
    assert key not in seen, key
    seen.add(key)
    d, s = find(key)
    mats = d['materials']
    pts = [p for t in s['tris'] for p in t[0]]
    zmin = min(p[2] for p in pts)
    low = [p for t in s['tris'] for p in t[0] if p[2] < zmin + 0.05]
    bx = (min(p[0] for p in low) + max(p[0] for p in low)) / 2
    by = (min(p[1] for p in low) + max(p[1] for p in low)) / 2
    groups = defaultdict(list)
    for tri, fm, bm, n, layer, path in s['tris']:
        if abs(n[1]) < 0.9:
            continue
        zs = [p[2] for p in tri]
        if max(zs) - min(zs) > 1.0 or min(zs) < zmin + 0.3:
            continue
        m = fm if n[1] < 0 else bm
        rgb = (230, 230, 230) if m < 0 else tuple(mats[m][:3])
        if rgb == (220, 220, 220):
            rgb = (230, 230, 230)
        yplane = round(sum(p[1] for p in tri) / 3, 3)
        groups[(rgb, yplane)].append([((p[0] - bx) * 1000, (p[2] - zmin) * 1000) for p in tri])
    layers = []
    for (rgb, y), tris in sorted(groups.items(), key=lambda kv: -kv[0][1]):
        loops = loops_from_tris(tris)
        if loops:
            layers.append({'rgb': list(rgb), 'loops': [[[int(round(x)), int(round(z))] for x, z in l] for l in loops]})
    allp = [p for l in layers for lp in l['loops'] for p in lp]
    x0, x1 = min(p[0] for p in allp), max(p[0] for p in allp)
    z0, z1 = min(p[1] for p in allp), max(p[1] for p in allp)
    sid = slug(name)
    base = sid
    k = 2
    while sid in ids:
        sid = f'{base}-{k}'
        k += 1
    ids.add(sid)
    tops = [p[2] for p in pts]
    catalog.append({
        'id': sid, 'name': name, 'group': group, 'source': key,
        'base': [round(bx, 4), round(by, 4), round(zmin, 4)],
        'height': round(max(tops) - zmin, 3),
        'face': {'left': x0, 'right': x1, 'bottom': z0, 'top': z1},
        'layers': layers,
    })

json.dump(catalog, open(OUT, 'w'), ensure_ascii=False)
print(len(catalog), 'signs; points', sum(len(lp) for c in catalog for l in c['layers'] for lp in l['loops']))
