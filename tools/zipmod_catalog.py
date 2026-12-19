#!/usr/bin/env python3
"""zipmod_catalog.py - READ-ONLY offline analysis of Koikatsu zipmods (stdlib only).

  python -I -X utf8 tools/zipmod_catalog.py cache   [--game DIR] [--out DIR]        # decode Sideloader's own cache -> stats + items.jsonl
  python -I -X utf8 tools/zipmod_catalog.py disk    [--game DIR]                       # stat-only walk of mods\\, diff against cache
  python -I -X utf8 tools/zipmod_catalog.py zips    [--game DIR] [--workers 8]         # zip central directories only (no entry data)
  python -I -X utf8 tools/zipmod_catalog.py find TEXT                                           # search cached items by name/guid/file

Never writes anywhere except --out (default <repo>/artifacts/zipmods). Opens archives with zipfile mode 'r' (central directory only).
Background: docs/technical-notes.md (Assets and zipmods).
"""
import argparse
import collections
import glob
import json
import os
import re
import struct
import sys
import time
import zipfile
from concurrent.futures import ThreadPoolExecutor

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import card_deps as cd  # msgpack + LZ4 decoder

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SIDELOADER_VER_VERIFIED = "21.1.2"
# ChaListDefine.CategoryNo (Assembly-CSharp, ChaListDefine.cs line 187)
CAT = {0: "cha_sample_f", 1: "cha_sample_m", 2: "cha_eyeset", 3: "bodypaint_layout", 4: "cha_default_cos_f",
       5: "cha_default_cos_m", 6: "cha_sample_voice", 7: "facepaint_layout", 8: "mole_layout", 9: "cha_sample_m_ex",
       100: "bo_head", 101: "bo_hair_b", 102: "bo_hair_f", 103: "bo_hair_s", 104: "bo_hair_o", 105: "co_top",
       106: "co_bot", 107: "co_bra", 108: "co_shorts", 109: "co_gloves", 110: "co_panst", 111: "co_socks",
       112: "co_shoes", 120: "ao_none", 121: "ao_hair", 122: "ao_head", 123: "ao_face", 124: "ao_neck",
       125: "ao_body", 126: "ao_waist", 127: "ao_leg", 128: "ao_arm", 129: "ao_hand", 130: "ao_kokan",
       200: "cpo_sailor_a", 201: "cpo_sailor_b", 202: "cpo_sailor_c", 210: "cpo_jacket_a", 211: "cpo_jacket_b",
       212: "cpo_jacket_c", 400: "mt_face_detail", 401: "mt_eyeshadow", 402: "mt_cheek", 403: "mt_lip",
       404: "mt_lipline", 405: "mt_face_paint", 406: "mt_eyebrow", 407: "mt_eye_white", 408: "mt_eye",
       409: "mt_eye_gradation", 410: "mt_eye_hi_up", 411: "mt_eye_hi_down", 412: "mt_eyeline_up",
       413: "mt_eyeline_down", 414: "mt_nose", 415: "mt_mole", 416: "face_preset", 420: "mt_body_detail",
       421: "mt_body_paint", 422: "mt_sunburn", 423: "mt_nip", 424: "mt_underhair", 430: "mt_pattern",
       431: "mt_emblem", 432: "mt_ramp", 433: "mt_hairgloss", 500: "ex_bo_body", 501: "ex_bo_head",
       502: "ex_bo_hair", 503: "ex_co_clothes", 504: "ex_co_shoes"}


def ts_to_ns(e):
    """MessagePack timestamp ext (type -1) -> unix ns (UTC)."""
    d = e.data
    if len(d) == 4:
        return struct.unpack(">I", d)[0] * 10**9
    if len(d) == 8:
        v = struct.unpack(">Q", d)[0]
        return (v & 0x3ffffffff) * 10**9 + (v >> 34)
    n, s = struct.unpack(">Iq", d)
    return s * 10**9 + n


def _zipmod(z):
    m = z[0]
    man = None
    if m:
        # MigrationInfo [Key 0..5] = MigrationType (0 Migrate, 1 MigrateAll, 2 StripAll), Category, GUIDOld, GUIDNew, IDOld, IDNew
        mig = [dict(type=x[0], category=x[1], guid_old=x[2], guid_new=x[3], id_old=x[4], id_new=x[5]) for x in (m[9] or [])]
        man = dict(schema=m[0], guid=m[1], name=m[2], version=m[3], author=m[4], website=m[5], description=m[6],
                   manifest_xml=m[7], games=m[8], migrations=len(mig), migration_list=mig)
    lists = []
    for l in z[7] or []:
        rows = [l["dictList"][k] for k in sorted(l["dictList"])]
        lists.append(dict(category=l["categoryNo"], dist=l["distributionNo"], path=l["filePath"], keys=l["lstKey"], rows=rows))
    return dict(file=z[1], rel=z[2], mtime_ns=ts_to_ns(z[3]) if isinstance(z[3], cd.Ext) else None, size=z[4], error=z[5],
                pngs=z[6] or [], manifest=man, lists=lists,
                bundles=[dict(offset=b[1], full=b[2], trimmed=b[3]) for b in (z[8] or [])],
                n_bone=len(z[9] or []), n_studio=len(z[10] or []), n_map=len(z[11] or []),
                studio=z[10] or [])


def load_sideloader_cache(cache_dir):
    """Decode <game>\\BepInEx\\cache\\sideloader_zipmod_cache.bin.N (LZ4 MessagePack List<ZipmodInfo>, KK contract = int keys)."""
    out = []
    try:  # cache is valid only for the Sideloader version that wrote it (Core.Sideloader.cs:791-795); 21.1.2 = layout verified here
        ver = open(os.path.join(cache_dir, "sideloader_zipmod_cache.bin.ver")).read().strip()
        if ver != SIDELOADER_VER_VERIFIED:
            print("WARNING: Sideloader cache version %s != verified %s: key layout UNVERIFIED, fall back to zip scan" % (ver, SIDELOADER_VER_VERIFIED), file=sys.stderr)
    except OSError:
        print("WARNING: no sideloader_zipmod_cache.bin.ver in %s" % cache_dir, file=sys.stderr)
    for f in sorted(glob.glob(os.path.join(cache_dir, "sideloader_zipmod_cache.bin.[0-9]*"))):
        with open(f, "rb") as fh:
            out.extend(_zipmod(z) for z in cd.mp_loads(fh.read()))
    return out


def _tokenize_version(v):
    """Mirror of Sideloader ManifestVersionComparer.Tokenize (split on . space - , _; digit/non-digit runs)."""
    out = []
    for part in re.split(r"[. ,_-]", v.strip()):
        if not part:
            out.append(0); continue
        for run in re.findall(r"\d+|\D+", part):
            out.append(int(run) if run.isdigit() and int(run) <= 2147483647 else run)  # int.TryParse overflow -> string
    return out


def compare_versions(a, b):
    """Mirror of Sideloader ManifestVersionComparer.CompareVersions (installed 21.1.2 == clone). string-vs-string uses
    .NET culture compare there; approximated here with case-insensitive ordinal (UNVERIFIED for exotic tags)."""
    def norm(s):
        s = (s or "").strip().lstrip("vVrR ")
        return s or "0"
    a, b = norm(a), norm(b)
    if a == b:
        return 0
    ta, tb = _tokenize_version(a), _tokenize_version(b)
    for i in range(max(len(ta), len(tb))):
        x = ta[i] if i < len(ta) else 0
        y = tb[i] if i < len(tb) else 0
        if isinstance(x, int) == isinstance(y, int):
            if isinstance(x, str):
                x, y = x.lower(), y.lower()
            r = (x > y) - (x < y)
        else:  # int vs string: .NET throws ArgumentException -> fallback branch
            s1, s2 = str(x), str(y)
            r = -1 if s1 == "0" and s2 != "0" else 1 if s2 == "0" and s1 != "0" else (s1 > s2) - (s1 < s2)
        if r:
            return r
    return 0


def rank_group(group):
    """Sideloader duplicate-GUID rule (Core.Sideloader.cs LoadModsFromDirectories): all manifests have a version ->
    version DESC (ManifestVersionComparer) then FileName.Length DESC; otherwise LastWriteTime DESC. First = loaded winner.
    Python sort is stable like LINQ; equal keys keep input order (Sideloader: Directory.GetFiles order, not reproducible)."""
    import functools
    if all(m["manifest"]["version"] for m in group):
        key = functools.cmp_to_key(lambda x, y: compare_versions(x["manifest"]["version"], y["manifest"]["version"]) or
                                   (len(x["file"]) - len(y["file"])))
        return sorted(group, key=key, reverse=True)
    return sorted(group, key=lambda m: m["mtime_ns"] or 0, reverse=True)


def walk_mods(mods_dir):
    res = {}
    stack = [mods_dir]
    while stack:
        d = stack.pop()
        try:
            it = os.scandir(d)
        except OSError as e:
            print("scandir failed", d, e, file=sys.stderr); continue
        with it:
            for e in it:
                if e.is_dir(follow_symlinks=False):
                    stack.append(e.path)
                elif e.name.lower().endswith((".zip", ".zipmod")):
                    st = e.stat()
                    res[e.path] = (st.st_size, st.st_mtime_ns)
    return res


# ---------------------------------------------------------------- commands
def cmd_cache(a):
    t0 = time.time()
    mods = load_sideloader_cache(os.path.join(a.game, "BepInEx", "cache"))
    print("decoded %d cached archives in %.1fs" % (len(mods), time.time() - t0))
    ok = [m for m in mods if m["manifest"] and not m["error"]]
    err = collections.Counter((m["error"] or "no-manifest")[:60] for m in mods if not m["manifest"] or m["error"])
    print("valid=%d  with-error/no-manifest=%d" % (len(ok), len(mods) - len(ok)))
    for k, v in err.most_common(8):
        print("   ", v, k)
    # manifest field stats
    fld = collections.Counter()
    games = collections.Counter()
    for m in ok:
        mf = m["manifest"]
        for k in ("name", "version", "author", "website", "description"):
            if mf[k]: fld[k] += 1
        games[tuple(sorted(mf["games"]))] += 1
        if mf["migrations"]: fld["migrationInfo"] += 1
    print("manifest field presence:", dict(fld), "of", len(ok))
    print("manifest <game> values:", games.most_common(6))
    byg = collections.defaultdict(list)
    for m in ok:
        byg[m["manifest"]["guid"]].append(m)
    dups = {g: v for g, v in byg.items() if len(v) > 1}
    print("unique GUIDs=%d  GUIDs with >1 archive=%d (extra archives=%d)" % (len(byg), len(dups), sum(len(v) - 1 for v in dups.values())))
    samever = sum(1 for v in dups.values() if len({x["manifest"]["version"] for x in v}) == 1)
    print("  duplicate groups whose versions are all equal:", samever)
    guidcase = collections.Counter(1 for g in byg if g != g.strip() or g != g.lower())
    print("  GUIDs with uppercase/space:", sum(guidcase.values()))
    # layout
    top = collections.Counter()
    nlists = collections.Counter()
    hdrs = collections.defaultdict(collections.Counter)
    catrows = collections.Counter()
    catfiles = collections.Counter()
    for m in ok:
        nlists[(len(m["lists"]) > 0, len(m["bundles"]) > 0, m["n_studio"] > 0, m["n_map"] > 0, m["n_bone"] > 0)] += 1
        for l in m["lists"]:
            catfiles[l["category"]] += 1
            catrows[l["category"]] += len(l["rows"])
            hdrs[l["category"]][tuple(l["keys"])] += 1
    print("archive kinds (maker lists, bundles, studio lists, map lists, bone lists):")
    for k, v in nlists.most_common():
        print("   ", k, v)
    print("categories (rows / csv files):")
    for c, n in sorted(catrows.items(), key=lambda kv: -kv[1]):
        print("   %4d %-16s rows=%6d files=%5d header-variants=%d" % (c, CAT.get(c, "?"), n, catfiles[c], len(hdrs[c])))
    # header columns detail
    allkeys = collections.Counter()
    for c, h in hdrs.items():
        for k, n in h.items():
            for col in k:
                allkeys[col] += n
    print("column frequency over csv files:", allkeys.most_common(40))
    for c in (105, 121, 101, 102, 408, 403):
        if c in hdrs:
            for k, n in hdrs[c].most_common(3):
                print("  header cat %d (%s) x%d: %s" % (c, CAT.get(c), n, ",".join(k)))
    # items.jsonl
    os.makedirs(a.out, exist_ok=True)
    fpath = os.path.join(a.out, "catalog_items_from_cache.jsonl")
    n = 0
    with open(fpath, "w", encoding="utf-8") as fo:
        for m in ok:
            for l in m["lists"]:
                for row in l["rows"]:
                    d = dict(zip(l["keys"], row))
                    d.update(guid=m["manifest"]["guid"], cat=l["category"], zip=m["rel"])
                    fo.write(json.dumps(d, ensure_ascii=False) + "\n"); n += 1
    print("wrote", fpath, n, "item rows")
    stats = os.path.join(a.out, "zipmod_cache_stats.json")
    json.dump(dict(archives=len(mods), valid=len(ok), unique_guids=len(byg), dup_guid_groups=len(dups),
                   cat_rows={str(k): v for k, v in catrows.items()}), open(stats, "w"), indent=1)


def cmd_disk(a):
    t0 = time.time()
    mods_dir = os.path.join(a.game, "mods")
    disk = walk_mods(mods_dir)
    print("disk walk: %d archives in %.1fs, %.1f GB" % (len(disk), time.time() - t0, sum(v[0] for v in disk.values()) / 1e9))
    cache = {m["file"].lower(): m for m in load_sideloader_cache(os.path.join(a.game, "BepInEx", "cache"))}
    dl = {k.lower(): (k, v) for k, v in disk.items()}
    new = [k for k in dl if k not in cache]
    gone = [k for k in cache if k not in dl]
    changed = [k for k in dl if k in cache and (dl[k][1][0] != cache[k]["size"] or abs(dl[k][1][1] - (cache[k]["mtime_ns"] or 0)) > 1000)]
    print("not in cache (new):", len(new), " in cache but missing on disk:", len(gone), " size/mtime changed:", len(changed))
    for k in (new + changed)[:10]:
        print("   ", os.path.relpath(dl[k][0], mods_dir))
    ext = collections.Counter(os.path.splitext(k)[1] for k in dl)
    print("extensions:", dict(ext))
    sizes = sorted(v[0] for v in disk.values())
    print("size MB: median=%.1f p90=%.1f p99=%.1f max=%.1f  >100MB: %d  >500MB: %d" % (
        sizes[len(sizes) // 2] / 1e6, sizes[int(len(sizes) * .9)] / 1e6, sizes[int(len(sizes) * .99)] / 1e6, sizes[-1] / 1e6,
        sum(1 for s in sizes if s > 1e8), sum(1 for s in sizes if s > 5e8)))
    nonascii = sum(1 for k in disk if not k.isascii())
    longp = sum(1 for k in disk if len(k) > 240)
    print("paths with non-ASCII chars: %d; paths longer than 240 chars: %d" % (nonascii, longp))
    depth = collections.Counter(os.path.relpath(k, mods_dir).count(os.sep) for k in disk)
    print("folder depth under mods (0 = top level):", dict(sorted(depth.items())))


def probe_zip(path):
    r = dict(path=path)
    try:
        with zipfile.ZipFile(path, "r") as z:
            infos = z.infolist()
    except Exception as e:  # BadZipFile, PermissionError (locked), OSError
        r["error"] = "%s: %s" % (type(e).__name__, str(e)[:80]); return r
    r["n"] = len(infos)
    names = [i.filename for i in infos]
    r["manifest_root"] = "manifest.xml" in names
    r["manifest_ci"] = any(n.lower() == "manifest.xml" for n in names)
    r["utf8_flag_missing_nonascii"] = sum(1 for i in infos if not (i.flag_bits & 0x800) and not i.filename.isascii())
    r["encrypted"] = sum(1 for i in infos if i.flag_bits & 1)
    ex = collections.Counter(os.path.splitext(n)[1].lower() for n in names if not n.endswith("/"))
    r["ext"] = dict(ex)
    r["u3d"] = [(i.filename, i.file_size, i.compress_type) for i in infos if i.filename.lower().endswith(".unity3d")]
    r["png"] = [(i.filename, i.file_size) for i in infos if i.filename.lower().endswith(".png")]
    r["csv"] = [i.filename for i in infos if i.filename.lower().endswith(".csv")]
    r["prefix"] = collections.Counter("/".join(n.split("/")[:3]) for n in names if "/" in n and not n.endswith("/")).most_common(8)
    r["uncompressed"] = sum(i.file_size for i in infos)
    r["nested_zip"] = sum(1 for n in names if n.lower().endswith((".zip", ".zipmod")))
    return r


def cmd_zips(a):
    mods_dir = os.path.join(a.game, "mods")
    disk = walk_mods(mods_dir)
    t0 = time.time()
    with ThreadPoolExecutor(a.workers) as ex:
        res = list(ex.map(probe_zip, sorted(disk)))
    print("probed %d archives in %.1fs" % (len(res), time.time() - t0))
    bad = [r for r in res if "error" in r]
    print("unreadable:", len(bad), collections.Counter(r["error"].split(":")[0] for r in bad))
    for r in bad[:5]:
        print("   ", os.path.relpath(r["path"], mods_dir)[:90], r["error"])
    good = [r for r in res if "error" not in r]
    print("manifest.xml at root: %d / %d; only case-insensitive: %d" % (
        sum(r["manifest_root"] for r in good), len(good), sum(1 for r in good if r["manifest_ci"] and not r["manifest_root"])))
    print("archives with non-UTF8-flag non-ASCII entry names:", sum(1 for r in good if r["utf8_flag_missing_nonascii"]),
          " encrypted entries:", sum(1 for r in good if r["encrypted"]), " nested zips:", sum(1 for r in good if r["nested_zip"]))
    ext = collections.Counter()
    for r in good:
        ext.update(r["ext"])
    print("entry extensions:", ext.most_common(18))
    pre = collections.Counter()
    for r in good:
        for p, n in r["prefix"]:
            pre[p] += n
    print("top path prefixes (3 levels):")
    for p, n in pre.most_common(25):
        print("   %7d %s" % (n, p))
    u = [(f, s, c) for r in good for (f, s, c) in r["u3d"]]
    comp = collections.Counter(c for _, _, c in u)
    print("unity3d entries: %d  compress_type counts (0=stored,8=deflate): %s" % (len(u), dict(comp)))
    ss = sorted(s for _, s, _ in u)
    if ss:
        print("  bundle size KB: median=%.0f p90=%.0f max=%.0f" % (ss[len(ss) // 2] / 1e3, ss[int(len(ss) * .9)] / 1e3, ss[-1] / 1e3))
    pngs = [(f, s) for r in good for (f, s) in r["png"]]
    pa = [(f, s) for f, s in pngs if f.lower().startswith("abdata/")]
    print("png entries: %d total, %d under abdata/ (loose textures/thumbs), archives with abdata pngs: %d" % (
        len(pngs), len(pa), sum(1 for r in good if any(f.lower().startswith("abdata/") for f, _ in r["png"]))))
    pd = collections.Counter("/".join(f.split("/")[:3]).lower() for f, _ in pa)
    print("  loose png dirs:", pd.most_common(12))
    nu = sum(1 for r in good if r["u3d"])
    print("archives with >=1 unity3d: %d; with only csv+png (no bundles): %d" % (nu, sum(1 for r in good if not r["u3d"] and r["csv"])))
    os.makedirs(a.out, exist_ok=True)
    json.dump([{k: v for k, v in r.items() if k not in ("png", "csv")} for r in res], open(os.path.join(a.out, "zip_probe.json"), "w"))


def cmd_find(a):
    needle = a.text.lower()
    mods = load_sideloader_cache(os.path.join(a.game, "BepInEx", "cache"))
    n = 0
    for m in mods:
        mf = m["manifest"]
        if not mf:
            continue
        for l in m["lists"]:
            for row in l["rows"]:
                d = dict(zip(l["keys"], row))
                hay = " ".join([mf["guid"], mf["name"] or "", mf["author"] or "", m["rel"], d.get("Name", "")]).lower()
                if needle in hay:
                    print("%s | cat=%s %s id=%s name=%s | %s" % (mf["guid"], l["category"], CAT.get(l["category"]), row[0], d.get("Name"), m["rel"]))
                    n += 1
                    if n >= a.limit:
                        return


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["cache", "disk", "zips", "find"])
    ap.add_argument("text", nargs="?")
    game = os.environ.get("KOIKATU_DIR")
    ap.add_argument("--game", default=game, required=not game, help="Koikatsu install (defaults to KOIKATU_DIR)")
    ap.add_argument("--out", default=os.path.join(REPO, "artifacts", "zipmods"))
    ap.add_argument("--workers", type=int, default=8)
    ap.add_argument("--limit", type=int, default=30)
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    {"cache": cmd_cache, "disk": cmd_disk, "zips": cmd_zips, "find": cmd_find}[a.cmd](a)


if __name__ == "__main__":
    main()
