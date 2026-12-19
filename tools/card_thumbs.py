"""Extract the card image and the face image embedded in a Koikatsu character card (stdlib only).
Usage: python -I tools/card_thumbs.py card.png outdir"""
import sys, os, struct

SIG = b"\x89PNG\r\n\x1a\n"

def png_end(data, start):
    pos = start + 8
    while pos < len(data):
        n = struct.unpack(">I", data[pos:pos + 4])[0]
        typ = data[pos + 4:pos + 8]
        pos += 12 + n
        if typ == b"IEND":
            return pos
    raise ValueError("unterminated PNG")

def main(path, out):
    data = open(path, "rb").read()
    os.makedirs(out, exist_ok=True)
    end1 = png_end(data, 0)
    open(os.path.join(out, "card.png"), "wb").write(data[:end1])
    marker = "\u3010KoiKatuChara\u3011".encode("utf-8")
    m = data.find(marker, end1)
    if m < 0:
        print("marker not found"); return 1
    # after the marker: version string (length-prefixed), then int32 face-image length + face PNG
    pos = m + len(marker)
    vlen = data[pos]; pos += 1 + vlen
    face_len = struct.unpack("<i", data[pos:pos + 4])[0]; pos += 4
    face = data[pos:pos + face_len]
    ok = face.startswith(SIG)
    open(os.path.join(out, "face.png"), "wb").write(face if ok else b"")
    print("card.png", end1, "bytes; face.png", face_len, "bytes", "ok" if ok else "NOT A PNG")
    return 0 if ok else 2

if __name__ == "__main__":
    sys.exit(main(sys.argv[1], sys.argv[2]))
