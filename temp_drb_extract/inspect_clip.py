import sys, os

root = "temp_drb_extract/template_extract"
xml_path = os.path.join(root, "MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml")
print("exists:", os.path.exists(xml_path))

with open(xml_path, "rb") as f:
    data = f.read()

i = data.find(b"<Clip>")
j = data.find(b"</Clip>", i)
raw = data[i+6:j]
out = []
out.append("Clip text length (bytes): " + str(len(raw)))
out.append("First 40 bytes hex: " + raw[:40].hex())
out.append("First 80 bytes hex: " + raw[:80].hex())
out.append("Marker byte at 8: 0x" + format(raw[8], "02x"))
out.append("Bytes 0-11: " + raw[:12].hex())
# Look for the path/tag region
out.append("Contains 'Recording': " + str(b"Recording" in raw))
open(os.path.join(root, "diag_clip.txt"), "w").write("\n".join(out))
print("\n".join(out))
