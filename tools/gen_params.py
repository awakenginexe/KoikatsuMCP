#!/usr/bin/env python3
"""Generates data/params.json (the parameter registry) from
  - the shape tables of docs/reference/maker-parameters.md (sections 3 and 4: index, enum name, default, scale notes, mask markers)
  - tools/params_overrides.json (hand-edited: human keys, low/high wording, every non-shape row, groups)

Usage:
  python -I tools/gen_params.py                       # write data/params.json
  python -I tools/gen_params.py --check               # fail when data/params.json is stale
  python -I tools/gen_params.py --verify <decomp-dir> # also check names/defaults against the decompiled Assembly-CSharp

Everything lives in this one file because `python -I` drops the script directory from sys.path.
Exit code 1 and a message on any inconsistency (uncovered report id, count mismatch, unknown token, bad default ...).
"""
import json
import math
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REPORT = os.path.join(ROOT, "docs", "reference", "maker-parameters.md")
OVERRIDES = os.path.join(ROOT, "tools", "params_overrides.json")
OUT = os.path.join(ROOT, "data", "params.json")

FACE_SHAPES, BODY_SHAPES = 52, 44
UNLOCK_MIN, UNLOCK_MAX = -1.0, 2.0
NOT_UNLOCKABLE_BODY = {24}  # sldWaistLowW: kept 0..1 by SliderUnlocker (CvsBodyLower arrIndex 20..27, slider 5th = index 24)

# apply tokens (kept in sync with ApplyTokens in ParamRegistry.Pure.cs; the unit test checks every token used in the data)
METHOD_TOKENS = {
    "ChangeSettingFaceDetail", "ChangeSettingFaceDetailPower", "ChangeSettingCheekGlossPower", "ChangeSettingEyebrow",
    "ChangeSettingEyebrowColor", "ChangeSettingNose", "ChangeSettingEyeHiUp", "ChangeSettingEyeHiUpColor",
    "ChangeSettingEyeHiDown", "ChangeSettingEyeHiDownColor", "ChangeSettingEyeHLUpPosY", "ChangeSettingEyeHLDownPosY",
    "ChangeSettingEyePosX", "ChangeSettingEyePosY", "ChangeSettingEyeScaleWidth", "ChangeSettingEyeScaleHeight",
    "ChangeSettingEyelineUp", "ChangeSettingEyelineDown", "ChangeSettingEyelineColor", "VisibleDoubleTooth",
    "ChangeSettingEyeShadow", "ChangeSettingEyeShadowColor", "ChangeSettingLip", "ChangeSettingLipColor",
    "ChangeSettingLipGlossPower", "ChangeSettingNip", "ChangeSettingNipColor", "ChangeSettingNipGlossPower",
    "ChangeSettingAreolaSize", "ChangeSettingUnderhair", "ChangeSettingUnderhairColor", "VisibleAddBodyLine",
    "ChangeSettingBodyDetail", "ChangeSettingBodyDetailPower", "ChangeSettingSkinGlossPower", "ChangeSettingNailGlossPower",
    "UpdateBustSoftness", "UpdateBustGravity", "SetForegroundEyesAndEyebrow",
}
FACE_KINDS = ["base", "sub", "paint1", "paint2", "cheek", "lipline", "mole"]
BODY_KINDS = ["base", "sub", "paint1", "paint2", "sunburn", "nail"]
MASKS = {"makeup_coordinate", "skin_gloss_status", "nip_stand_status", "mouth_mask", "highlight_hidden", "blush_status"}
TYPES = {"float", "int", "bool", "enum", "color", "asset_id"}


def fail(msg):
    sys.stderr.write("gen_params: " + msg + "\n")
    sys.exit(1)


def read(path):
    with open(path, encoding="utf-8") as f:
        return f.read()


def section(text, start_marker, end_marker):
    a = text.index(start_marker)
    b = text.index(end_marker, a + 1)
    return text[a:b]


def parse_shape_table(block, count):
    rows = {}
    for line in block.splitlines():
        m = re.match(r"^\| (\d+) \| ", line)
        if not m:
            continue
        parts = [p.strip() for p in line.strip().strip("|").split(" | ")]
        if len(parts) != 7:
            fail("shape row does not have 7 columns: " + line[:80])
        idx = int(parts[0])
        enum_name = parts[3].split(" ")[0]
        default = float(parts[5])
        bones = parts[6]
        safe = re.search(r"scale stays >0 only for slider in \[([^,\]]+), ([^\]]+)\]", bones)
        lo = hi = None
        if safe:
            lo = None if "inf" in safe.group(1) else float(safe.group(1))
            hi = None if "inf" in safe.group(2) else float(safe.group(2).replace("+", ""))
        rows[idx] = {"idx": idx, "enum": enum_name, "default": default, "effect": parts[4], "scale_lo": lo, "scale_hi": hi}
    if sorted(rows) != list(range(count)):
        fail("expected shape indices 0..%d, got %s" % (count - 1, sorted(rows)))
    return rows


def expand_braces(token):
    m = re.search(r"\{([^}]*)\}", token)
    if not m:
        return [token]
    out = []
    for alt in m.group(1).split(","):
        out.extend(expand_braces(token[:m.start()] + alt + token[m.end():]))
    return out


def report_ids(sec5):
    """First-column ids of the section-5 table, with {a,b} expanded and '_suffix' tokens glued to the previous stem."""
    ids = []
    for line in sec5.splitlines():
        m = re.match(r"^\| ((?:`[^`]+`(?:, )?)+) \|", line)
        if not m or line.startswith("| id |"):
            continue
        prev_stem = ""
        for tok in re.findall(r"`([^`]+)`", m.group(1)):
            if tok.startswith("_"):
                tok = prev_stem + tok
            else:
                c = tok.rfind("}")
                prev_stem = tok[:c + 1] if c >= 0 else tok
            ids.extend(expand_braces(tok))
    return ids


def fmt(value, sub):
    if isinstance(value, str):
        for k, v in sub.items():
            value = value.replace("{" + k + "}", str(v))
        return value
    if isinstance(value, list):
        return [fmt(v, sub) for v in value]
    if isinstance(value, dict):
        return {k: fmt(v, sub) for k, v in value.items()}
    return value


def load_calibration():
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "calibration.json")
    return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}


CALIBRATION = load_calibration()


def shape_rows(kind, table, entries, groups_view):
    out = []
    count = FACE_SHAPES if kind == "face" else BODY_SHAPES
    if len(entries) != count:
        fail("%s shape overrides: expected %d entries, got %d" % (kind, count, len(entries)))
    for idx in range(count):
        e = entries[idx]
        key, label, low, high = e[0], e[1], e[2], e[3]
        t = table[idx]
        lo_txt, hi_txt = low.rstrip("?"), high.rstrip("?")
        unverified = low.endswith("?") or high.endswith("?")
        desc = "%s. Low end: %s. High end: %s." % (label, lo_txt, hi_txt)
        if unverified:
            desc += " Direction not calibrated yet: compare a before/after render."
        measured = CALIBRATION.get(kind, {}).get(str(idx))
        if measured:
            desc += " Measured in the game: " + measured + "."
        if t["default"] == 0:
            desc += " Default 0 is the low end of the slider."
        masks = []
        if kind == "face" and "[M]" in t["effect"]:
            masks.append("mouth_mask")
            desc += " Hidden while the mouth shape mask is active (status.disableMouthShapeMask)."
        if kind == "body" and idx == 13:
            masks.append("nip_stand_status")
        unlockable = not (kind == "body" and idx in NOT_UNLOCKABLE_BODY)
        row = {
            "key": key,
            "group": ".".join(key.split(".")[:2]),
            "label": label,
            "desc": desc,
            "type": "float",
            "min": 0.0,
            "max": 1.0,
            "default": t["default"],
            "step": 0.01,
            "unlockable": unlockable,
            "target": "shape.%s[%d]" % (kind, idx),
            "apply": [],
            "order": 20,
            "tags": key.split(".") + [t["enum"].lower(), "shape"],
        }
        if unlockable:
            ext_lo, ext_hi = UNLOCK_MIN, UNLOCK_MAX
            if t["scale_lo"] is not None:
                ext_lo = max(ext_lo, math.ceil(t["scale_lo"] * 100) / 100.0)
            if t["scale_hi"] is not None:
                ext_hi = min(ext_hi, math.floor(t["scale_hi"] * 100) / 100.0)
            if not (ext_lo <= 0.0 and ext_hi >= 1.0):
                fail("%s: scale-safe range [%s,%s] does not contain 0..1" % (key, ext_lo, ext_hi))
            row["ext_min"], row["ext_max"] = ext_lo, ext_hi
        else:
            row["note"] = "Stays inside 0..1 even with SliderUnlocker (the Maker blacklists this slider)."
        if masks:
            row["masks"] = masks
        view = e[4] if len(e) > 4 else groups_view.get(row["group"])
        if view:
            row["sweep_view"] = view
        if unverified:
            row["direction_verified"] = False
        out.append(row)
    return out


def normalize_row(r, groups):
    r = dict(r)
    r.setdefault("order", 20)
    r.setdefault("apply", [])
    r.setdefault("tags", [])
    t = r["type"]
    if t not in TYPES:
        fail("%s: unknown type %s" % (r["key"], t))
    if t == "float":
        r.setdefault("min", 0.0)
        r.setdefault("max", 1.0)
        r.setdefault("step", 0.01)
        r["default"] = float(r["default"])
        if r.get("unlockable"):
            r["ext_min"], r["ext_max"] = UNLOCK_MIN, UNLOCK_MAX
        else:
            r["unlockable"] = False
    if t == "asset_id" and "category" not in r:
        fail("%s: asset_id needs a category" % r["key"])
    if t == "enum" and not r.get("enum"):
        fail("%s: enum needs options" % r["key"])
    for tok in r["apply"]:
        check_token(r["key"], tok)
    for m in r.get("masks", []):
        if m not in MASKS:
            fail("%s: unknown mask %s" % (r["key"], m))
    if r["group"] not in groups:
        fail("%s: unknown group %s" % (r["key"], r["group"]))
    r.setdefault("sweep_view", groups[r["group"]].get("view"))
    if not re.match(r"^(F|B|M)\.[A-Za-z]\w*(\[\d+\])?(\.[A-Za-z]\w*)?$", r["target"]):
        fail("%s: bad target %s" % (r["key"], r["target"]))
    if not re.match(r"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$", r["key"]):
        fail("bad key " + r["key"])
    return r


def check_token(key, tok):
    parts = tok.split(":")
    k = parts[0]
    if k == "m":
        if len(parts) != 2 or parts[1] not in METHOD_TOKENS:
            fail("%s: unknown method token %s" % (key, tok))
    elif k == "eye":
        if len(parts) != 5 or parts[1] not in ("0", "1", "2") or any(p not in ("0", "1") for p in parts[2:]):
            fail("%s: bad eye token %s" % (key, tok))
    elif k == "white":
        if len(parts) != 3 or any(p not in ("0", "1") for p in parts[1:]):
            fail("%s: bad white token %s" % (key, tok))
    elif k in ("ftex", "fcol"):
        if len(parts) != 2 or parts[1] not in FACE_KINDS:
            fail("%s: bad token %s" % (key, tok))
    elif k == "flay":
        if len(parts) != 2 or parts[1] not in ("paint1", "paint2", "mole"):
            fail("%s: bad token %s" % (key, tok))
    elif k == "btex":
        if len(parts) != 2 or parts[1] not in BODY_KINDS[:5]:
            fail("%s: bad token %s" % (key, tok))
    elif k == "bcol":
        if len(parts) != 2 or parts[1] not in BODY_KINDS:
            fail("%s: bad token %s" % (key, tok))
    elif k == "blay":
        if len(parts) != 2 or parts[1] not in ("paint1", "paint2"):
            fail("%s: bad token %s" % (key, tok))
    elif k == "layout_preset":
        if len(parts) != 2 or parts[1] not in ("0", "1"):
            fail("%s: bad token %s" % (key, tok))
    elif tok not in ("head", "shape_update"):
        fail("%s: unknown token %s" % (key, tok))


def build():
    report = read(REPORT)
    ov = json.loads(read(OVERRIDES))
    groups = {g["id"]: g for g in ov["groups"]}
    views = {gid: g.get("view") for gid, g in groups.items()}

    sec3 = section(report, "## 3. Face shape table", "## 4. Body shape table")
    sec4 = section(report, "## 4. Body shape table", "### 4.1 Bust, nipple")
    sec5 = section(report, "## 5. Non-shape parameters", "## 6. Live update mechanism")
    face_t = parse_shape_table(sec3, FACE_SHAPES)
    body_t = parse_shape_table(sec4, BODY_SHAPES)

    rows = shape_rows("face", face_t, ov["face_shapes"], views) + shape_rows("body", body_t, ov["body_shapes"], views)
    for r in rows:
        r.update(normalize_row_shape(r, groups))

    covered = set()
    for spec in ov["params"]:
        expansions = spec.get("expand") or [{}]
        base = {k: v for k, v in spec.items() if k != "expand"}
        for sub in expansions:
            r = fmt(base, sub)
            for s in r.pop("src", []):
                covered.add(s)
            rows.append(normalize_row(r, groups))

    wanted = set(report_ids(sec5))
    missing = sorted(wanted - covered)
    extra = sorted(covered - wanted)
    if missing:
        fail("report section-5 ids not covered by any overrides row: " + ", ".join(missing))
    if extra:
        fail("overrides rows cite unknown report ids: " + ", ".join(extra))

    keys = [r["key"] for r in rows]
    dup = sorted(set(k for k in keys if keys.count(k) > 1))
    if dup:
        fail("duplicate keys: " + ", ".join(dup))
    used_groups = set(r["group"] for r in rows)
    for gid in groups:
        if gid not in used_groups:
            fail("group without rows: " + gid)

    # compact deterministic row layout
    out_groups = [{"id": g["id"], "label": g["label"], "view": g.get("view")} for g in ov["groups"]]
    doc = {
        "version": 1,
        "generated_by": "tools/gen_params.py from docs/reference/maker-parameters.md + tools/params_overrides.json (do not edit by hand)",
        "face_shape_count": FACE_SHAPES,
        "body_shape_count": BODY_SHAPES,
        "slider_unlocker": {"guid": "com.bepis.bepinex.sliderunlocker", "min": UNLOCK_MIN, "max": UNLOCK_MAX},
        "groups": out_groups,
        "params": rows,
    }
    return doc, wanted


def normalize_row_shape(r, groups):
    # shape rows already carry all fields; only validate group / sweep view
    if r["group"] not in groups:
        fail("%s: unknown group %s" % (r["key"], r["group"]))
    if not re.match(r"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$", r["key"]):
        fail("bad key " + r["key"])
    r.setdefault("sweep_view", groups[r["group"]].get("view"))
    return {}


def dump(doc):
    lines = ["{"]
    head = [k for k in doc if k not in ("groups", "params")]
    for k in head:
        lines.append("  %s: %s," % (json.dumps(k), json.dumps(doc[k], ensure_ascii=True)))
    lines.append('  "groups": [')
    lines.append(",\n".join("    " + json.dumps(g, ensure_ascii=True) for g in doc["groups"]))
    lines.append("  ],")
    lines.append('  "params": [')
    lines.append(",\n".join("    " + json.dumps(r, ensure_ascii=True) for r in doc["params"]))
    lines.append("  ]")
    lines.append("}")
    return "\n".join(lines) + "\n"


# ---------------------------------------------------------------- verification against the decompiled game code

def enum_values(src, name):
    m = re.search(r"public enum " + name + r"\s*\{(.*?)\n\t\}", src, re.S)
    if not m:
        fail("enum %s not found" % name)
    vals, cur = {}, -1
    for line in m.group(1).splitlines():
        line = line.strip()
        if not line or line.startswith("//"):
            continue
        mm = re.match(r"(\w+)\s*(?:=\s*(-?\d+))?\s*,?$", line)
        if not mm:
            continue
        cur = int(mm.group(2)) if mm.group(2) is not None else cur + 1
        vals[mm.group(1)] = cur
    return vals


def verify(decomp, doc):
    def rd(*p):
        return read(os.path.join(decomp, *p))

    define = rd("ChaFileDefine.cs")
    face_enum = enum_values(define, "FaceShapeIdx")
    body_enum = enum_values(define, "BodyShapeIdx")
    if len(face_enum) != FACE_SHAPES or len(body_enum) != BODY_SHAPES:
        fail("decompiled enums have %d/%d members" % (len(face_enum), len(body_enum)))
    init = re.search(r"cf_faceInitValue = new float\[\]\s*\{(.*?)\};", define, re.S)
    init_vals = [float(x.rstrip("f")) for x in re.findall(r"(-?[\d.]+f?)\s*,?", re.sub(r"//.*", "", init.group(1))) if x not in ("", ".")]
    if len(init_vals) != FACE_SHAPES:
        fail("cf_faceInitValue has %d entries" % len(init_vals))
    face_by_idx = {v: k for k, v in face_enum.items()}
    body_by_idx = {v: k for k, v in body_enum.items()}
    for r in doc["params"]:
        m = re.match(r"shape\.(face|body)\[(\d+)\]$", r["target"])
        if not m:
            continue
        idx = int(m.group(2))
        names = face_by_idx if m.group(1) == "face" else body_by_idx
        tag = [t for t in r["tags"] if t == names[idx].lower()]
        if not tag:
            fail("%s: enum name at index %d is %s in the game" % (r["key"], idx, names[idx]))
        if m.group(1) == "face" and abs(init_vals[idx] - r["default"]) > 1e-6:
            fail("%s: default %s differs from cf_faceInitValue %s" % (r["key"], r["default"], init_vals[idx]))
        if m.group(1) == "body" and r["default"] != 0.5:
            fail("%s: body shape default must be 0.5" % r["key"])

    classes = {"F": rd("ChaFileFace.cs"), "B": rd("ChaFileBody.cs"), "M": rd("ChaFileMakeup.cs")}
    for r in doc["params"]:
        if r["target"].startswith("shape."):
            continue
        root, rest = r["target"].split(".", 1)
        member = re.match(r"[A-Za-z]\w*", rest).group(0)
        src = classes[root]
        pupil = member == "pupil"
        if not re.search(r"public [\w.\[\]]+ " + member + r" \{ get; set; \}", src):
            fail("%s: %s.%s not found in the decompiled class" % (r["key"], root, member))
        if pupil:
            leaf = re.match(r"pupil\[\d\]\.(\w+)$", rest).group(1)
            if not re.search(r"public [\w\[\]]+ " + leaf + r" \{ get; set; \}", src):
                fail("%s: PupilInfo.%s not found" % (r["key"], leaf))
    control = rd("ChaControl.cs")
    for r in doc["params"]:
        for tok in r["apply"]:
            if tok.startswith("m:") and not re.search(r"public \w+ " + tok[2:] + r"\(\)", control):
                fail("%s: ChaControl.%s() not found" % (r["key"], tok[2:]))
    for need in ("ChangeHead(int _headId, bool forceChange = false)", "GetLayoutInfo(int id)", "AddUpdateCMFaceTexFlags", "AddUpdateCMBodyLayoutFlags",
                 "CreateFaceTexture()", "SetFaceBaseMaterial()", "CreateBodyTexture()", "SetBodyBaseMaterial()", "ChangeSettingEye(byte lr",
                 "ChangeSettingWhiteOfEye(bool updateTex, bool updateColor)", "SetShapeFaceValue(int index, float value)", "SetShapeBodyValue(int index, float value)"):
        if need not in control:
            fail("ChaControl member missing: " + need)
    lst = rd("ChaListDefine.cs")
    cats = enum_values(lst, "CategoryNo")
    wanted = {r["category"] for r in doc["params"] if r["type"] == "asset_id"}
    have = set(cats.values())
    if not wanted <= have:
        fail("categories not in CategoryNo: %s" % sorted(wanted - have))
    names = {v: k for k, v in cats.items()}
    print("verified against the decompiled game: %d shape names, %d face defaults, %d targets, categories %s"
          % (FACE_SHAPES + BODY_SHAPES, FACE_SHAPES, len(doc["params"]), ", ".join(names[c] for c in sorted(wanted))))


def main(argv):
    doc, _ = build()
    text = dump(doc)
    if "--check" in argv:
        cur = read(OUT) if os.path.exists(OUT) else ""
        if cur != text:
            fail("data/params.json is stale: run python -I tools/gen_params.py")
    else:
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        with open(OUT, "w", encoding="ascii", newline="\n") as f:
            f.write(text)
        print("wrote %s: %d params, %d groups" % (os.path.relpath(OUT, ROOT), len(doc["params"]), len(doc["groups"])))
    if "--verify" in argv:
        verify(argv[argv.index("--verify") + 1], doc)


if __name__ == "__main__":
    main(sys.argv[1:])
