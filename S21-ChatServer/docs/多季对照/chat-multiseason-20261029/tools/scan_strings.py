"""独立复算：在 S21U / S20U / S21A / 两个加壳件里逐一搜索业务字符串。
不经 Ghidra、不经 IDA，直接字节扫（ASCII）。输出 JSON。
"""
import json
import pefile

FILES = {
    "S21U": r"dump/unpacked_chatserver.exe",
    "S20U": r"dump/s20_unpacked/ChatServerU.exe",
    "S21A": r"dump/ChatServerU.exe",
    "S21P": r"dump/ChatServer.exe",
    "S20P": r"reference/MU-S20.2-3-server_re/vm_output/ChatServer_Original_Probe_2026-07-20/Original/ChatServer.exe",
}

NEEDLES = [
    b"30 second checked",
    b"issue a ticket #4",
    b"issue a ticket #5",
    b"room no used",
    b"room out of range",
    b"Max Invitation req",
    b"Max msg size",
    b"[PacketNormalUnk][Head:%X]",
    b"[PacketPerSecond] Max Packet Rechazed PacketCount[",
    b"[CSRoomChatMsg]",
    b"[Name:%s][Room:%d][MSG:%s]",
    b"[DCRoomInvitationReq]",
    b"[RoomInfo][AddUser] Join Successfully",
    b"[RoomInfo][AddUser] UserCount Overflow",
    b"deleted correctly",
    b"room Del User.",
    b"ChatServerPortTCP",
    b"ChatServerPort",
    b"MaxPacketPerSecond",
    b"ControlIPActive",
    b"MaxIpConnection",
    b"CustomerName",
    b"EuropeLicenseServer",
    b"NewLicenseServer",
    b"MESSAGE_LOG",
    b"BANNED_IP",
    b"PACKET_LOG",
    b"ChatServerInfo",
    b"DSProtocol.cpp",
    b"[CSRoomJoinUser]",
    b"[AuthIndex:",
    b"[PacketPerSecond]",
    b"LogoutUser",
    b"gRoomManager.JoinUser",
]


def secmap(pe):
    out = []
    for s in pe.sections:
        out.append((s.VirtualAddress, max(s.Misc_VirtualSize, s.SizeOfRawData),
                    s.PointerToRawData, s.SizeOfRawData, s.Name.rstrip(b"\0").decode("latin1") or "<noname>"))
    return out


def main():
    res = {}
    for tag, path in FILES.items():
        pe = pefile.PE(path, fast_load=True)
        data = pe.__data__
        base = pe.OPTIONAL_HEADER.ImageBase
        secs = secmap(pe)
        hits = {}
        for n in NEEDLES:
            pos, found = 0, []
            while True:
                i = data.find(n, pos)
                if i < 0:
                    break
                found.append(i)
                pos = i + 1
            entry = {"count": len(found), "vas": []}
            for off in found[:4]:
                va = None
                for sva, vsz, praw, rsz, nm in secs:
                    if praw <= off < praw + rsz:
                        va = hex(base + sva + (off - praw))
                        entry["section"] = nm
                        break
                entry["vas"].append(va)
            hits[n.decode("latin1")] = entry
        res[tag] = hits
    print(json.dumps(res, indent=1))


if __name__ == "__main__":
    main()
