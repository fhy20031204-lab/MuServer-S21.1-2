import glob, os

base = os.path.join(os.path.dirname(__file__), '..', '..', '..')
src_dir = os.path.join(base, 'S21-ChatServer', 'src')
bundle = ''
for f in glob.glob(os.path.join(src_dir, '*.cs')):
    bundle += open(f, encoding='utf-8').read()
low = bundle.lower()

checks = [
    ("[AuthManager][AddUser] All the Auth are occupied.", "Auth are occupied"),
    ("[AuthManager][AddUser] Name -> Invalid Format", "Name -> Invalid Format"),
    ("[AuthManager][DelUser] Name -> Invalid Format", "DelUser"),
    ("[RoomInfo][AddUser] Join Successfully", "RoomInfo][AddUser]"),
    ("[RoomInfo][AddUser] UserCount Overflow", "UserCount Overflow"),
    ("[RoomManager][CreateRoom] All the rooms are occupied.", "rooms are occupied"),
    ("[RoomManager][DestroyRoom]", "DestroyRoom"),
    ("[RoomManager][GetRoomUsed]", "GetRoomUsed"),
    ("[RoomManager][GetRoomUserCount]", "GetRoomUserCount"),
    ("[RoomManager][JoinUser]", "room you are trying to enter"),
    ("[RoomManager][LogoutUser]", "LogoutUser"),
    ("[DCRoomInvitationReq] Max Invitation req", "Max Invitation"),
    ("[DCRoomInvitationReq] There are no tickets.", "There are no tickets"),
    ("[Name:%s] Room : %d time Room Invitation Req", "time Room Invitation Req"),
    ("[Create Room][Name:%s][Friend:%s]", "Create Room][Name"),
    ("error-L1 : [ %s ][ %s ] RoomCreate fail", "RoomCreate fail"),
    ("[Name:%s] Auth not used.. Close", "Auth not used"),
    ("[Name:%s] [ListName:%s]", "ListName"),
    ("[CSRoomJoinUser] Join Successfully", "Join Successfully"),
    ("[CSRoomJoinUser] Req Join AuthIndex", "Req Join AuthIndex"),
    ("[CSRoomUserStateSend][Name:%s] State", "CSRoomUserStateSend"),
    ("issue a ticket #4", "issue a ticket"),
    ("[PacketInfo][0:%X]", "PacketInfo"),
    ("[SocketManager] Protocol header error", "Protocol header error"),
    ("[SocketManager] Max msg size (Type: 1, Index", "Max msg size (Type: 1, Index"),
    ("[Connection] Protocol header error", "Protocol header error (Header"),
    ("[Connection] recv() failed", "recv() failed"),
    ("[Connection] send() failed", "send() failed"),
    ("[SocketManager] closesocket() failed", "closesocket() failed"),
    ("[SocketManager] bind() failed", "bind() failed"),
    ("[SocketManager] CreateIoCompletionPort()", "CreateIoCompletionPort"),
    ("[PacketNormalUnk][Head:%X]", "PacketNormalUnk"),
    ("[PacketPerSecond] Max Packet Rechazed", "Max Packet Rechazed"),
    ("[SocketManager] [1] Protocol size error", "Protocol size error"),
    ("[Connection] Max msg size (Type:", "Max msg size (Type"),
    ("[ObjectManager][%d] AddClient", "AddClient"),
    ("[ObjectManager][%d] DelAccountInfo", "DelAccountInfo"),
    ("30 second checked. close handle", "30 second checked"),
    "[CSRoomJoinUser][Error] GetAuthIndex == false",
    "[CSRoomJoinUser][Error] gRoomManager.JoinUser < 0",
    "[CSRoomChatMsg] room no used",
]
ok = bad = 0
for item in checks:
    if isinstance(item, tuple):
        label, needle = item
    else:
        label = needle = item
    hit = needle.lower() in low
    ok += hit
    bad += (not hit)
    print(("OK  " if hit else "MISS") + "  " + label)
print(f"\ncovered={ok} missing={bad} of {len(checks)}")
