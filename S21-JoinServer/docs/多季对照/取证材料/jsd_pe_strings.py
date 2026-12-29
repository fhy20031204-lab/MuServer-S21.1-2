# JS-D: extract ASCII + UTF-16LE strings from S21 JoinServer unpacked exe (sections .rdata/.data/.text-adjacent)
import pefile, json, re, sys

EXE = r"E:\MU单机\S20S21服务端逆向\dump\unpacked_JoinServer.exe"
OUT = r"E:\MU单机\S20S21服务端逆向\_功能面对照\build\js-multiseason-20261103\jsd_exe_strings.json"

pe = pefile.PE(EXE, fast_load=True)
print("image base 0x%x" % pe.OPTIONAL_HEADER.ImageBase)
ascii_re = re.compile(rb"[\x20-\x7e]{4,}")
out = {"ascii": [], "wide": []}
for sec in pe.sections:
    name = sec.Name.rstrip(b"\x00").decode(errors="replace")
    data = sec.get_data()
    a_start = pe.OPTIONAL_HEADER.ImageBase + sec.VirtualAddress
    for m in ascii_re.finditer(data):
        s = m.group().decode("ascii")
        out["ascii"].append([hex(a_start + m.start()), name, s])
    # utf-16le: sequences of printable + 0x00
    for m in re.finditer(rb"(?:[\x20-\x7e]\x00){4,}", data):
        s = m.group().decode("utf-16le")
        out["wide"].append([hex(a_start + m.start()), name, s])
    print(name, len(data), "ascii", sum(1 for x in out["ascii"] if x[1]==name), "wide", sum(1 for x in out["wide"] if x[1]==name))

with open(OUT, "w", encoding="utf-8") as f:
    json.dump(out, f, ensure_ascii=False)
print("total ascii", len(out["ascii"]), "wide", len(out["wide"]))
