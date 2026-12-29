"""Reproduce shop route initialization and static tax evidence without running native code."""
import hashlib
import json
import re
import struct
from pathlib import Path

root = Path(__file__).resolve().parents[2]
index = {}
for file in sorted((root / "ida_pseudo/GameServer_pseudo").glob("shard_*.json")):
    index.update(json.loads(file.read_text(encoding="utf-8")))

sources = {address: index[address] for address in (
    "0x140275040", "0x14027b780", "0x14027e120", "0x1404e2140", "0x1404e21c0")}
assert "*(_BYTE *)(a1 + 72) = 0;" in sources["0x140275040"]
assert "sub_140275040((__int64)v43)" in sources["0x14027b780"]
assert re.search(r"char v43\[8\].*rsp\+50h", sources["0x14027b780"])
assert re.search(r"char v50;.*rsp\+98h", sources["0x14027b780"])
assert "v57 = v50;" in sources["0x14027b780"]
assert "*(_BYTE *)(v13 + 136) = *(_BYTE *)(Buf2_1 + 104);" in sources["0x14027e120"]

binary = root / "dump/unpacked_GameServer.exe"
image = binary.read_bytes()
pe = struct.unpack_from("<I", image, 0x3C)[0]
section_count = struct.unpack_from("<H", image, pe + 6)[0]
optional_size = struct.unpack_from("<H", image, pe + 20)[0]
optional = pe + 24
image_base = struct.unpack_from("<Q", image, optional + 24)[0]
tax_va = 0x1444D44CC
tax_rva = tax_va - image_base
tax_offset = None
for i in range(section_count):
    section = optional + optional_size + i * 40
    virtual_size, rva, raw_size, raw_offset = struct.unpack_from("<IIII", image, section + 8)
    if rva <= tax_rva and tax_rva + 4 <= rva + raw_size:
        tax_offset = raw_offset + tax_rva - rva
        break
assert tax_offset is not None
tax = struct.unpack_from("<i", image, tax_offset)[0]
result = {
    "ordinaryD8Route": 0,
    "routeProof": ["275040 temp+72=0", "27B780 v43@rsp50 +72 = v50@rsp98", "27B780 v57=v50", "27E120 node+136=pair+104"],
    "taxImage": str(binary.relative_to(root)),
    "taxImageSha256": hashlib.sha256(image).hexdigest(),
    "taxVa": hex(tax_va), "taxFileOffset": hex(tax_offset), "taxBytes": image[tax_offset:tax_offset+4].hex(),
    "staticTaxRate": tax,
    "limits": "Static initialization only. Other producers of node+136 and runtime writes to tax remain untraced.",
    "functionSha256": {k: hashlib.sha256(v.encode()).hexdigest() for k, v in sources.items()},
}
output = root / "S21-EXDataServer/docs/evidence/repair37/native-evidence.json"
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(json.dumps({"ordinaryD8Route": 0, "staticTaxRate": tax, "taxBytes": result["taxBytes"]}))
