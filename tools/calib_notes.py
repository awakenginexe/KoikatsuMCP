"""Turn probe.shape_motion output (tools/plans/calibrate.json runs) into the measured note of every shape row.

Usage: python tools/calib_notes.py <face_0-1.txt> <body_0-1.txt> <face_ext.txt> <body_ext.txt> [<male_face_0-1.txt> <male_body_0-1.txt>]
Writes tools/calibration.json: {"face":{"<idx>":"note"}, "body":{...}, "meta":{...}}. gen_params.py appends each note
to the row description ("Measured: ..."), so the catalogue states what the game really did, not what a label suggests.
The notes only contain numbers the probe measured (skin-mesh vertices of the baked face/body mesh, in character space).
"""
import json
import sys


def load(path):
    text = open(path, encoding="utf-8").read()
    return json.loads(text[text.find("{"):])


def cm(mm):
    return "%.1f cm" % (mm / 10.0) if mm >= 10 else "%.1f mm" % mm


FINGERS = ("thumb", "index", "middle", "ring", "little", "toes", "_pv_")


def note(row, ext, male=None, kind="body"):
    def usable(name):
        return not any(f in name for f in FINGERS) and (kind != "face" or name.startswith("cf_J_"))

    if not row.get("moved_vertices"):
        bones = [b for b in (row.get("moved_bones_cm") or []) if usable(b[0])]
        if bones:
            top = ", ".join("%s %s" % (b[0], b[1]) for b in bones[:3])
            return "moves no skin vertices (the skin mesh stays put); it drives bones/parts: " + top + " (cm, character space)"
        turned = []
        for b in row.get("driven_bones") or []:
            if not usable(b["bone"]) or "cf_j_hips" in b["bone"]:
                continue
            rot = [((a + 180.0) % 360.0) - 180.0 for a in b.get("local_rot_deg", [0, 0, 0])]
            if max(abs(a) for a in rot) >= 1.0:
                turned.append("%s turns %s deg (local x,y,z)" % (b["bone"], [round(a) for a in rot]))
        if turned:
            return "moves no skin vertices (the skin mesh stays put); " + "; ".join(turned[:2])
        return "no measurable effect on the skin mesh or the face/body bones"
    parts = ["0 to 1 moves skin by up to %s (about %d vertices move noticeably)" % (cm(row["max_mm"]), row["moved_vertices"])]
    pair = row.get("pair_mean_mm") or []
    if len(pair) == 2 and max(pair) > 0.3 and min(pair) < 0.4 * max(pair):
        parts.append("%s of the movement happens in %s of the slider" % ("most" if min(pair) < 0.25 * max(pair) else "more", "0-0.5" if pair[0] > pair[1] else "0.5-1"))
    if ext and ext.get("moved_vertices"):
        p = ext.get("pair_mean_mm") or []
        if len(p) == 3:
            parts.append("beyond the normal range (SliderUnlocker): -1 to 0 moves %s, 1 to 2 moves %s (0 to 1: %s)" % (cm(p[0]), cm(p[2]), cm(p[1])))
    if male is not None and row["max_mm"] >= 2.0 and male.get("max_mm", 0.0) < 0.3 * row["max_mm"]:
        parts.append("on a male character it barely does anything (up to %s instead of %s)" % (cm(male.get("max_mm", 0.0)), cm(row["max_mm"])))
    return "; ".join(parts)


def main(argv):
    if len(argv) not in (5, 7):
        print(__doc__)
        return 2
    out = {"face": {}, "body": {}, "meta": {}}
    males = {"face": load(argv[5]) if len(argv) == 7 else None, "body": load(argv[6]) if len(argv) == 7 else None}
    for kind, a, b in (("face", argv[1], argv[3]), ("body", argv[2], argv[4])):
        base, ext = load(a), load(b)
        male_rows = {r["index"]: r for r in males[kind]["rows"]} if males[kind] else {}
        out["meta"][kind] = {"noise_max_mm": base.get("noise_max_mm"), "vertices": base.get("vertices"), "values": base.get("values"), "ext_values": ext.get("values")}
        ext_rows = {r["index"]: r for r in ext["rows"]}
        for r in base["rows"]:
            out[kind][str(r["index"])] = note(r, ext_rows.get(r["index"]), male_rows.get(r["index"]), kind)
    json.dump(out, open("tools/calibration.json", "w", encoding="utf-8"), indent=1, ensure_ascii=False)
    print("wrote tools/calibration.json:", len(out["face"]), "face,", len(out["body"]), "body rows")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
