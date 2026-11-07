import struct
import zstandard

vclip = "00000002000000ae8128b52ffd20b625050074090a2e453a5c596f75547562655c21205265636f7264696e67735c67616d65706c61795c31302d323032361213522030342d35312d34332e6d70341a18547565204f63742032302030343a35313a343420323032362a0461763031323a2433373566666430662d323766352d346662632d613537622d61643965666234333033383868aae687eb9bc8970370f605780480016490018080010300c68a969cc26943d103"
aclip = "000000020000008b8128b52ffd20810904000a2e453a5c596f75547562655c21205265636f7264696e67735c67616d65706c61795c31302d323032365c31302d323012135265706c61792030342d35312d34332e6d70341a18547565204f63742032302030343a35313a343420323032362a0a4c696e6561722050434d68aae687eb9bc8970378048001649001808001980108"

def parse_clip(hexstr):
    data = bytes.fromhex(hexstr)
    version = struct.unpack(">I", data[0:4])[0]
    remainder_len = struct.unpack(">I", data[4:8])[0]
    marker = data[8]
    frame = data[9:]
    dctx = zstandard.ZstdDecompressor()
    decompressed = dctx.decompress(frame, max_output_size=100000)
    return version, remainder_len, marker, decompressed

def structured(frame):
    """Walk frame as tag(1) len(1) value(len). Print each field."""
    i = 0
    while i < len(frame):
        if i + 1 >= len(frame):
            print(f"    [TRAILING 0x{frame[i]:02x}]")
            break
        tag = frame[i]
        ln = frame[i+1]
        val = frame[i+2:i+2+ln]
        kind = "PATH" if tag == 0x0a else ("FILENAME" if tag == 0x12 else "")
        print(f"    @{i}: tag=0x{tag:02x} ({kind}) len={ln} (0x{ln:x}) -> {val!r}")
        i += 2 + ln

for name, clip in [("VIDEO", vclip), ("AUDIO", aclip)]:
    version, rlen, marker, dec = parse_clip(clip)
    print(f"=== {name} ===")
    print(f"  version={version} remainder_len={rlen} marker=0x{marker:02x} decompressed_len={len(dec)}")
    structured(dec)
    print()
