"""Build/test DataServer from the Git index in a fresh external temporary folder.

No ignored deployment ini, credentials, bin/obj, or working-tree-only source is
copied. This checks the pending delivery, not HEAD; commit the index to make a
new clone contain it. Uses installed .NET/NuGet dependencies.
"""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default=shutil.which("dotnet"))
    args = parser.parse_args()
    if not args.dotnet:
        parser.error("provide --dotnet PATH to an installed .NET SDK")
    paths = subprocess.check_output(["git", "ls-files", "-z", "--", "S21-DataServer", "Common/Protocol/src",
        "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "NuGet.Config", "nuget.config", "global.json"], cwd=ROOT).split(b"\0")
    with tempfile.TemporaryDirectory(prefix="MuDsCleanDelivery_") as temporary:
        clean = Path(temporary)
        count = 0
        for raw in paths:
            if not raw:
                continue
            path = raw.decode("utf-8")
            parts = Path(path).parts
            if "bin" in parts or "obj" in parts or path.lower().endswith(".ini"):
                continue
            destination = clean / path
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(subprocess.check_output(["git", "show", ":" + path], cwd=ROOT))
            count += 1
        print(f"CLEAN INDEX EXPORT: {count} files; no deployment ini", flush=True)
        project = clean / "S21-DataServer/src/MuServer.DataServer.csproj"
        output = clean / "output"
        subprocess.run([args.dotnet, "build", str(project), "-c", "Release", "-m:1", "-o", str(output)], check=True, cwd=clean)
        program = [args.dotnet, str(output / "DataServer.Rewrite.dll")]
        for switch in ("--self-test", "--integration-test"):
            subprocess.run(program + [switch], check=True, cwd=clean)
        rejected = subprocess.run(program + ["--run-for-ms", "1"], cwd=clean, capture_output=True, text=True)
        if rejected.returncode != 2 or "DataServer.ini.template" not in rejected.stderr:
            raise RuntimeError("missing deployment ini must fail with exit 2 and template instructions")
        status = json.loads((output / "runtime/status.json").read_text(encoding="utf-8"))
        if status.get("exitCode") != 2 or status.get("state") != "exited":
            raise RuntimeError("configuration failure status must match process exit code 2")
        if not (output / "DataServer.ini.template").is_file():
            raise RuntimeError("build did not deliver the credential-free configuration template")
        print("CLEAN DELIVERY PASSED: index build, self-test, integration-test, missing-config exit=2, template present")


if __name__ == "__main__":
    main()
