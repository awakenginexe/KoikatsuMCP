"""Opt-in regression on a disposable female Maker session. Game interaction uses MCP stdio only.

Required environment: KOIKATU_DIR, KKMCP_GAME_PID (the disposable game process), KKMCP_TEST_CARD (a workspace-relative
disposable test card) and KKMCP_DIRECT_TOP_ID (the stable id of an installed top whose main texture is a direct Texture2D,
so MaterialEditor handles it; see texture_targets)."""
import base64
import io
import json
import os
import subprocess
import sys
from pathlib import Path
from uuid import uuid4

from PIL import Image, ImageChops, ImageStat


def rpc(method, params, notify=False):
    global seq
    seq += 1
    request = dict(jsonrpc="2.0", method=method, params=params)
    if not notify:
        request["id"] = seq
    server.stdin.write((json.dumps(request) + "\n").encode())
    server.stdin.flush()
    while not notify:
        packet = json.loads(server.stdout.readline())
        if packet.get("id") == seq:
            if "error" in packet:
                raise RuntimeError(packet["error"])
            return packet["result"]


def call(name, expected=None, **kwargs):
    if name == "card_load":
        kwargs["discard_unsaved"] = True  # main requires --disposable-maker
    r = rpc("tools/call", dict(name=name, arguments=kwargs))
    blocks = r["content"]
    if r.get("isError"):
        if expected and expected in blocks[0]["text"]:
            return
        raise RuntimeError((name, blocks[0]["text"]))
    assert not expected, (name, "expected error", expected)
    if name == "capture":
        return base64.b64decode(next(x["data"] for x in blocks if x["type"] == "image"))
    return json.loads(blocks[0]["text"])


def shot(name, focus="full", yaw=0):
    raw = call("capture", views=[dict(focus=focus, yaw=yaw)], width=400, height=640,
               format="png", look="neutral", background="#A6B6CD")
    (out / (name + ".png")).write_bytes(raw)
    return Image.open(io.BytesIO(raw)).convert("RGB")


def save(name):
    path = rel + "/" + name + ".png"
    assert call("card_save", path=path)["readableAfterSave"]
    return path


def top():
    return call("texture_targets", target="clothes:top")["targets"][0]


def texture_regressions():
    # A stock RenderTexture must still use KCOX.
    call("card_load", path=source)
    switch(0)
    assert call("texture_targets", target="clothes:bot")["targets"][0]["mechanism"].startswith("KCOX")
    call("asset_apply", target="top", id=direct_top)
    t = top()
    assert t["mechanism"].startswith("MaterialEditor") and t["modes"] == ["replace"], t
    original = shot("original")
    file = "imports/" + rel + "/white.png"
    (root / file).parent.mkdir(parents=True, exist_ok=False)
    Image.new("RGBA", tuple(t["baseSize"]), "white").save(root / file)
    call("texture_import", expected="BAD_ARGS", action="import", target="clothes:top", mode="overlay", file=file)
    assert t["available"] and t["requiredPlugin"] and t["sizeRule"]
    bad = "imports/" + rel + "/aspect.png"
    Image.new("RGBA", (64, 31), "white").save(root / bad)
    before_check = call("undo")["count"]
    call("texture_import", expected="BAD_ARGS", action="import", target="clothes:top", file=bad, dry_run=True)
    check = call("texture_import", action="import", target="clothes:top", file=file, dry_run=True)
    assert call("undo")["count"] == before_check
    assert check["compatible"] and not check["changed"] and check["texture"] == "MainTex"
    assert not any(x["target"] == "clothes:top" for x in call("texture_targets", overlays=True)["overlays"])
    applied = call("texture_import", action="import", target="clothes:top", file=file)
    assert applied["mechanism"] == "ME"
    # Fixed framing. The lower panel is a separate renderer outside ChaClothesComponent.
    def brightness(img):
        return [ImageStat.Stat(img.crop(box)).mean[0] for box in [(187, 225, 213, 258), (170, 328, 230, 357)]]
    before = brightness(original)
    assert all(b - a > 65 for a, b in zip(before, brightness(shot("direct")))), "silent KCOX no-op"
    call("card_load", path=save("white"))
    assert top()["modes"] == ["replace"]
    edits = call("texture_targets", overlays=True)["overlays"]
    assert any(x["target"] == "clothes:top" and x["pixelHash"] == applied["applied"]["pixelHash"] for x in edits)
    assert call("texture_import", action="restore", target="clothes:top")["changed"]
    after = brightness(shot("restored"))
    assert all(abs(a-b) < 18 for a, b in zip(before, after)), ("partial restore", before, after)
    print("PASS direct clothing, replacement after reload, all matching renderers restored", flush=True)


def switch(slot):
    result = call("outfit", action="switch", coordinate=slot)
    assert result["worn"]["live"] and result["coordinate"] == result["worn"]["coordinate"]
    return result["worn"]


def hashes():
    return sorted((x["target"], x.get("texture"), x["pixelHash"])
                  for x in call("texture_targets", overlays=True)["overlays"])


def preview_hair():
    call("card_load", path=source)
    switch("casual")
    menu = call("preview", action="list")
    assert all(menu["options"][k] for k in ("eyes", "brow", "mouth", "gaze", "pose", "neck"))
    call("preview", expected="BAD_ARGS", action="set", mouth=1, pose=len(menu["options"]["pose"]))
    assert call("preview")["mouth"] == menu["mouth"]
    state = dict(pose=2, eyes=4, brow=2, mouth=1, gaze=3, neck=1, eye_open=.8,
                 mouth_open=.22, gaze_rate=.7, blink=False, time=.25)
    p = call("preview", action="set", **state)
    assert p["paused"] and p["animation"] != menu["animation"], p
    assert all(abs(p[k] - v) < .01 for k, v in state.items()), p
    shot("pose")
    shot("gaze", "head")
    reset = call("preview", action="reset")
    assert reset["pose"] == 0 and not reset["paused"] and reset["blink"]
    call("preview", action="set", blink=False, time=.3)
    call("hair_transform", target="hair_extension", pos=[0, 0, 1], expected="UNSUPPORTED")
    call("hair_transform", target="hair_front", scl=[1, 0, 1], expected="BAD_ARGS")
    before = call("asset_worn")["hair"]
    for part in ("hair_back", "hair_side"):
        call("hair_transform", target=part, pos=[0, .5, 0], rot=[0, 1, 0], scl=[1, 1.01, 1])
        assert call("hair_transform", target=part)["pos"] == [0, .5, 0]
        call("undo", action="undo")
        assert call("asset_worn")["hair"] == before
    regular = shot("front", "head")
    moved = call("hair_transform", target="hair_front", pos=[2, 1, 0], rot=[0, 0, 5], scl=[1.05, 1, 1])
    changed = shot("adjusted", "head")
    assert ImageStat.Stat(ImageChops.difference(regular, changed)).mean[0] > 1
    assert call("asset_worn")["hair"][2] == before[2]
    call("undo", action="undo")
    assert call("asset_worn")["hair"] == before
    call("hair_transform", **{k: moved[k] for k in ("target", "pos", "rot", "scl")})
    call("card_load", path=save("hair"))
    assert call("hair_transform", target="hair_front") == moved
    reloaded = shot("adjusted-reloaded", "head")
    assert ImageStat.Stat(ImageChops.difference(changed, reloaded)).mean[0] < 4
    call("preview", action="reset")
    print("PASS preview menus, invalid inputs, expression, gaze, pose, hair placement, undo, card reload", flush=True)


def batch():
    school = switch(0)
    changes = [dict(target=x["target"], id=x["id"]) for x in
               [school["clothes"][0], *school["topParts"], *(school["clothes"][i] for i in (1, 6, 7, 8))]]
    casual = switch(5)
    original = hashes()
    call("asset_apply", target="shoes_outdoor", id="vanilla:1")
    call("undo", action="undo")
    assert hashes() == original, "single swap lost a material replacement"
    assert len(call("asset_batch", items=changes)["items"]) == 8
    assert call("asset_worn")["topParts"] == school["topParts"]
    assert call("undo", action="undo")["remaining"] == 0
    assert call("asset_worn")["clothes"] == casual["clothes"]
    assert hashes() == original, ("lost MaterialEditor overrides", hashes(), original)
    restored = shot("batch-undo")
    assert ImageStat.Stat(restored.crop((170, 328, 230, 357))).mean[0] > 185
    call("asset_batch", items=changes + [dict(target="socks", colors=["bad color"])], expected="BAD_ARGS")
    assert hashes() == original and call("undo")["count"] == 0
    call("asset_batch", items=[dict(target="socks", colour=["#FFFFFF"])], expected="BAD_ARGS")
    base = switch("Gym")
    items = [dict(target="socks", id="vanilla:3", colors=["#A0B4E1"]),
             dict(target="shoes_outdoor", id="vanilla:1", colors=["#D3D8EA"])]
    call("asset_batch", expected="BAD_ARGS", items=items + [dict(target="bottom", colors=["bad color"])])
    assert call("asset_worn")["clothes"] == base["clothes"] and call("undo")["count"] == 0
    assert len(call("asset_batch", items=items)["items"]) == 2
    assert call("undo")["count"] == 1
    switch(1)
    edited = switch(2)
    assert edited["clothes"][6]["id"] == "vanilla:3" and edited["clothes"][8]["id"] == "vanilla:1"
    call("asset_batch", items=[dict(target="socks", colors=["#BEBEDF"]), dict(target="bottom", colors=["#FFF0F0"])])
    call("undo", action="undo")
    assert call("asset_worn")["clothes"] == edited["clothes"]
    print("PASS batch asset swaps, single undo, invalid item rollback and persistence", flush=True)


def outfits():
    call("card_load", path=source)
    call("preview", action="set", time=.2, blink=False, mouth_open=.08)
    slots = call("outfit")["outfits"]
    assert [x["coordinate"] for x in slots] == list(range(7))
    for i, row in enumerate(slots):
        worn = switch(i)
        assert worn["clothes"] == row["clothes"] and worn["accessories"] == row["accessories"], i
    for i in (1, 4, 6):
        path = rel + "/slot-" + str(i) + "-coordinate.png"
        assert call("outfit", action="save", coordinate=i, path=path)["coordinate"] == i
        assert (root / path).is_file()
    for invalid in (7, -1, 2**40, "all", 1.5):
        call("outfit", action="switch", coordinate=invalid, expected="BAD_ARGS")
    call("outfit", action="copy", source=5, coordinate="casual", expected="BAD_ARGS")
    call("outfit", action="load", path=source, expected="BAD_ARGS")
    assert call("outfit", action="get")["coordinate"] == 6
    hair = worn["hair"]
    designs = {0: ("sailor", 1, "vanilla:4", "#365181"), 2: ("gym", 0, "vanilla:209", "#D9EDFF"),
               3: ("swimsuit", 2, "vanilla:10", "#426CA0"), 5: ("casual", 6, "vanilla:3", "#CAD9F0")}
    saved = {}
    paths = {}

    def fingerprint(w):
        assert w["hair"] == hair
        assert any(x["id"] == "WW_Familiars:512" for x in w["accessories"])
        return dict(clothes=w["clothes"], parts=w["topParts"], accessories=w["accessories"], textures=hashes())

    def check(i, w):
        actual = fingerprint(w)
        for key, expected in saved[i].items():
            assert actual[key] == expected, (i, key, expected, actual[key])

    for i, (label, k, item, color) in designs.items():
        w = switch(i)
        c = w["clothes"][k]
        assert c["id"] == item and c["colors"][0]["color"] != color, c
        call("asset_batch", items=[dict(target=c["target"], colors=[color])])
        paths[i] = rel + "/" + label + "-coordinate.png"
        exported = call("outfit", action="save", path=paths[i])
        assert Path(exported["saved"]).resolve() == (root / paths[i]).resolve()
        assert (root / paths[i]).is_file()
        call("outfit", action="save", path=paths[i], expected="ALREADY_EXISTS")
        assert exported["worn"]["clothes"][k]["colors"][0]["color"] == color
        saved[i] = fingerprint(exported["worn"])
        if i == 5:
            assert exported["worn"]["clothes"][0]["id"] == direct_top
            assert {x[0] for x in saved[i]["textures"]} >= {"clothes:top", "clothes:shoes_inner", "clothes:shoes_outer"}
        print("PASS edit and export", label, flush=True)

    # Start each import from a different outfit and verify its own native save/load and mod data.
    for i in designs:
        dest = 4 if i != 2 else 1
        check(i, call("outfit", action="load", coordinate=dest, path=paths[i])["worn"])
        check(i, switch(i))
    check(5, call("outfit", action="copy", source="casual", coordinate="Club")["worn"])
    switch(0)
    check(5, switch(4))
    assert call("undo")["count"] == 0
    print("PASS seven slots, protected paths, four native loads and modded copy", flush=True)
    card = save("outfit-regression")
    call("card_load", path=source)
    call("card_load", path=card)
    for i, (label, *_) in designs.items():
        check(i, switch(i))
        shot(label)
        print("PASS full card reload", label, flush=True)
    check(5, switch(4))
    (out / "verified.json").write_text(json.dumps(saved, indent=2), encoding="utf-8")
    call("preview", action="reset")


def main():
    global root, out, rel
    rpc("initialize", dict(protocolVersion="2025-06-18", capabilities={}, clientInfo=dict(name="maker-test", version="0.3.0")))
    rpc("notifications/initialized", {}, True)
    status = call("maker_status")
    assert status["game"]["product"] == "Koikatu" and status["makerReady"]
    if status["game"]["pid"] != int(os.environ["KKMCP_GAME_PID"]) or status["active"]["sex"] != "female":
        sys.exit("Expected the specified disposable female Maker PID")
    assert status["plugin"]["version"] == "0.3.0"
    assert Path(status["game"]["dir"]).resolve() == Path(os.environ["KOIKATU_DIR"]).resolve()
    root = Path(status["paths"]["workspace"])
    rel = "regression/v030/test-" + uuid4().hex[:10]
    out = root / rel
    out.mkdir(parents=True)
    print(out, flush=True)
    call("preview", action="reset")
    texture_regressions()
    preview_hair()
    batch()
    outfits()


if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[2] != "--disposable-maker" or not __debug__ or not os.getenv("KKMCP_GAME_PID"):
        sys.exit("Set KKMCP_GAME_PID to your disposable PID. Usage: python tests/live_maker.py SERVER_DLL --disposable-maker (replaces live character)")
    source = os.getenv("KKMCP_TEST_CARD")
    direct_top = os.getenv("KKMCP_DIRECT_TOP_ID")
    if not source or not direct_top or not os.getenv("KOIKATU_DIR"):
        sys.exit("Set KOIKATU_DIR, KKMCP_TEST_CARD (a workspace-relative path to a disposable test card) and "
                 "KKMCP_DIRECT_TOP_ID (stable id of a top with a direct main texture).")
    seq = 0
    with subprocess.Popen(["dotnet", sys.argv[1]], stdin=subprocess.PIPE, stdout=subprocess.PIPE) as server:
        main()
