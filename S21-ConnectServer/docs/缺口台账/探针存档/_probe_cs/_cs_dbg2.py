import pefile
pe = pefile.PE('dump/ConnectServerU.exe', fast_load=False)
base = pe.OPTIONAL_HEADER.ImageBase
for e in getattr(pe, 'DIRECTORY_ENTRY_IMPORT', []):
    for imp in e.imports:
        rva = imp.address - base
        if 0x19070 <= rva <= 0x190c0 or 0x19150 <= rva <= 0x19170:
            print('%#x  %s!%s' % (rva, e.dll.decode(), imp.name.decode() if imp.name else 'ord%d' % imp.ordinal))
