#!/usr/bin/env python3
"""card_deps.py - read-only Koikatsu card dependency decoder (stdlib only).

Parses a KK character card (PNG + KoiKatuChara container), decodes the 'KKEx' ExtendedSave block
with a minimal MessagePack decoder, prints the Sideloader UniversalAutoResolver (UAR) resolve infos
(ModID/GUID, Slot, LocalSlot, Property, CategoryNo, Author, Website, Name) and lists every other
ExtData id with payload sizes. Never prints names/author data of the card itself.

  python -I tools/card_deps.py CARD.png [--json] [--mods [CACHE_DIR]]
  python -I tools/card_deps.py --selftest

--mods maps (GUID, Slot) to the zipmod file/version via Sideloader's own cache
(<game>\\BepInEx\\cache\\sideloader_zipmod_cache.bin.*; see tools/zipmod_catalog.py).
Without CACHE_DIR, --mods uses the installation set in KOIKATU_DIR.
Format notes: docs/technical-notes.md. Untested on extended data written by games other than Koikatu.
"""
import json
import os
import struct
import sys
import zlib

PNG_SIG = b"\x89PNG\r\n\x1a\n"
UAR_IDS = ("com.bepis.sideloader.universalautoresolver", "EC.Core.Sideloader.UniversalAutoResolver")
PRIVATE_IDS = ("marco.authordata",)  # author names of the card: size only, never decoded


class Ext:
    def __init__(self, code, data):
        self.code, self.data = code, data

    def __repr__(self):
        return "Ext(%d,%dB)" % (self.code, len(self.data))


# ---------------------------------------------------------------- LZ4 + MessagePack
def lz4_block(src, usize):
    out = bytearray()
    i, n = 0, len(src)
    while i < n:
        tok = src[i]; i += 1
        lit = tok >> 4
        if lit == 15:
            while True:
                b = src[i]; i += 1; lit += b
                if b != 255:
                    break
        out += src[i:i + lit]; i += lit
        if i >= n:
            break
        off = src[i] | (src[i + 1] << 8); i += 2
        ml = tok & 15
        if ml == 15:
            while True:
                b = src[i]; i += 1; ml += b
                if b != 255:
                    break
        ml += 4
        start = len(out) - off
        if off <= 0 or start < 0:
            raise ValueError("bad LZ4 offset")
        if off >= ml:
            out += out[start:start + ml]
        else:  # overlapping copy
            for k in range(ml):
                out.append(out[start + k])
    if usize is not None and len(out) != usize:
        raise ValueError("LZ4 size mismatch %d != %d" % (len(out), usize))
    return bytes(out)


def mp_decode(buf, pos=0):
    """Decode one MessagePack value. Returns (value, new_pos). bin->bytes, str->str, ext->Ext."""
    b = buf[pos]; pos += 1
    if b <= 0x7f: return b, pos
    if b >= 0xe0: return b - 256, pos
    if 0x80 <= b <= 0x8f: return _mp_map(buf, pos, b & 15)
    if 0x90 <= b <= 0x9f: return _mp_arr(buf, pos, b & 15)
    if 0xa0 <= b <= 0xbf: return buf[pos:pos + (b & 31)].decode("utf-8", "replace"), pos + (b & 31)
    if b == 0xc0: return None, pos
    if b == 0xc2: return False, pos
    if b == 0xc3: return True, pos
    if b in (0xc4, 0xc5, 0xc6):
        w = {0xc4: 1, 0xc5: 2, 0xc6: 4}[b]
        n = int.from_bytes(buf[pos:pos + w], "big"); pos += w
        return bytes(buf[pos:pos + n]), pos + n
    if b in (0xc7, 0xc8, 0xc9):
        w = {0xc7: 1, 0xc8: 2, 0xc9: 4}[b]
        n = int.from_bytes(buf[pos:pos + w], "big"); pos += w
        code = struct.unpack_from(">b", buf, pos)[0]; pos += 1
        return Ext(code, bytes(buf[pos:pos + n])), pos + n
    if b == 0xca: return struct.unpack_from(">f", buf, pos)[0], pos + 4
    if b == 0xcb: return struct.unpack_from(">d", buf, pos)[0], pos + 8
    ints = {0xcc: ">B", 0xcd: ">H", 0xce: ">I", 0xcf: ">Q", 0xd0: ">b", 0xd1: ">h", 0xd2: ">i", 0xd3: ">q"}
    if b in ints:
        f = ints[b]; return struct.unpack_from(f, buf, pos)[0], pos + struct.calcsize(f)
    if 0xd4 <= b <= 0xd8:
        n = 1 << (b - 0xd4)
        code = struct.unpack_from(">b", buf, pos)[0]; pos += 1
        return Ext(code, bytes(buf[pos:pos + n])), pos + n
    if b in (0xd9, 0xda, 0xdb):
        w = {0xd9: 1, 0xda: 2, 0xdb: 4}[b]
        n = int.from_bytes(buf[pos:pos + w], "big"); pos += w
        return buf[pos:pos + n].decode("utf-8", "replace"), pos + n
    if b in (0xdc, 0xdd):
        w = 2 if b == 0xdc else 4
        return _mp_arr(buf, pos + w, int.from_bytes(buf[pos:pos + w], "big"))
    if b in (0xde, 0xdf):
        w = 2 if b == 0xde else 4
        return _mp_map(buf, pos + w, int.from_bytes(buf[pos:pos + w], "big"))
    raise ValueError("bad msgpack byte 0x%02x at %d" % (b, pos - 1))


def _mp_arr(buf, pos, n):
    out = []
    for _ in range(n):
        v, pos = mp_decode(buf, pos); out.append(v)
    return out, pos


def _mp_map(buf, pos, n):
    out = {}
    for _ in range(n):
        k, pos = mp_decode(buf, pos); v, pos = mp_decode(buf, pos)
        out[k if not isinstance(k, (list, dict)) else repr(k)] = v
    return out, pos


def mp_loads(buf):
    """Decode a whole buffer; transparently unwraps MessagePack-CSharp v1 LZ4 (ext type 99)."""
    v, _ = mp_decode(buf, 0)
    if isinstance(v, Ext) and v.code == 99:  # payload = msgpack int (uncompressed size) + LZ4 block
        usize, p = mp_decode(v.data, 0)
        return mp_loads(lz4_block(v.data[p:], usize))
    return v


def mp_encode(v):  # selftest only
    if v is None: return b"\xc0"
    if v is True: return b"\xc3"
    if v is False: return b"\xc2"
    if isinstance(v, int):
        if 0 <= v < 128: return bytes([v])
        if -32 <= v < 0: return struct.pack(">b", v)
        return b"\xd2" + struct.pack(">i", v) if v < 0 else b"\xce" + struct.pack(">I", v)
    if isinstance(v, str):
        d = v.encode("utf-8")
        return (bytes([0xa0 | len(d)]) if len(d) < 32 else b"\xd9" + bytes([len(d)])) + d
    if isinstance(v, (bytes, bytearray)):
        return b"\xc5" + struct.pack(">H", len(v)) + bytes(v)
    if isinstance(v, list):
        return bytes([0x90 | len(v)]) + b"".join(mp_encode(x) for x in v)
    if isinstance(v, dict):
        return bytes([0x80 | len(v)]) + b"".join(mp_encode(k) + mp_encode(x) for k, x in v.items())
    raise TypeError(type(v))


# ---------------------------------------------------------------- card container
def png_size(buf):
    if buf[:8] != PNG_SIG:
        return 0
    p = 8
    while p + 8 <= len(buf):
        n, t = struct.unpack_from(">I4s", buf, p)
        p += 12 + n
        if t == b"IEND":
            return p
    raise ValueError("PNG without IEND")


def _bw_string(buf, p):  # .NET BinaryWriter string: 7-bit encoded length + UTF-8
    n = shift = 0
    while True:
        b = buf[p]; p += 1
        n |= (b & 0x7f) << shift
        shift += 7
        if not b & 0x80:
            break
    return buf[p:p + n].decode("utf-8"), p + n


def parse_card(buf):
    """Returns dict(product, marker, version, blocks=[{name,version,pos,size}], data_start, ext={id:[ver,{..}]})."""
    p = png_size(buf)
    prod = struct.unpack_from("<i", buf, p)[0]; p += 4
    marker, p = _bw_string(buf, p)
    if not marker.startswith("\u3010KoiKatu"):
        raise ValueError("not a Koikatsu card (marker %r)" % marker[:20])
    version, p = _bw_string(buf, p)
    face_len = struct.unpack_from("<i", buf, p)[0]; p += 4 + face_len
    hdr_len = struct.unpack_from("<i", buf, p)[0]; p += 4
    hdr, _ = mp_decode(buf, p); p += hdr_len
    total = struct.unpack_from("<q", buf, p)[0]; p += 8
    blocks = hdr.get("lstInfo", [])
    ext = {}
    for b in blocks:
        if b["name"] == "KKEx" and str(b["version"]) == "3":
            ext = mp_decode(buf, p + b["pos"])[0]
            break
    return dict(product=prod, marker=marker, version=version, face_png=face_len, data_start=p,
                total=total, blocks=blocks, ext=ext)


def uar_infos(ext):
    """ResolveInfo list: data['info'] is an array of bin; each bin is a MessagePack string-keyed map."""
    for eid in UAR_IDS:
        pd = ext.get(eid)
        if pd and pd[1]:
            info = pd[1].get("info") or []
            return [mp_loads(x) if isinstance(x, (bytes, bytearray)) else x for x in info]
    return []


def payload_sizes(pd):
    if pd is None:  # PluginData value may be MessagePack nil
        return None, {}
    ver, data = pd[0], pd[1] or {}
    out = {}
    for k, v in data.items():
        if isinstance(v, (bytes, bytearray)): out[k] = "bin %dB" % len(v)
        elif isinstance(v, str): out[k] = "str %d" % len(v)
        elif isinstance(v, list): out[k] = "array[%d]" % len(v)
        elif isinstance(v, dict): out[k] = "map[%d]" % len(v)
        elif isinstance(v, Ext): out[k] = repr(v)
        else: out[k] = type(v).__name__
    return ver, out


def report(card, mods=None):
    ext = card["ext"]
    res = dict(product=card["product"], marker=card["marker"], card_version=card["version"],
               blocks=[(b["name"], b["version"], b["size"]) for b in card["blocks"]], extdata={}, uar=[])
    for eid, pd in ext.items():
        if eid in PRIVATE_IDS and pd:
            res["extdata"][eid] = dict(version=pd[0], note="author data, not decoded", keys={k: "hidden" for k in (pd[1] or {})})
        else:
            ver, keys = payload_sizes(pd)
            res["extdata"][eid] = dict(version=ver, keys=keys)
    for r in uar_infos(ext):
        row = {k: r.get(k) for k in ("ModID", "Slot", "LocalSlot", "Property", "CategoryNo", "Author", "Website", "Name")}
        if mods is not None:
            row["zipmod"] = mods.lookup(row["ModID"], row["CategoryNo"], row["Slot"])
        res["uar"].append(row)
    return res


def print_report(res):
    print("card: product=%d marker=%s version=%s" % (res["product"], res["marker"], res["card_version"]))
    print("blocks:", ", ".join("%s v%s %dB" % b for b in res["blocks"]))
    print("extdata ids (%d):" % len(res["extdata"]))
    for eid, d in sorted(res["extdata"].items()):
        print("  %-52s v%s %s" % (eid, d["version"], d.get("note") or ", ".join("%s=%s" % kv for kv in d["keys"].items())))
    groups = {}
    for r in res["uar"]:
        groups.setdefault(r["ModID"], []).append(r)
    print("UAR resolve infos: %d rows, %d distinct GUIDs" % (len(res["uar"]), len(groups)))
    for guid, rows in sorted(groups.items(), key=lambda kv: str(kv[0])):
        head = rows[0]
        z = head.get("zipmod")
        extra = ""
        if z is not None:
            extra = "  -> %s (v%s)" % (z["file"], z["version"]) if z.get("file") else "  -> NOT INSTALLED"
            if z.get("migration"):
                extra += "  [migration: %s]" % z["migration"]["how"]
            if z.get("skipped_duplicates"):
                extra += "  [+%d older/duplicate archive(s) skipped by Sideloader]" % len(z["skipped_duplicates"])
        print("  %s  name=%r author=%r site=%r%s" % (guid, head["Name"], head["Author"], head["Website"], extra))
        for r in sorted(rows, key=lambda r: (str(r["CategoryNo"]), r["Slot"], str(r["Property"]))):
            item = ""
            if r.get("zipmod") and r["zipmod"].get("item"):
                item = "  item=%r" % r["zipmod"]["item"]
            print("      cat=%s slot=%s local=%s prop=%s%s" % (r["CategoryNo"], r["Slot"], r["LocalSlot"], r["Property"], item))


# ---------------------------------------------------------------- optional zipmod lookup
class Mods:
    """GUID/slot -> zipmod mapping from Sideloader's cache (needs it: a zip-scan fallback is NOT implemented here)."""

    def __init__(self, cache_dir):
        sys.path.insert(0, __file__.rsplit("\\", 1)[0] if "\\" in __file__ else __file__.rsplit("/", 1)[0])
        import zipmod_catalog  # noqa
        self.zc = zipmod_catalog
        self.mods = zipmod_catalog.load_sideloader_cache(cache_dir)
        self.by_guid = {}
        for z in self.mods:  # Sideloader only groups archives with Manifest != null && Error == null
            if z.get("manifest") and not z.get("error"):
                self.by_guid.setdefault(z["manifest"]["guid"], []).append(z)
        self.winner = {g: zipmod_catalog.rank_group(zs) for g, zs in self.by_guid.items()}  # ranked[0] = archive the game loads
        self.mig = {}  # GUIDOld -> MigrationInfo list, from loaded (winner) manifests only, like Sideloader
        for ranked in self.winner.values():
            for e in ranked[0]["manifest"]["migration_list"]:
                self.mig.setdefault(e["guid_old"], []).append(e)

    def _migrate(self, guid, cat, slot):
        """Mirror of UniversalAutoResolver.MigrateData (Core.UAR.cs:476-505). Returns (guid, slot, how)."""
        migs = self.mig.get(guid, [])
        if any(e["type"] == 2 for e in migs):  # StripAll
            return None, slot, "stripped"
        for e in migs:
            if e["id_old"] == slot and e["category"] == cat and e["guid_new"] in self.by_guid:
                return e["guid_new"], e["id_new"], "migrated"
        for e in migs:
            if e["type"] == 1 and e["guid_new"] in self.by_guid:  # MigrateAll
                return e["guid_new"], slot, "migrated-all"
        return guid, slot, None

    @staticmethod
    def _item(z, cat, slot):
        for l in z["lists"]:
            if l["category"] == cat:
                for row in l["rows"]:
                    d = dict(zip(l["keys"], row))
                    if str(d.get("ID", "")).strip() == str(slot):
                        return d.get("Name")
        return None

    def lookup(self, guid, cat, slot):
        g2, s2, how = self._migrate(guid, cat, slot)
        mig = dict(how=how, guid=g2, slot=s2) if how else None
        ranked = self.winner.get(g2) if g2 else None
        if not ranked:
            return dict(file=None, version=None, item=None, migration=mig)
        z = ranked[0]
        return dict(file=z["file"], version=z["manifest"]["version"], item=self._item(z, cat, s2), migration=mig,
                    skipped_duplicates=[(o["file"], o["manifest"]["version"]) for o in ranked[1:]])


# ---------------------------------------------------------------- selftest
def _png():
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    raw = zlib.compress(b"\x00\xff\x00\x00\xff")
    return PNG_SIG + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)) + chunk(b"IDAT", raw) + chunk(b"IEND", b"")


def _bwstr(s):
    d = s.encode("utf-8"); n = len(d); out = bytearray()
    while True:
        out.append((n & 0x7f) | (0x80 if n > 0x7f else 0)); n >>= 7
        if not n: break
    return bytes(out) + d


def build_synthetic_card():
    ri = [dict(ModID="test.mod.alpha", Slot=7, LocalSlot=100000123, Property="ChaFileAccessory.PartsInfo.id",
               CategoryNo=121, Author="TestAuthor", Website="https://example.invalid", Name="Alpha pack"),
          dict(ModID="test.mod.alpha", Slot=7, LocalSlot=100000123, Property="ChaFileClothes.PartsInfo.id", CategoryNo=121,
               Author="TestAuthor", Website="https://example.invalid", Name="Alpha pack")]
    plain = mp_encode(dict(k=list(range(10)), v="x" * 70))  # LZ4 literal-only block, ext 99 like MessagePack-CSharp v1
    lz4 = bytes([0xf0, len(plain) - 15]) + plain if len(plain) >= 15 else None
    lz4_ext = b"\xc9" + struct.pack(">I", 5 + len(lz4)) + b"\x63" + b"\xd2" + struct.pack(">i", len(plain)) + lz4
    ext = {
        "com.bepis.sideloader.universalautoresolver": [1, {"info": [mp_encode(r) for r in ri]}],
        "KKABMPlugin.ABMData": [2, {"boneData": lz4_ext}],
        "KSOX": [1, {"overlay": b"\x00" * 33, "flag": True}],
        "marco.authordata": [1, {"Authors": b"secret"}],
        "Test.NullPluginData": None,  # seen on a real card: PluginData value may be nil
    }
    kkex = mp_encode(ext)
    blocks = [("Custom", b"C" * 10), ("Coordinate", b"D" * 6), ("Parameter", b"P" * 4), ("Status", b"S" * 3)]
    infos, pos = [], 0
    for n, d in blocks:
        infos.append(dict(name=n, version="0.0.0", pos=pos, size=len(d))); pos += len(d)
    infos.append(dict(name="KKEx", version="3", pos=pos, size=len(kkex)))
    hdr = mp_encode(dict(lstInfo=infos))
    body = b"".join(d for _, d in blocks) + kkex
    card = (_png() + struct.pack("<i", 100) + _bwstr("\u3010KoiKatuChara\u3011") + _bwstr("0.0.0")
            + struct.pack("<i", 3) + b"FAC" + struct.pack("<i", len(hdr)) + hdr + struct.pack("<q", len(body)) + body)
    return card, lz4, plain


def selftest():
    # LZ4: literal run + overlapping match ("abcabcabcabc" = literal 'abc' + match off 3 len 9)
    assert lz4_block(bytes([0x35]) + b"abc" + b"\x03\x00", 12) == b"abcabcabcabc"
    # msgpack roundtrip incl. negatives, bin, nested
    v = dict(a=-5, b=300, c=-300, d=b"\x01\x02", e=[1, "x", None, True], f=70000)
    assert mp_loads(mp_encode(v)) == v
    card, lz4, plain = build_synthetic_card()
    c = parse_card(card)
    assert [b["name"] for b in c["blocks"]] == ["Custom", "Coordinate", "Parameter", "Status", "KKEx"]
    r = report(c)
    assert len(r["uar"]) == 2 and r["uar"][0]["ModID"] == "test.mod.alpha" and r["uar"][0]["Slot"] == 7
    assert r["uar"][0]["LocalSlot"] == 100000123 and r["uar"][1]["Property"].startswith("ChaFileClothes")
    assert set(r["extdata"]) == {"com.bepis.sideloader.universalautoresolver", "KKABMPlugin.ABMData", "KSOX", "marco.authordata", "Test.NullPluginData"}
    assert r["extdata"]["marco.authordata"]["keys"] == {"Authors": "hidden"}
    assert r["extdata"]["KKABMPlugin.ABMData"]["keys"]["boneData"] == "bin %dB" % (11 + len(lz4))
    assert mp_loads(c["ext"]["KKABMPlugin.ABMData"][1]["boneData"]) == mp_loads(plain)
    sys.path.insert(0, __file__.replace("\\", "/").rsplit("/", 1)[0])
    import zipmod_catalog as zc  # sibling module; checks the Sideloader duplicate-GUID rule mirror
    assert zc.compare_versions("1.10", "1.9") > 0 and zc.compare_versions("v2", "2.0") == 0 and zc.compare_versions("", "0.1") < 0
    assert zc.compare_versions("1.0a", "1.0") > 0 and zc.compare_versions("1.0", "1.0b") < 0
    mk = lambda f, v, t=0: dict(file=f, mtime_ns=t, manifest=dict(version=v))
    assert [m["file"] for m in zc.rank_group([mk("a", "1.2"), mk("bbb", "1.10"), mk("cc", "1.10")])] == ["bbb", "cc", "a"]
    assert zc.rank_group([mk("a", "", 5), mk("b", "9", 1)])[0]["file"] == "a"  # a missing version -> newest LastWriteTime wins
    print_report(r)
    print("selftest OK")


def main(argv):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if "--selftest" in argv:
        return selftest()
    args = [a for a in argv if not a.startswith("--")]
    if not args:
        print(__doc__); return 2
    mods = None
    if "--mods" in argv:
        i = argv.index("--mods")
        if i + 1 < len(argv) and not argv[i + 1].startswith("--"):
            cache = argv[i + 1]
            args = [a for a in args if a != cache]
        else:
            game = os.environ.get("KOIKATU_DIR")
            if not game:
                sys.exit("Pass --mods CACHE_DIR or set KOIKATU_DIR.")
            cache = os.path.join(game, "BepInEx", "cache")
        mods = Mods(cache)
    with open(args[0], "rb") as f:
        card = parse_card(f.read())
    res = report(card, mods)
    if "--json" in argv:
        print(json.dumps(res, ensure_ascii=False, indent=1))
    else:
        print_report(res)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]) or 0)
