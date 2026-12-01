"""signs.json (metadata) + lica.json (SketchUp faces) -> catalogue with the front view as coloured faces."""
import json, sys
meta = {c['id']: c for c in json.load(open(sys.argv[1]))}
faces = {f['id']: f['faces'] for f in json.load(open(sys.argv[2]))}

def area(l):
    return abs(sum(l[i][0] * l[(i + 1) % len(l)][2] - l[(i + 1) % len(l)][0] * l[i][2] for i in range(len(l))) / 2)

out = []
for sid, c in meta.items():
    fs = faces[sid]
    plate = [f for f in fs if abs(f['ny']) > 0.999 and area(f['loops'][0]) > 0.005]
    zb = min(p[2] for f in plate for p in f['loops'][0])
    keep = []
    for f in fs:
        if abs(f['ny']) < 0.95:
            continue
        zs = [p[2] for p in f['loops'][0]]
        if max(zs) < zb + 0.005 or min(zs) < zb - 0.005:
            continue  # the post below the plate (and the part of it behind the plate's lower edge)
        y = sum(p[1] for p in f['loops'][0]) / len(f['loops'][0])
        keep.append((-y, -area(f['loops'][0]), f))
    keep.sort(key=lambda k: (round(k[0], 3), k[1]))
    layers = []
    for _, _, f in keep:
        rgb = f['rgb'] or [255, 255, 255]
        if rgb == [220, 220, 220]:
            rgb = [255, 255, 255]  # the models' light grey stands for the white of the sign
        loops = [[[int(round(p[0] * 1000)), int(round(p[2] * 1000))] for p in l] for l in f['loops']]
        loops = [l for l in loops if len(l) >= 3]
        if not loops:
            continue
        if layers and layers[-1]['rgb'] == rgb:
            layers[-1]['faces'].append(loops)
        else:
            layers.append({'rgb': rgb, 'faces': [loops]})
    pts = [p for l in layers for f in l['faces'] for p in f[0]]
    out.append({
        'id': sid, 'name': c['name'], 'group': c['group'],
        'height': c['height'],
        'face': {'left': min(p[0] for p in pts), 'right': max(p[0] for p in pts), 'bottom': min(p[1] for p in pts), 'top': max(p[1] for p in pts)},
        'layers': layers,
    })
groups = [
    {'id': 'opasnost', 'name': 'Znakovi opasnosti'},
    {'id': 'naredbe', 'name': 'Znakovi izričitih naredbi'},
    {'id': 'obavjestenja', 'name': 'Znakovi obavještenja'},
    {'id': 'putokazi', 'name': 'Putokazi i table'},
]
order = {g['id']: i for i, g in enumerate(groups)}
out.sort(key=lambda c: order[c['group']])  # stable: the order of signs_map within a group
doc = {
    '$comment': 'Saobraćajni znakovi iz SketchUp modela korisnika (Desktop/znakovi). face/layers: pogled sprijeda u mm, x od osi stupa, y od tla; slojevi se crtaju redom (prvo zadnji). Modeli: sketchup Assets/Traffic/road.traffic_sign/znakovi/<id>.skp. Generiše se: tools/traffic_signs.py.',
    'version': 1,
    'groups': groups,
    'signs': out,
}
with open(sys.argv[3], 'w', encoding='utf-8') as f:
    f.write('{\n')
    keys = list(doc)
    for k in keys[:-1]:
        f.write(json.dumps(k) + ': ' + json.dumps(doc[k], ensure_ascii=False) + ',\n')
    f.write('"signs": [\n' + ',\n'.join(json.dumps(c, ensure_ascii=False, separators=(',', ':')) for c in out) + '\n]\n}\n')
print(len(out), sum(len(f[0]) + sum(len(h) for h in f[1:]) for c in out for l in c['layers'] for f in l['faces']), 'points')
