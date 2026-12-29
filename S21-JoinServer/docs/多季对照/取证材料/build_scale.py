# JS-D B3: scale.json — machine-measured size table (final)
import os, re, json

OUT = r"E:\MU单机\S20S21服务端逆向\_功能面对照\build\js-multiseason-20261103\scale.json"

def strip_comment(s):
    i = s.find("//")
    return (s[:i] if i >= 0 else s).rstrip()

CSIG = re.compile(r"^[A-Za-z_][A-Za-z0-9_ \t\*&:<>,~]*\b([A-Za-z_][A-Za-z0-9_:~]*)\s*\([^;{}]*\)\s*(const)?\s*$")

def c_stats(roots, exts):
    files = []
    for root in roots:
        for dp, dn, fn in os.walk(root):
            for f in fn:
                if os.path.splitext(f)[1].lower() in exts:
                    files.append(os.path.join(dp, f))
    lines = 0
    funcs = 0
    for p in files:
        t = open(p, encoding="utf-8", errors="replace").read()
        lines += t.count("\n")
        prev = ""
        for line in t.splitlines():
            s = strip_comment(line)
            st = s.strip()
            if s and not s[0].isspace() and st and not st.startswith(("#", "}", "{")) and CSIG.match(s):
                funcs += 1
    return len(files), lines, funcs

rows = []

# S13 standalone JS
n, l, f = c_stats([r"E:\IGCN S21\emulador-muemu-s13\source-files\JoinServer"], (".cpp", ".h", ".c"))
rows.append({"side": "S13", "files": n, "lines": l, "funcs": f,
             "form": "独立 JoinServer.exe（GUI+ServerDisplayer，单 TCP 55970）",
             "port": "JoinServerPort 缺省 55970（JoinServer.cpp:68）；UDP→CS ConnectServerPort 缺省 55557（:74）",
             "evidence": r"emulador-muemu-s13\source-files\JoinServer 36 文件"})

# S9.5 JS segment
n, l, f = c_stats([r"E:\IGCN S21\IGCN-S9.5-完整版\zSources\DataServer"], ())
# restrict to the two JS-segment files only
two = [r"E:\IGCN S21\IGCN-S9.5-完整版\zSources\DataServer\Sprotocol.cpp",
       r"E:\IGCN S21\IGCN-S9.5-完整版\zSources\DataServer\Sprotocol.h"]
lines = sum(open(p, encoding="utf-8", errors="replace").read().count("\n") for p in two)
funcs = 0
for p in two:
    for line in open(p, encoding="utf-8", errors="replace"):
        s = strip_comment(line)
        st = s.strip()
        if s and not s[0].isspace() and st and not st.startswith(("#", "}", "{")) and CSIG.match(s):
            funcs += 1
rows.append({"side": "S9.5(JS段)", "files": 2, "lines": lines, "funcs": funcs,
             "form": "DataServer.exe 一 exe 多角色，JS=CLoginServerProtocol 协议核（ServerEngine 绑定）",
             "port": "IGCDS.ini SETTINGS/JoinServerPort 缺省 55970（DataServer.cpp:30）",
             "evidence": "Sprotocol.cpp 1427 行 + .h 727 行"})

# S12 JS segment
two = [r"E:\IGCN S21\Sources S12\DataServer\DataServer\Sprotocol.cpp",
       r"E:\IGCN S21\Sources S12\DataServer\DataServer\Sprotocol.h"]
lines = sum(open(p, encoding="utf-8", errors="replace").read().count("\n") for p in two)
funcs = 0
for p in two:
    for line in open(p, encoding="utf-8", errors="replace"):
        s = strip_comment(line)
        st = s.strip()
        if s and not s[0].isspace() and st and not st.startswith(("#", "}", "{")) and CSIG.match(s):
            funcs += 1
rows.append({"side": "S12(JS段)", "files": 2, "lines": lines, "funcs": funcs,
             "form": "DataServer.exe 一 exe 多角色，JS=CLoginServerProtocol::ProtocolCore 15 个启用 case",
             "port": "DataServer.ini SETTINGS/JoinServerPort 缺省 55970（eDataServer.cpp:30）",
             "evidence": "Sprotocol.cpp 1433 行 + .h 752 行"})

# S16 LoginServer
n, l, f = c_stats([r"E:\IGCN S21\参考-S16-Legend\LoginServer"], (".cpp", ".h", ".c"))
rows.append({"side": "S16", "files": n, "lines": l, "funcs": f,
             "form": "独立 LoginServer（Legend 自研，Boost.Asio，AuthSocketMgr）",
             "port": "loginserver.conf LoginNetwork.Port = 44417（:9）",
             "evidence": "参考-S16-Legend\\LoginServer 12 文件"})

# S20.2 official
c20 = r"E:\MU单机\S20S21服务端逆向\reference\MU-S20.2-3-server_re\decompiled\JoinServer\JoinServer_recovered.c"
t = open(c20, encoding="utf-8", errors="replace").read()
f202 = len(re.findall(r"/\* FUN_[0-9a-f]+ @ [0-9a-f]+ \*/", t))
rows.append({"side": "S20.2官服", "files": 1, "lines": t.count("\n"), "funcs": f202,
             "form": "独立 JoinServer.exe（Themida 加壳；eMU 谱系，PDB 串 D:\\GitHub\\...\\eMU\\JoinServer\\x64\\Release_EX2012）",
             "port": "JoinServerPort=55970（VM 实测 JoinServer.ini）；ConnectServerPort/UDP=55557",
             "evidence": "recovered.c 20,911 行；Ghidra 函数横幅计数"})

# S21 native
d = {}
for i in range(9):
    with open(r"E:\MU单机\S20S21服务端逆向\ida_pseudo\JoinServer_pseudo\shard_%03d.json" % i, encoding="utf-8") as fh:
        d.update(json.load(fh))
rows.append({"side": "S21原版", "files": 9, "lines": sum(v.count("\n") for v in d.values()), "funcs": len(d),
             "form": "独立 JoinServer.exe（双 TCP+UDP 心跳；Themida 发行，unpacked 取证）",
             "port": "ini 键 JoinServerPort / ConnectServerPort / ConnectServerPortUdp（缺省未析出；实机日志 55970+55557，见 JoinServerOptions.cs:409-419 注 JS27-01）",
             "evidence": "ida_pseudo\\JoinServer_pseudo shard_000..008；另有未析出区域（WinMain/INI reader）不计入"})

# S21 rewrite
src_rw = r"E:\MU单机\S20S21服务端逆向\S21-JoinServer\src"
cs = []
for dp, dn, fn in os.walk(src_rw):
    dn[:] = [x for x in dn if x not in ("bin", "obj", "binx")]
    cs += [os.path.join(dp, x) for x in fn if x.endswith(".cs")]
msig = re.compile(r"^\s*(public|private|internal|protected|static).*\)\s*(\{|=>|$)")
lines_rw = 0
funcs_rw = 0
for p in cs:
    t = open(p, encoding="utf-8", errors="replace").read()
    lines_rw += t.count("\n")
    funcs_rw += sum(1 for l in t.splitlines() if msig.match(l))
rows.append({"side": "S21重写", "files": len(cs), "lines": lines_rw, "funcs": funcs_rw,
             "form": ".NET 8 独立进程（双 TCP 共享准入 + UDP 心跳 + status.json 代原生窗口）",
             "port": "JoinServerPort=55970 / ConnectServerPort=55557 / ConnectServerPortUDP=55557（JoinServerOptions.cs:174/419/180）",
             "evidence": "S21-JoinServer\\src 28 个 .cs（排除 bin/obj/binx）"})

with open(OUT, "w", encoding="utf-8") as fh:
    json.dump({"sides": rows, "measured_at": "2026-11-03",
               "notes": "funcs 口径：C/C++=列0函数定义（去行尾注释后匹配签名）；S20.2=Ghidra 横幅；S21原版=伪码分片函数数；S21重写=C# 方法条目（正则计数，粗口径）"},
              fh, ensure_ascii=False, indent=1)
print(json.dumps(rows, ensure_ascii=False, indent=1))
