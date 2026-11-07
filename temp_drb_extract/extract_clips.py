import re

with open("xml_out/MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml", encoding="utf-8") as f:
    xml = f.read()

clips = re.findall(r"<Clip>([0-9A-Fa-f]+)</Clip>", xml)
print(f"Found {len(clips)} Clip elements")
for i, c in enumerate(clips):
    print(f"clip[{i}]: {c}")
