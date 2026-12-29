"""Run discriminating repair-32 regression probes in disposable source copies.

Never edits the working source or deployed server. Outputs stay under build/.
"""
from pathlib import Path
import shutil
import subprocess
import sys

repo = Path(__file__).resolve().parents[2]
root = repo / "build" / "cs32-mutations"
root.mkdir(parents=True, exist_ok=True)


def replace_once(text, before, after):
    if before not in text:
        raise RuntimeError(f"mutation anchor missing: {before[:80]}")
    return text.replace(before, after, 1)


def omit_slot_rollback(text):
    start = text.index("if (!TryReserveSlot())")
    return text[:start] + replace_once(text[start:], "ReleaseIpSlot(address);", "// mutation: omit rollback")


def omit_hwid_close(text):
    start = text.index("private void LogHardwareId(")
    end = text.index("internal static bool TryDecodeHardwareId", start)
    return text[:start] + replace_once(text[start:end], "        Dispose();", "        // mutation: leave connection open") + text[end:]


cases = [
    ("b27-no-rollback", "ConnectServerHost.cs", omit_slot_rollback),
    ("hwid-no-close", "ClientSession.cs", omit_hwid_close),
    ("idle-zero-threshold", "ConnectServerHost.cs", lambda s: replace_once(s,
        "private const long IdleKickMilliseconds = 0x493E0;", "private const long IdleKickMilliseconds = 0;")),
    ("dispose-no-owner", "ClientSession.cs", lambda s: replace_once(s,
        "Interlocked.Exchange(ref _disposeFlag, 1) != 0", "Index < 0")),
    ("fin-no-audit", "ClientSession.cs", lambda s: replace_once(s,
        '_host.NoteDisconnect(this, "CSocketManager::ServerWorkerThread", 754);', "// mutation: no FIN audit")),
]
def old_udp(text):
    text = replace_once(text, "head = _buffer[offset + 2];",
                        "head = offset + 2 < _count ? _buffer[offset + 2] : (byte)0;")
    return replace_once(text, "            if (_count < 3)\n            {\n                break;\n            }\n", "")
cases.append(("udp-old-parser", "UdpFrameReader.cs", old_udp))

results = []
for name, filename, mutate in cases:
    case = root / name
    src = case / "S21-ConnectServer/src"
    common = case / "Common/Protocol/src"
    tests = case / "S21-ConnectServer/tests"
    src.mkdir(parents=True, exist_ok=True)
    common.mkdir(parents=True, exist_ok=True)
    tests.mkdir(parents=True, exist_ok=True)
    for origin, destination in [(repo / "S21-ConnectServer/src", src), (repo / "Common/Protocol/src", common),
                                (repo / "S21-ConnectServer/tests", tests)]:
        for file in origin.iterdir():
            if file.is_file() and file.suffix in {".cs", ".csproj", ".ini", ".dat", ".template"}:
                shutil.copy2(file, destination / file.name)
    for filename_at_root in ["Directory.Build.props", "NuGet.Config"]:
        shutil.copy2(repo / filename_at_root, case / filename_at_root)
    target = src / filename
    target.write_text(mutate(target.read_text(encoding="utf-8-sig")), encoding="utf-8")
    project = tests / "MuServer.ConnectServer.Tests.csproj"
    build = subprocess.run(["dotnet", "build", str(project), "-c", "Release", "--nologo"],
                           capture_output=True, timeout=60)
    (case / "build.log").write_bytes(build.stdout + build.stderr)
    if build.returncode:
        results.append((name, False, "BUILD FAILED (invalid probe)"))
        print(name, "BUILD FAILED", flush=True)
        continue
    test = subprocess.run(["dotnet", str(tests / "bin/Release/net8.0/win-x64/MuServer.ConnectServer.Tests.dll"), "--self-test"],
                          capture_output=True, timeout=120)
    output = test.stdout.decode("utf-8", errors="replace")
    (case / "self-test.log").write_bytes(test.stdout + test.stderr)
    failures = [line.strip() for line in output.splitlines() if "[FAIL]" in line]
    detected = test.returncode != 0 and bool(failures)
    results.append((name, detected, " / ".join(failures)))
    print(name, "DETECTED" if detected else "MISSED", " / ".join(failures), flush=True)

summary = "# Repair 32 mutation results\n\n| Probe | Detected | Failing assertions |\n|---|---|---|\n"
summary += "".join(f"| {name} | {ok} | {detail} |\n" for name, ok, detail in results)
(root / "results.md").write_text(summary, encoding="utf-8")
sys.exit(0 if all(ok for _, ok, _ in results) else 1)
