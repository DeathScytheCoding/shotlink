import zstandard, sys, os

def walk(path):
    d = open(path, "rb").read()
    i = d.find(b"<Clip>")
    j = d.find(b"</Clip>", i)
    raw = d[i + 6:j]
    blob = bytes.fromhex(raw.decode())
    print("===", path)
    print("blob len", len(blob))
    print("ver", int.from_bytes(blob[0:4], "big"),
          "rem", int.from_bytes(blob[4:8], "big"),
          "marker", format(blob[8], "02x"))
    c = zstandard.ZstdDecompressor()
    body = c.decompress(blob[9:])
    print("body len", len(body))
    idx = 0
    while idx + 2 <= len(body):
        tag = body[idx]
        ln = body[idx + 1]
        val = body[idx + 2:idx + 2 + ln]
        try:
            s = val.decode("utf-8")
        except Exception:
            s = "<nonutf8 len " + str(ln) + ">"
        print("  tag 0x%02x len %d = %r" % (tag, ln, s))
        idx += 2 + ln

base = "template_extract/MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml"
walk(base)
