"""Export reproducible native PE evidence; requires pefile and capstone.

Run from any directory: python S21-EXDataServer/tools/recover_repair35_evidence.py
No IDA database or binary is modified.
"""
from pathlib import Path
import hashlib
import json

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_64

root = Path(__file__).resolve().parents[2]
binary = root / 'dump/EXDataServerU.exe'
output = root / 'S21-EXDataServer/docs/evidence/repair35'
output.mkdir(parents=True, exist_ok=True)
pe = pefile.PE(str(binary))
disassembler = Cs(CS_ARCH_X86, CS_MODE_64)
manifest = {'binary': 'dump/EXDataServerU.exe',
            'sha256': hashlib.sha256(binary.read_bytes()).hexdigest(), 'excerpts': {}}
for name, start, size, low, high in [
    ('party-create-callsite.asm', 0x140011FD0, 0x300, 0x1400121C8, 0x14001226F),
    ('party-dispatch.asm', 0x140003FC0, 0x1100, 0x140004350, 0x140004757),
]:
    code = pe.get_data(start - pe.OPTIONAL_HEADER.ImageBase, size)
    lines = [f'{i.address:016X} {i.bytes.hex():24} {i.mnemonic} {i.op_str}'
             for i in disassembler.disasm(code, start) if low <= i.address <= high]
    text = '\n'.join(lines) + '\n'
    (output / name).write_text(text, encoding='utf-8')
    manifest['excerpts'][name] = {'start': hex(low), 'end': hex(high),
                               'sha256': hashlib.sha256(text.encode()).hexdigest()}
(output / 'manifest.json').write_text(json.dumps(manifest, indent=2)+'\n', encoding='utf-8')
print('Native PE evidence exported.')
