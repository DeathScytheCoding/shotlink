import zstandard

def dump(path):
    d = open(path, "rb").read()
    # find all <Clip>...</Clip>
    clips = []
    i = 0
    while True:
        s = d.find(b"<Clip>", i)
        if s < 0:
            break
        e = d.find(b"</Clip>", s)
        clips.append(d[s+6:e])
        i = e + 1
    for idx, raw in enumerate(clips):
        blob = bytes.fromhex(raw.decode())
        print("  clip[%d] hexlen=%d bloblen=%d ver=%d rem=%d marker=0x%02x" % (
            idx, len(raw), len(blob),
            int.from_bytes(blob[0:4], "big"),
            int.from_bytes(blob[4:8], "big"),
            blob[8]))
        c = zstandard.ZstdDecompressor()
        body = c.decompress(blob[9:])
        j = 0
        while j + 2 <= len(body):
            tag = body[j]; ln = body[j+1]
            try: val = body[j+2:j+2+ln].decode("utf-8")
            except Exception: val = "<bin %d>" % ln
            print("      tag 0x%02x len %d = %r" % (tag, ln, val))
            j += 2 + ln

dump("template_extract/MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml")
