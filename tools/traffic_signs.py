"""Keeps the traffic-sign choice in the catalogue in step with shared/catalog/traffic-signs.json.

    python3 tools/traffic_signs.py          # writes the options of road.traffic_sign / signCode and their labels
    python3 tools/traffic_signs.py --check  # exit code 1 when something is out of step (used by the tests)

traffic-signs.json itself comes from the user's SketchUp models (Desktop/znakovi): every sign has an id, a name, a
group and its front view as coloured faces; the matching model is
sketchup-site-design-pro/src/pb_site_design_pro/Assets/Traffic/road.traffic_sign/znakovi/<id>.skp.
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
CAT = ROOT / "shared" / "catalog"
MODELS = ROOT / "sketchup-site-design-pro" / "src" / "pb_site_design_pro" / "Assets" / "Traffic" / "road.traffic_sign" / "znakovi"
TYPE_ID = "road.traffic_sign"
KEY = "signCode"


def signs():
    return json.loads((CAT / "traffic-signs.json").read_text(encoding="utf-8"))["signs"]


def parameters(items):
    return [
        {"key": KEY, "label": "Znak", "type": "enum", "options": ["none"] + [s["id"] for s in items], "default": "none",
         "group": "Znak", "labelEn": "Sign", "groupEn": "Sign"},
        {"key": "iconSize", "label": "Veličina slike znaka u tlocrtu", "type": "length", "default": 1.2, "min": 0.2, "max": 10,
         "group": "Znak", "labelEn": "Size of the sign picture in plan", "groupEn": "Sign"},
    ]


def main():
    check = "--check" in sys.argv
    items = signs()
    problems = []
    ids = [s["id"] for s in items]
    if len(ids) != len(set(ids)):
        problems.append("ponovljen id znaka")
    for s in items:
        if not re.fullmatch(r"[a-z0-9-]+", s["id"]):
            problems.append("neispravan id: " + s["id"])
        if not (MODELS / (s["id"] + ".skp")).is_file():
            problems.append("nema modela: " + s["id"] + ".skp")

    types_path = CAT / "element-types.json"
    text = types_path.read_text(encoding="utf-8")
    line = next(l for l in text.splitlines() if '"id": "' + TYPE_ID + '"' in l)
    entry = json.loads(line.strip().rstrip(","))
    wanted = parameters(items)
    keys = {p["key"] for p in wanted}
    params = [p for p in entry.get("parameters", []) if p["key"] not in keys] + wanted
    entry_new = {k: v for k, v in entry.items() if k != "parameters"}
    # keep the usual key order: parameters before defaults
    ordered = {}
    for k, v in entry_new.items():
        if k == "defaults":
            ordered["parameters"] = params
        ordered[k] = v
    if "parameters" not in ordered:
        ordered["parameters"] = params
    new_line = line[: len(line) - len(line.lstrip())] + json.dumps(ordered, ensure_ascii=False).replace('{"', '{ "').replace('"}', '" }').replace('", "', '", "') + ("," if line.rstrip().endswith(",") else "")
    if entry.get("parameters") != params:
        problems.append("element-types.json: opcije znaka nisu ažurne")
        text = text.replace(line, new_line)

    builders_path = CAT / "builders.json"
    builders = builders_path.read_text(encoding="utf-8")
    labels = json.loads(builders)["optionLabels"]
    missing = {s["id"]: s["name"] for s in items if labels.get(s["id"]) != s["name"]}
    if missing:
        problems.append("builders.json: nazivi znakova nisu ažurni (%d)" % len(missing))
        body = builders.rstrip()
        assert body.endswith("}\n}") or body.endswith("}\r\n}") or body.endswith("}")
        head, tail = builders.rsplit("}", 2)[0], "}\n}\n"
        lines = [l for l in head.rstrip().splitlines()]
        known = {k for k in labels}
        add = [f'    {json.dumps(k)}: {json.dumps(v, ensure_ascii=False)}' for k, v in missing.items() if k not in known]
        for k, v in missing.items():
            if k in known:
                lines = [re.sub(r'^(\s*' + re.escape(json.dumps(k)) + r': ).*?(,?)$', lambda m: m.group(1) + json.dumps(v, ensure_ascii=False) + m.group(2), l) for l in lines]
        if add:
            lines[-1] = lines[-1].rstrip(",") + ","
            lines += [a + "," for a in add[:-1]] + [add[-1]]
        builders = "\n".join(lines) + "\n  " + tail

    if check:
        for p in problems:
            print(p)
        sys.exit(1 if problems else 0)
    types_path.write_text(text, encoding="utf-8")
    builders_path.write_text(builders, encoding="utf-8")
    json.loads(types_path.read_text(encoding="utf-8"))
    json.loads(builders_path.read_text(encoding="utf-8"))
    print("znakova: %d; %s" % (len(items), "; ".join(problems) or "sve ažurno"))


if __name__ == "__main__":
    main()
