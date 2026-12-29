# Ghidra post-script (PyGhidra / Python 3): decompile the resolved crypto chain
# @category: MU
from ghidra.app.decompiler import DecompInterface
from ghidra.util.task import ConsoleTaskMonitor

# 2026-09-24 换机订正：输出落到本脚本所在仓库的 reverse-artifacts/（原为写死旧机 C 盘桌面\脱壳工具）
import os as _os
OUT = _os.path.join(_os.path.dirname(_os.path.dirname(_os.path.abspath(__file__))),
                    "reverse-artifacts", "ghidra_decompile.c")

TARGETS = [
    (0x14000f5e0, "wrapper_transform_entry"),
    (0x14000f9c0, "init_key_setup_caller"),
    (0x1400102b0, "keysetup_thunk"),
    (0x140019570, "A_slot6_forward"),
    (0x14001b0e0, "A_slot14_ctx_factory"),
    (0x14001a5d0, "DES_EDE3_key_schedule"),
    (0x140019d80, "TRANSFORM_forward"),
    (0x1400185b0, "block_loop_transform"),
    (0x140019fd0, "B_slot4_pipeline"),
    (0x140019e60, "DES_RawProcessBlock"),
    (0x1400257b0, "xorbuf"),
    (0x140025960, "memxor"),
]

monitor = ConsoleTaskMonitor()
di = DecompInterface()
di.openProgram(currentProgram)
fm = currentProgram.getFunctionManager()
af = currentProgram.getAddressFactory().getDefaultAddressSpace()

out = open(OUT, "w")
for va, name in TARGETS:
    addr = af.getAddress(va)
    f = fm.getFunctionContaining(addr)
    if f is None or f.getEntryPoint().getOffset() != va:
        try:
            f = createFunction(addr, name)
        except:
            f = None
        if f is None:
            f = fm.getFunctionContaining(addr)
    if f is None:
        out.write("// ==== %s @ 0x%x : NO FUNCTION ====\n\n" % (name, va))
        continue
    res = di.decompileFunction(f, 180, monitor)
    if res.decompileCompleted():
        out.write("// ==== %s @ %s ====\n" % (name, f.getEntryPoint()))
        out.write(res.getDecompiledFunction().getC())
        out.write("\n\n")
        print("decompiled %s @ %s" % (name, f.getEntryPoint()))
    else:
        out.write("// ==== %s @ %s : DECOMPILE FAILED: %s ====\n\n" % (name, f.getEntryPoint(), res.getErrorMessage()))
out.close()
print("DONE -> %s" % OUT)
