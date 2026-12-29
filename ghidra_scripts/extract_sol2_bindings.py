"""Extract sol2 member-pointer bindings from IDA pseudo-code.

The GameServer registers its Lua object model with sol2.  Every property
registration materialises a vftable for

    sol::u_detail::binding<T, MEMBERTYPE CLASS::*, CLASS>

which carries BOTH the property type T and the owning class, in one string.
The 32-bit offset of the member is then stored into the object at +8 from a
pseudo-code temp whose value we already recover elsewhere.

Usage:  python extract_sol2_bindings.py
Writes: S21-GameServer/reverse-artifacts/sol2_bindings.json
"""
import glob
import json
import os
import re
import sys

IDA = os.path.join(
    os.path.dirname(os.path.abspath(__file__)),
    '..', 'ida_pseudo', 'GameServer_pseudo', '*.json')

# e.g.  sol::u_detail::binding<char [8],unsigned short CEffect::*,CEffect>
#       sol::u_detail::binding<int,unsigned long OBJECTSTRUCT::*,OBJECTSTRUCT>
PAT = re.compile(
    r'sol::u_detail::binding<'
    r'([^,]+?)'                                # 1: property type T
    r',\s*'                                    # separator
    r'(.+?)\s+([A-Za-z_]\w*)::\*'              # 2: member type,  3: owning class
    r',\s*([A-Za-z_]\w*)'                      # 4: owning class (repeated)
    r'>'
)


def main():
    classes = {}
    types = {}
    rows = []
    for path in sorted(glob.glob(IDA)):
        raw = open(path, encoding='utf-8', errors='replace').read()
        for m in PAT.finditer(raw):
            prop_t = m.group(1).strip()
            mem_t = re.sub(r'\s+', ' ', m.group(2)).strip()
            owner = m.group(3)
            owner2 = m.group(4)
            if owner != owner2:
                # malformed / truncated string - keep but flag it
                owner = f'{owner}|{owner2}'
            rows.append({'file': os.path.basename(path),
                         'at': m.start(),
                         'prop_type': prop_t,
                         'member_type': mem_t,
                         'owner': owner})
            classes[owner] = classes.get(owner, 0) + 1
            types[prop_t] = types.get(prop_t, 0) + 1

    print(f'total bindings = {len(rows)}')
    print()
    print('--- by owning class ---')
    for k, v in sorted(classes.items(), key=lambda x: -x[1]):
        print(f'  {v:5d}  {k}')
    print()
    print('--- by property type ---')
    for k, v in sorted(types.items(), key=lambda x: -x[1]):
        print(f'  {v:5d}  {k}')

    dest = os.path.normpath(os.path.join(
        os.path.dirname(os.path.abspath(__file__)),
        '..', 'S21-GameServer', 'reverse-artifacts', 'sol2_bindings.json'))
    with open(dest, 'w', encoding='utf-8') as fh:
        json.dump({'classes': classes, 'types': types, 'rows': rows},
                  fh, ensure_ascii=False, indent=1)
    print(f'\nwritten -> {dest}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
