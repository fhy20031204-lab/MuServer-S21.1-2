"""Isolated subprocess checks for repair 32; never starts the production instance."""
import argparse
import ctypes
from ctypes import wintypes
import json
from pathlib import Path
import shutil
import socket
import struct
import subprocess
import time

repo = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument("--output", type=Path, default=repo / "S21-ConnectServer/src/bin/Release/net8.0/win-x64")
args = parser.parse_args()
root = repo / "build" / ("cs32-runtime-" + time.strftime("%Y%m%d-%H%M%S"))
root.mkdir(parents=True)
results = []


def stage(name):
    folder = root / name
    folder.mkdir()
    for file in args.output.iterdir():
        if file.is_file():
            shutil.copy2(file, folder / file.name)
    return folder


def command(folder, *extra):
    return ["dotnet", str(folder / "ConnectServer.Rewrite.dll"), *extra]


def wait_for(condition, timeout=6):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if condition():
            return
        time.sleep(0.03)
    raise AssertionError("condition timed out")


def port(kind):
    with socket.socket(socket.AF_INET, kind) as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def receive(peer, count):
    data = b""
    while len(data) < count:
        block = peer.recv(count - len(data))
        if not block:
            raise AssertionError("unexpected EOF")
        data += block
    return data


def check(name, fn):
    fn()
    results.append(name)
    print("PASS", name, flush=True)


def locked_config():
    folder = stage("locked-config")
    config = folder / "locked.ini"
    config.write_text("[ConnectServerInfo]\n", encoding="ascii")
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateFileW
    create.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, wintypes.LPVOID,
                       wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
    create.restype = wintypes.HANDLE
    close = kernel.CloseHandle
    close.argtypes = [wintypes.HANDLE]
    handle = create(str(config), 0x80000000, 0, None, 3, 0, None)
    assert handle != wintypes.HANDLE(-1).value, ctypes.get_last_error()
    try:
        child = subprocess.run(command(folder, "--config", str(config)), capture_output=True, timeout=10)
    finally:
        close(handle)
    (folder / "captured.log").write_bytes(child.stdout + child.stderr)
    assert child.returncode == 1 and b"Fatal:" in child.stdout + child.stderr


def failed_log():
    folder = stage("unwritable-log")
    (folder / "LOG").write_text("blocks log directory creation", encoding="ascii")
    child = subprocess.run(command(folder), capture_output=True, timeout=10)
    (folder / "captured.log").write_bytes(child.stdout + child.stderr)
    assert child.returncode == 1 and b"Fatal:" in child.stderr


def handshake_and_shutdown():
    folder = stage("live")
    tcp, udp = port(socket.SOCK_STREAM), port(socket.SOCK_DGRAM)
    (folder / "ConnectServer.ini").write_text(
        f"[ConnectServerInfo]\nConnectServerPortTCP={tcp}\nConnectServerPortUDP={udp}\n"
        "AntiDdosAutoBan=0\nMaxIpConnection=50\nVersion=1.04.05\nDisconnectLog=1\n", encoding="ascii")
    (folder / "ServerList.dat").write_text(
        '20 0 "GS20" "192.168.200.100" 55901 "SHOW"\n'
        '21 0 "GS21" "192.168.200.100" 55902 "SHOW"\nend\n', encoding="ascii")
    clients = []
    with (folder / "stdout.log").open("wb") as out, (folder / "stderr.log").open("wb") as err:
        child = subprocess.Popen(command(folder), stdout=out, stderr=err, creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            def connect():
                try:
                    peer = socket.create_connection(("127.0.0.1", tcp), timeout=2)
                    peer.settimeout(3)
                    clients.append(peer)
                    return True
                except OSError:
                    return False
            wait_for(connect)
            first = clients[0]
            assert receive(first, 4) == bytes.fromhex("C1 04 00 01")
            first.sendall(bytes.fromhex("C1 06 05 01 04 05"))
            assert receive(first, 4) == bytes.fromhex("C1 04 02 01")
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
                def gs(code):
                    packet = bytearray(16)
                    packet[:3] = bytes.fromhex("C1 10 01")
                    struct.pack_into("<H", packet, 4, code)
                    packet[6] = 7
                    return packet
                sender.sendto(gs(20) + gs(21) + bytes.fromhex("C1 08 02 00 64 00 00 00"), ("127.0.0.1", udp))
            status_path = folder / "runtime/status.json"
            def status_ready():
                try:
                    return json.loads(status_path.read_text())["visibleServerCount"] == 2
                except (OSError, ValueError, KeyError):
                    return False
            wait_for(status_ready)
            first.sendall(bytes.fromhex("C1 04 F4 06"))
            header = receive(first, 4)
            size = int.from_bytes(header[1:3], "big")
            listing = header + receive(first, size - 4)
            assert size == 15 and listing[3:5] == bytes.fromhex("F4 06")
            assert int.from_bytes(listing[5:7], "big") == 2
            assert [int.from_bytes(listing[i:i+2], "little") for i in [7, 11]] == [20, 21]
            assert receive(first, 8) == bytes.fromhex("C2 00 08 FF 01 00 00 00")
            first.sendall(bytes.fromhex("C1 06 F4 03 14 00"))
            info = receive(first, 22)
            assert info[:4] == bytes.fromhex("C1 16 F4 03")
            assert info[4:20].rstrip(b"\0") == b"192.168.200.100"
            assert int.from_bytes(info[20:22], "little") == 55901
            for _ in range(19):
                peer = socket.create_connection(("127.0.0.1", tcp), timeout=3)
                peer.settimeout(3)
                clients.append(peer)
                assert receive(peer, 4) == bytes.fromhex("C1 04 00 01")
            (folder / "runtime/stop.request").write_text("", encoding="ascii")
            assert child.wait(timeout=10) == 0
            stopped = json.loads(status_path.read_text())
            assert stopped["running"] is False and stopped["liveSessions"] == 0 and stopped["stoppedAt"]
            for peer in clients:
                try:
                    assert peer.recv(1) == b""
                except ConnectionResetError:
                    pass
            with socket.socket() as probe:
                assert probe.connect_ex(("127.0.0.1", tcp)) != 0
        finally:
            for peer in clients:
                peer.close()
            if child.poll() is None:
                child.kill()
                child.wait(timeout=5)


check("START-01 locked ini -> Fatal and exit 1", locked_config)
check("START-01 log creation failure -> stderr Fatal and exit 1", failed_log)
check("real subprocess: version -> coalesced GS/JS UDP -> list/select -> 20-session graceful stop", handshake_and_shutdown)
(root / "results.md").write_text("# Repair 32 runtime checks\n\n" + "".join(f"- PASS: {name}\n" for name in results), encoding="utf-8")
print(root, flush=True)
