"""Smoke deployed CS plus byte-identical staged JS with an offline repository.

Uses real configured CS ports and a GS wire peer; never accesses the database.
All test logs/status are isolated below build/cs-repair35/deployment-smoke/.
"""
from pathlib import Path
import hashlib
import json
import shutil
import socket
import struct
import subprocess
import threading
import time

repo = Path(__file__).resolve().parents[2]
deployed = repo.parent / "S21/RewrittenServers"
root = repo / "build/cs-repair35/deployment-smoke"
root.mkdir(parents=True, exist_ok=True)
(root / "result.json").write_text('{"passed":false,"status":"running"}', encoding="utf-8")
js_root = root / "JoinServer"
js_root.mkdir(exist_ok=True)
manifest = json.loads((repo / "build/cs-repair35/release/manifest.json").read_text(encoding="utf-8-sig"))
for entry in manifest["files"]:
    actual = deployed / entry["path"]
    assert hashlib.sha256(actual.read_bytes()).hexdigest().upper() == entry["sha256"].upper(), actual
    if entry["path"].replace("\\", "/").startswith("JoinServer/"):
        destination = js_root / Path(entry["path"]).relative_to("JoinServer")
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(actual, destination)

join_port = manifest["joinServerPort"]
tcp_port, udp_port = 44405, 55557
for port in (join_port, tcp_port):
    with socket.socket() as check:
        assert check.connect_ex(("127.0.0.1", port)) != 0, f"Port already in use: {port}"
config = js_root / "offline-smoke.ini"
config.write_text(
    f"[JoinServerInfo]\nJoinServerPort={join_port}\nConnectServerAddress=127.0.0.1\n"
    f"ConnectServerPortUDP={udp_port}\nCaptureOnly=1\nDispatchHeadsWhileCaptureOnly=00,05,20,50\n"
    "AllowableIpList=AllowableIpList.txt\nAllowConectionManagerList=AllowConectionManagerList.txt\n"
    "ListHotReload=0\n", encoding="ascii")


def connect(port):
    deadline = time.monotonic() + 8
    while time.monotonic() < deadline:
        try:
            return socket.create_connection(("127.0.0.1", port), timeout=3)
        except OSError:
            time.sleep(0.05)
    raise AssertionError(f"listener not ready: {port}")


def exact(peer, count):
    data = b""
    while len(data) < count:
        block = peer.recv(count - len(data))
        assert block, "unexpected EOF"
        data += block
    return data


def frame(peer):
    prefix = exact(peer, 2)
    if prefix[0] == 0xC2:
        prefix += exact(peer, 1)
        length = int.from_bytes(prefix[1:3], "big")
    else:
        assert prefix[0] == 0xC1, prefix.hex()
        length = prefix[1]
    return prefix + exact(peer, length - len(prefix))


stop = threading.Event()


def heartbeat():
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
        packet = bytearray(16)
        packet[:3] = b"\xc1\x10\x01"
        struct.pack_into("<H", packet, 4, 20)
        packet[6] = 70
        while not stop.wait(0.1):
            udp.sendto(packet, ("127.0.0.1", udp_port))


processes = []
outputs = []
try:
    for name, command, directory in (
        ("js", ["dotnet", str(js_root / "JoinServer.Rewrite.dll"), "--config", str(config), "--run-for-ms", "20000"], js_root),
        ("cs", ["dotnet", str(deployed / "ConnectServer/ConnectServer.Rewrite.dll"), "--config", str(deployed / "ConnectServer/ConnectServer.ini"),
                "--log-root", str(root / "cs-log"), "--run-for-ms", "20000"], deployed / "ConnectServer"),
    ):
        output = (root / f"{name}-stdout.log").open("wb")
        outputs.append(output)
        processes.append(subprocess.Popen(command, cwd=directory, stdout=output, stderr=subprocess.STDOUT,
                                          creationflags=subprocess.CREATE_NO_WINDOW))
    sender = threading.Thread(target=heartbeat, daemon=True)
    sender.start()
    with connect(join_port) as gs, connect(tcp_port) as client:
        registration = bytearray(58)
        registration[:4] = b"\xc1\x3a\x00\x01"
        struct.pack_into("<H", registration, 4, 55901)
        registration[6:13] = b"SmokeGS"
        struct.pack_into("<H", registration, 56, 20)
        gs.sendall(registration)
        assert frame(gs) == bytes.fromhex("C1 08 00 01 00 00 00 00")
        assert exact(client, 4) == bytes.fromhex("C1 04 00 01")
        deadline = time.monotonic() + 8
        count = 0
        while time.monotonic() < deadline:
            client.sendall(bytes.fromhex("C1 04 F4 06"))
            listing = frame(client)
            count = int.from_bytes(listing[5:7], "big")
            if count:
                companion = frame(client)
                assert companion == bytes.fromhex("C2 00 08 FF 01 00 00 00"), companion.hex()
                break
            time.sleep(0.25)
        assert count > 0, "CS list gate stayed closed"
        client.sendall(bytes.fromhex("C1 06 F4 03 14 00"))
        selection = frame(client)
        assert len(selection) == 22 and selection[2:4] == bytes.fromhex("F4 03")
        advertised_address = selection[4:20].split(b"\0", 1)[0].decode("ascii")
        advertised_port = struct.unpack_from("<H", selection, 20)[0]
        hwid = b"0123ABCD-4567EF01-23456789-ABCDEF01-23456789-ABCDEF01-23456789-ABCDEF01"
        plain = hwid.ljust(74, b"\0")
        encrypted = bytes(value ^ (0xFD, 0x48, 0xFF)[index % 3] for index, value in enumerate(plain))
        client.sendall(bytes.fromhex("C1 4E 01 FF") + encrypted)
        report = frame(gs)
        assert len(report) == 93 and report[:3] == bytes.fromhex("C1 5D 50")
        assert report[19:] == plain
        result = dict(passed=True, deployedManifestFiles=len(manifest["files"]), csTcp=tcp_port,
                      csUdp=udp_port, joinServerPort=join_port, listCount=count,
                      selectionBytes=len(selection), advertisedAddress=advertised_address,
                      advertisedPort=advertised_port, hwidReportBytes=len(report),
                      jsRepository="offline test double", gs="registered wire peer", databaseTested=False)
finally:
    stop.set()
    for path in (root / "cs-log/runtime/stop.request", js_root / "runtime/stop.request"):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text("stop", encoding="ascii")
    for child in processes:
        try:
            child.wait(timeout=6)
        except subprocess.TimeoutExpired:
            child.kill()
            child.wait(timeout=3)
    for output in outputs:
        output.close()
    assert all(child.returncode == 0 for child in processes), "smoke subprocess failed"

(root / "result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
print(json.dumps(result), flush=True)
