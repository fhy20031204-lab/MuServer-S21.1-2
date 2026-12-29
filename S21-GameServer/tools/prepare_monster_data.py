"""Prepare the S21 monster assets, preserving all attribute values.

Only identical duplicate attributes and bare ampersands inside attribute values
are repaired. Conflicting duplicates and other malformed XML are rejected.
"""
import argparse
import hashlib
from pathlib import Path
import re
import xml.etree.ElementTree as ET


def normalize(raw):
    repairs = []

    def element(match):
        seen = {}

        def attribute(attr):
            key, value = attr.group(1), attr.group(2)
            if key in seen:
                if seen[key] != value:
                    raise ValueError(f"Conflicting duplicate attribute: {key!r}")
                repairs.append(key.decode())
                return b""
            seen[key] = value
            value, count = re.subn(
                rb"&(?!amp;|lt;|gt;|quot;|apos;|#\d+;|#x[0-9a-fA-F]+;)", b"&amp;", value
            )
            repairs.extend(["bare ampersand"] * count)
            return b" " + key + b'="' + value + b'"'

        return re.sub(rb'\s+([A-Za-z_][A-Za-z_0-9]*)="([^"]*)"', attribute, match.group())

    fixed = re.sub(rb"<Monster\s[^>]*>", element, raw)
    ET.fromstring(fixed)
    return fixed, repairs


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("source_root", type=Path, help="S21 Data/Monster directory")
    parser.add_argument("--check", action="store_true", help="verify deployed files without writing")
    args = parser.parse_args()
    target = Path(__file__).resolve().parents[1] / "Data" / "Monster"
    raw = (args.source_root / "Monster.xml").read_bytes()
    if hashlib.sha256(raw).hexdigest() != "c68ac3dcc7d27c21b235ac4d0fe1c7b681afe142d9dc3bb5c538b6d76bdc26f8":
        raise ValueError("Unexpected Monster.xml generation/hash; use the recorded S21.1-2 source")
    fixed, repairs = normalize(raw)
    spawn = (args.source_root / "MonsterSetBase" / "000 - Lorencia.xml").read_bytes()
    if hashlib.sha256(spawn).hexdigest() != "56202cddc414958186cc3b8a8c576c37efe7002d84d743d55b3ad451dbd6ba39":
        raise ValueError("Unexpected Lorencia.xml generation/hash")
    ET.fromstring(spawn)
    for name, data in [("Monster.xml", fixed), ("MonsterSetBase/000 - Lorencia.xml", spawn)]:
        output = target / name
        if args.check:
            if output.read_bytes() != data:
                raise ValueError(f"Deployed asset differs: {output}")
        else:
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(data)
        print(name, len(data), hashlib.sha256(data).hexdigest())
    print("source Monster.xml", hashlib.sha256(raw).hexdigest())
    print("repairs:", repairs)


if __name__ == "__main__":
    main()
