"""Prove audit-34 regressions detect broken behavior in isolated source copies."""
from pathlib import Path
import json
import shutil
import subprocess
import sys

repo = Path(__file__).resolve().parents[2]
output = repo / "build/cs-repair34/mutations"
output.mkdir(parents=True, exist_ok=True)


def replace_once(source, before, after):
    if source.count(before) != 1:
        raise RuntimeError(f"mutation must have one anchor: {before[:100]}")
    return source.replace(before, after, 1)


cases = [
    ("hwid-unconditional", "S21-ConnectServer/src/ConnectServerHost.cs",
     "if (_antiDdos.RegisterHardwareId(session.Address, session.Hwid))",
     "if (session.Hwid.Length != 0 || _antiDdos.RegisterHardwareId(session.Address, session.Hwid))"),
    ("tcp-gate-omitted", "S21-ConnectServer/src/ConnectServerHost.cs",
     "JoinLinkConnected &&", "/* mutation: TCP gate omitted */"),
    ("legal-sub-not-awaited", "Common/Protocol/src/MuPacketStreamDecoder.cs",
     "if (_buffer.Count < headerSize + 1)\n        {\n            return true;",
     "if (_buffer.Count < headerSize + 1)\n        {\n            subAvailable = true; return true;"),
    ("queue-unbounded", "S21-ConnectServer/src/JoinLinkSendQueue.cs",
     "if (_closed || packet.Length > _capacityBytes - _pendingBytes) return false;",
     "if (_closed) return false;"),
    ("selection-ignores-override", "S21-ConnectServer/src/ClientSession.cs",
     "!_host.JoinServerAllowsClientRequests)",
     "(!joinServerOnline || joinServerLoad > 0x400))"),
    ("stop-request-no-cancel", "S21-ConnectServer/src/Program.cs",
     "                cancellation.Cancel();\n                try\n",
     "                // mutation: no cancellation\n                try\n"),
]

results = []
for name, relative, before, after in cases:
    case = output / name
    case.mkdir(exist_ok=True)
    for directory in ("S21-ConnectServer/src", "S21-ConnectServer/tests", "Common/Protocol/src"):
        destination = case / directory
        destination.mkdir(parents=True, exist_ok=True)
        for file in (repo / directory).iterdir():
            if file.is_file() and file.suffix in {".cs", ".csproj", ".ini", ".dat", ".template"}:
                shutil.copy2(file, destination / file.name)
    for filename in ("Directory.Build.props", "NuGet.Config"):
        shutil.copy2(repo / filename, case / filename)
    target = case / relative
    target.write_text(replace_once(target.read_text(encoding="utf-8-sig"), before, after), encoding="utf-8")
    build = subprocess.run(["dotnet", "build", str(case / "S21-ConnectServer/tests/MuServer.ConnectServer.Tests.csproj"),
                            "-c", "Release", "--nologo"], capture_output=True, timeout=90)
    (case / "build.log").write_bytes(build.stdout + build.stderr)
    detected = False
    failures = []
    if build.returncode == 0:
        test = subprocess.run(["dotnet", str(case / "S21-ConnectServer/tests/bin/Release/net8.0/win-x64/MuServer.ConnectServer.Tests.dll"),
                               "--self-test"], capture_output=True, timeout=120)
        (case / "self-test.log").write_bytes(test.stdout + test.stderr)
        failures = [line.strip() for line in test.stdout.decode("utf-8", errors="replace").splitlines()
                    if "[FAIL]" in line]
        detected = test.returncode != 0 and bool(failures)
    results.append(dict(name=name, built=build.returncode == 0, detected=detected, failures=failures))
    print(name, "DETECTED" if detected else "INVALID/MISSED", " / ".join(failures), flush=True)

(output / "results.json").write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding="utf-8")
sys.exit(0 if all(item["detected"] for item in results) else 1)
