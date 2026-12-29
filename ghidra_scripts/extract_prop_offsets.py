"""Extract property-name -> struct-offset bindings from IDA pseudo-code dumps.

The GameServer pseudo-code contains long registration blocks of the shape:

      v1121 = 5080;
      sub_140072F90(
        v99,
        aSetoptionbased,                            // "SetOptionBaseDefense"
        &v1121);

i.e. a literal offset assigned to a temp, then passed by reference to a
binder call along with the property name string.  Collecting these gives us
the authoritative name<->offset map for the Lua object model.

Usage:  python extract_prop_offsets.py <shard.json> [<shard.json> ...]
"""
import re
import sys
import json
import os

# Escape counts are explicit so the pattern matches the raw file text,
# which stores newlines as the two characters  \  n  and quotes as  \  " .
PAT = re.compile(
    r'=\s*(\d+)\s*;'          # v1121 = 5080;
    r'\\n'                    # literal backslash-n
    r'\s*sub_[0-9A-Fa-f]+'    # sub_140072F90
    r'\(\s*\\n'
    r'\s*v99\s*,\s*\\n'
    r'\s*a\w+\s*,\s*'
    r'//\s*'
    r'\\"'                    # escaped opening quote
    r'([A-Za-z_]\w*)'         # the property name
    r'\\"'                    # escaped closing quote
)


def extract(path):
    raw = open(path, encoding='utf-8', errors='replace').read()
    out = {}
    for m in PAT.finditer(raw):
        off = int(m.group(1))
        name = m.group(2)
        # first occurrence wins; a name may be re-registered in several shards
        out.setdefault(name, off)
    return out


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 1
    merged = {}
    for p in sys.argv[1:]:
        got = extract(p)
        print(f'{os.path.basename(p):40s} {len(got):5d} bindings')
        for k, v in got.items():
            merged.setdefault(k, v)
    rows = sorted((off, name) for name, off in merged.items())
    print()
    print(f'TOTAL unique bindings = {len(rows)}')
    if rows:
        print(f'offset range = {rows[0][0]} .. {rows[-1][0]}')
    for off, name in rows:
        print(f'  {off:6d}  {name}')
    dest = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                        '..', 'S21-GameServer', 'reverse-artifacts',
                        'go_property_offsets.json')
    dest = os.path.normpath(dest)
    with open(dest, 'w', encoding='utf-8') as fh:
        json.dump(rows, fh, ensure_ascii=False, indent=1)
    print(f'\nwritten -> {dest}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
