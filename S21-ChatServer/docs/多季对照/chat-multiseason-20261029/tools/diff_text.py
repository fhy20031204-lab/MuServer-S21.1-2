"""独立复算：S21U vs S20U 的 .text 逐字节差异 + 聊天主链逐函数 SHA。
只读，不写仓库其它位置。输出 JSON 到 stdout。
"""
import hashlib
import json
import struct
import sys

import pefile

S21 = r"dump/unpacked_chatserver.exe"
S20 = r"dump/s20_unpacked/ChatServerU.exe"
S21A = r"dump/ChatServerU.exe"

# 总账/二进制差异档点名的聊天主链（起点，终点取函数边界）
CHAINS = [
    (0x14000F9C0, 0x14000FDD0, "DESX key load + Xor32 init"),
    (0x14000F5E0, 0x14000F6B0, "DESX decrypt wrapper"),
    (0x140014870, 0x140015240, "C1..C4 framing / rate"),
    (0x14000B300, 0x14000B6B0, "client dispatcher"),
    (0x14000A660, 0x14000AC20, "chat + A2 reinvite"),
    (0x14000AC20, 0x14000AF70, "auth handler"),
    (0x140013930, 0x1400139A0, "log thread"),
    (0x14000C140, 0x14000C370, "log write"),
    (0x140009540, 0x1400099B0, "config loader"),
    (0x140016860, 0x140016950, "listen"),
    (0x14000F180, 0x14000F1E0, "dispatch 2048 cap"),
    (0x140013550, 0x140013610, "empty room 10s"),
    (0x1400067C0, 0x1400069E0, "30s idle reaper"),
    (0x140015240, 0x1400158C0, "send failure branch"),
    (0x14001B0E0, 0x14001B210, "DESX direction swap"),
    (0x1400165A0, 0x1400166D0, "queue consumer"),
    (0x140009C70, 0x140009FF0, "upstream read"),
    (0x140009FF0, 0x14000A2E0, "send wrapper"),
    (0x14000B6B0, 0x14000B740, "EX register frame"),
    (0x14000BF80, 0x14000C010, "Join register frame"),
    (0x140012E30, 0x140012EE0, "room slot cleanup"),
    # 第二轮扩样：本轮新增的取证锚点，边界取 shard 函数起点
    (0x14000F6F0, 0x14000F7C0, "DESX encrypt wrapper"),
    (0x14000F7C0, 0x14000F8D0, "Xor32 decode wrapper"),
    (0x140016130, 0x1400161A0, "WSAAccept condition (ControlIPActive)"),
    (0x1400161A0, 0x1400165A0, "accept thread"),
    (0x140012BD0, 0x140012DF0, "RoomManager AddUser (10 cap / slot0 overwrite)"),
    (0x140012FF0, 0x140013070, "FindByName strcmp"),
    (0x140013610, 0x140013700, "LogoutUser"),
    (0x140006370, 0x140006490, "AuthGet"),
    (0x140006490, 0x140006570, "auth 30s expiry sweep"),
    (0x140006010, 0x140006200, "AuthAdd / pending store"),
    (0x14000BF20, 0x14000BF80, "upstream dispatcher 0x50/0xA0/0xA1"),
    (0x14000B980, 0x14000BCB0, "A0 create room (double answer)"),
    (0x14000BCB0, 0x14000BF20, "A1 invitation"),
    (0x14000C010, 0x14000C050, "0x50 ip allow"),
    (0x14000C370, 0x14000C6F0, "log write HH:MM:SS + slot file"),
    (0x14000C140, 0x14000C370, "log slot register (<2 gate)"),
    (0x1400139A0, 0x140013AE0, "log ring enqueue"),
    (0x140017240, 0x1400173C0, "main-log formatter"),
    (0x140016A90, 0x140016B80, "client slot alloc (0..9999 + 10s)"),
    (0x140016EC0, 0x1400170C0, "DelClient"),
    (0x14000CCF0, 0x14000CE50, "TopLevelExceptionFilter (minidump)"),
]


def load(path):
    pe = pefile.PE(path, fast_load=True)
    base = pe.OPTIONAL_HEADER.ImageBase
    secs = []
    for s in pe.sections:
        secs.append((base + s.VirtualAddress, s.Misc_VirtualSize,
                     s.PointerToRawData, s.SizeOfRawData, s.Name.rstrip(b"\0").decode("latin1")))
    data = pe.__data__
    return pe, base, secs, data


def rva2off(secs, base, va):
    rva = va - base
    for sva, vsz, praw, rsz, name in secs:
        if sva - base <= rva < (sva - base) + max(vsz, rsz):
            return praw + (rva - (sva - base))
    raise KeyError(hex(va))


def read(secs, base, data, va, ln):
    off = rva2off(secs, base, va)
    return data[off:off + ln]


def main():
    pe21, b21, s21, d21 = load(S21)
    pe20, b20, s20, d20 = load(S20)
    pe21a, b21a, s21a, d21a = load(S21A)
    out = {"files": {}}
    for tag, path, pe in (("S21U", S21, pe21), ("S20U", S20, pe20), ("S21A", S21A, pe21a)):
        out["files"][tag] = {
            "size": len(pe.__data__),
            "timestamp": pe.FILE_HEADER.TimeDateStamp,
            "checksum": hex(pe.OPTIONAL_HEADER.CheckSum),
            "size_of_image": hex(pe.OPTIONAL_HEADER.SizeOfImage),
            "entry": hex(pe.OPTIONAL_HEADER.AddressOfEntryPoint),
        }
    # sections detail
    for tag, secs, base in (("S21U", s21, b21), ("S20U", s20, b20), ("S21A", s21a, b21a)):
        out["files"][tag]["sections"] = [
            {"name": n, "va": hex(va - base), "vsize": vsz, "rawptr": hex(p), "rawsize": r}
            for va, vsz, p, r, n in secs
        ]

    # .text 逐字节（RVA 0x1000..0x2B0F7，长度 172279）
    start, length = 0x140001000, 172279
    t21 = read(s21, b21, d21, start, length)
    t20 = read(s20, b20, d20, start, length)
    t21a = read(s21a, b21a, d21a, start, length)
    diffs = [i for i in range(length) if t21[i] != t20[i]]
    out["text"] = {
        "base": hex(start), "length": length,
        "diff_bytes_21_vs_20": len(diffs),
        "diff_ranges": [],
        "sha21": hashlib.sha256(t21).hexdigest()[:16],
        "sha20": hashlib.sha256(t20).hexdigest()[:16],
        "sha21a": hashlib.sha256(t21a).hexdigest()[:16],
        "diff_bytes_21a_vs_20": sum(1 for i in range(length) if t21a[i] != t20[i]),
    }
    if diffs:
        groups, cur = [], [diffs[0], diffs[0]]
        for i in diffs[1:]:
            if i == cur[1] + 1:
                cur[1] = i
            else:
                groups.append(tuple(cur)); cur = [i, i]
        groups.append(tuple(cur))
        out["text"]["diff_ranges"] = [
            {"rva": hex(start + a), "len": b - a + 1,
             "s21": t21[a:b + 1].hex().upper(), "s20": t20[a:b + 1].hex().upper()}
            for a, b in groups
        ]

    # 主链逐函数
    chains = []
    for s, e, label in CHAINS:
        ln = e - s
        a21 = read(s21, b21, d21, s, ln)
        a20 = read(s20, b20, d20, s, ln)
        a21a = read(s21a, b21a, d21a, s, ln)
        chains.append({
            "start": hex(s), "end": hex(e), "size": ln, "label": label,
            "sha21": hashlib.sha256(a21).hexdigest()[:16],
            "sha20": hashlib.sha256(a20).hexdigest()[:16],
            "sha21a": hashlib.sha256(a21a).hexdigest()[:16],
            "diff_21_vs_20": sum(1 for x, y in zip(a21, a20) if x != y),
            "diff_21a_vs_20": sum(1 for x, y in zip(a21a, a20) if x != y),
        })
    out["chains"] = chains
    print(json.dumps(out, indent=1))


if __name__ == "__main__":
    main()
