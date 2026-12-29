"""Build a source-backed census of current DataServer outbound send sites.

This is intentionally not an inventory of the original binary's complete send
surface. It reads production C# under src/, excludes test harnesses, and records
one row per statically recognizable send/delegation call with source line.
Dynamic head/sub expressions retain their source-backed resolution category;
candidate sets and transport forwarding are never treated as proven send edges.
"""
from __future__ import annotations

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "S21-DataServer" / "src"
OUT = ROOT / "S21-DataServer" / "docs" / "outbound_heads.tsv"

CALLS = {
    "SendFrameAsDevsAsync": (1, 2, "unicast"),
    "SendFrameAsync": (0, 1, "unicast"),
    "BroadcastFrameAsync": (None, None, "broadcast; fixed by implementation"),
    "BroadcastDevsFrameAsync": (1, 2, "broadcast"),
    "BroadcastDevsFrameTaggedAsync": (2, 3, "broadcast/tagged"),
    "BroadcastDevsFrameToGroupAsync": (1, 2, "group multicast"),
    "SendToServerCodeAsync": (1, 2, "targeted by ServerCode"),
    "TryRelayToServerCodeAsync": (1, 2, "targeted relay by ServerCode"),
    "SendToSlotAsync": (1, 2, "targeted by slot"),
}
DELEGATES = re.compile(r"\b(?:_broadcast(?:ToGroup|Tagged)?|broadcast|direct|_send|_sendToSlot|sendToTarget|_sendToServerCode)\s*\(")
# Full-frame delegates do not carry opcode arguments. These sites are resolved
# from their frame constructors: GuildFrames emits the documented E0/00 family;
# CLoginChainHandlers builds the 31-byte E0/00 server-info frame explicitly.
# Scope contracts to enclosing methods, so line-number drift cannot move them to another call.
FULL_FRAME_METHODS = {
    ("CGuildE0Handler.cs", "DispatchGuildFrameAsync"): "GuildFrames frame contract",
    ("CGuildE0Handler.cs", "BroadcastAsync"): "GuildFrames.BuildBroadcast31",
    ("CGuildE0Handler.cs", "ExecuteCreateGuildSendsAsync"): "GuildFrames.BuildCreateFrame",
    ("CLoginChainHandlers.cs", "HandleAsync"): "31-byte frame [8..9] via BroadcastFrameAsync",
}

HEX = re.compile(r"^(?:0[xX]([0-9a-fA-F]{1,2})|(\d{1,3}))$")
OPCODE_CALL = re.compile(r"\b([A-Za-z_]\w*)\s*\(\s*[\w.()\[\]{}]{1,28}\s*,\s*0[xX][0-9A-Fa-f]{2}\s*,\s*0[xX][0-9A-Fa-f]{2}\s*,")
TEST_FILE = re.compile(r"(?:^|[/\\])(?:SelfTest|IntegrationSelfTest|CrossServerSelfTest|CrossServerTest)[^/\\]*\.cs$", re.I)


def mask_csharp(source: str) -> str:
    """Blank comments and C# string/char literals while preserving offsets/newlines."""
    out = list(source)
    i, n = 0, len(source)

    def blank(a: int, b: int):
        for j in range(a, b):
            if out[j] not in "\r\n":
                out[j] = " "

    while i < n:
        if source.startswith("//", i):
            end = source.find("\n", i + 2)
            if end < 0: end = n
            blank(i, end); i = end; continue
        if source.startswith("/*", i):
            end = source.find("*/", i + 2)
            end = n if end < 0 else end + 2
            blank(i, end); i = end; continue

        # C# regular, verbatim, interpolated and raw strings. Interpolation
        # contents are masked too: this census is conservative about code embedded
        # in a string and must never mistake its examples for actual send calls.
        quote = i
        while quote < n and source[quote] in "$@": quote += 1
        if quote < n and source[quote] == '"' and quote - i <= 2:
            qcount = 1
            while quote + qcount < n and source[quote + qcount] == '"': qcount += 1
            if qcount >= 3:
                end = source.find('"' * qcount, quote + qcount)
                end = n if end < 0 else end + qcount
            elif "@" in source[i:quote]:
                j = quote + 1
                while j < n:
                    if source[j] == '"':
                        if j + 1 < n and source[j + 1] == '"': j += 2; continue
                        j += 1; break
                    j += 1
                end = j
            else:
                j = quote + 1
                while j < n:
                    if source[j] == "\\": j += 2; continue
                    if source[j] == '"': j += 1; break
                    j += 1
                end = j
            blank(i, end); i = end; continue
        if source[i] == "'":
            j = i + 1
            while j < n:
                if source[j] == "\\": j += 2; continue
                if source[j] == "'": j += 1; break
                j += 1
            blank(i, j); i = j; continue
        i += 1
    return "".join(out)


def split_args(text: str) -> list[str]:
    code = mask_csharp(text)
    args, start, depth = [], 0, 0
    for i, ch in enumerate(code):
        if ch in "([{":
            depth += 1
        elif ch in ")]}":
            depth -= 1
        elif ch == "," and depth == 0:
            args.append(text[start:i].strip()); start = i + 1
    tail = text[start:].strip()
    if tail:
        args.append(tail)
    return args


def early_returned(text: str, expression: str) -> set:
    """发送点之前「`if (expression == X) { … return/throw … }`」里那些已闭合分支的 X 集合。

    这些子码在到达本发送点前就已经返回，故不可能是本发送点的外送子码。只认**裸标识符**
    （`_sub`/`sub`/`SubCode` 等），其它写法（属性、三元、索引）一律不动 —— 宁可保守多留候选。
    """
    symbol = (expression or "").strip()
    if not symbol.isidentifier():
        return set()
    drop = set()
    for cond, brace in if_gates(text):
        endb = matching_brace(text, brace)
        if not endb:
            continue                                   # 未闭合 = 该块仍包围发送点，是门不是早退
        if not re.search(r"\b(?:return|throw)\b", text[brace:endb]):
            continue
        drop |= gated_values(cond, symbol, "==")
    return drop


def method_routed_subs(text: str, symbol: str, method: str) -> set:
    """路由（`switch (symbol)` 或 `if (symbol == X)`）派发到 method 时 symbol 能取的那些值。

    读/写拆成两个方法是本仓 handler 的常规形状（如 CLuckyCoinHandler：00/01/02→HandleReadAsync，
    30/31→HandleWriteAsync，而写方法连 ServerConnection 都不收 ⇒ 不可能发帧）。不认这个形状，
    构造器候选集就会把写侧子码算成回帧键，凭空多出原版根本没有的出站键。
    CMultiPostListHandler 用的是 if/else 而非 switch，故两种路由都认。
    """
    routed = set()
    for sw in re.finditer(r"switch\s*\(\s*" + re.escape(symbol) + r"\s*\)\s*\{", text):
        brace = sw.end() - 1
        end = matching_brace(text, brace)
        if not end:
            continue
        body = text[brace + 1:end - 1]
        pending: list[str] = []
        step = re.compile(r"case\s+(?P<case>0x[0-9A-Fa-f]+|\d+)\s*:|(?P<default>\bdefault\s*:)|\bawait\s+(?P<called>\w+)\s*\(")
        for m in step.finditer(body):
            if m.group("case"):
                value = literal(m.group("case"))
                if value:
                    pending.append(value)
                continue
            if m.group("default"):
                pending = []                      # default 支不属于任何列出的子码
                continue
            called = m.group("called")
            if called and pending:
                if called == method:
                    routed.update(pending)
                pending = []
    # 路由不写 switch 而写 if/else 的同一形状：被钉住子码的那个块里调了本方法 ⇒ 本方法只在
    # 这些子码下运行（CMultiPostListHandler 的 `if (_sub == 0x22) { await ReadAsync(…) }` ⇒ 0x23
    # 不可能从 ReadAsync 里的回帧出去，此前被算成 FD/23 这个原版没有的出站键）。
    for cond, brace in if_gates(text):
        end = matching_brace(text, brace)
        if not end or not re.search(r"\bawait\s+" + re.escape(method) + r"\s*\(", text[brace:end]):
            continue
        routed |= gated_values(cond, symbol, "==")
    return routed


def matching_brace(text: str, open_pos: int) -> int:
    """与 text[open_pos] == '{' 配对的 '}' 之后一位；到结尾仍不闭合则返回 0。"""
    depth, i = 0, open_pos
    while i < len(text):
        depth += (text[i] == "{") - (text[i] == "}")
        i += 1
        if depth == 0:
            return i
    return 0


def block_encloses(text: str, open_pos: int) -> bool:
    """text 的末尾是否仍在 text[open_pos] 这个 '{' 的块内（= 发送点被该 if 块包着）。"""
    if open_pos >= len(text) or text[open_pos] != "{":
        return False
    return matching_brace(text, open_pos) == 0


def matching_paren(text: str, open_pos: int) -> int:
    """与 text[open_pos] == '(' 配对的 ')' 的位置；到结尾仍不闭合返回 0。"""
    depth, i = 0, open_pos
    while i < len(text):
        depth += (text[i] == "(") - (text[i] == ")")
        if depth == 0:
            return i
        i += 1
    return 0


def if_gates(text: str):
    """逐个产出 (`if` 的条件文本, 紧跟 `)` 的 '{' 位置)；括号不配或中间还有别的文本就跳过。"""
    for m in re.finditer(r"\bif\s*\(", text):
        open_paren = m.end() - 1
        close = matching_paren(text, open_paren)
        if not close:
            continue
        brace = text.find("{", close)
        if brace < 0 or text[close + 1:brace].strip():
            continue
        yield text[open_paren + 1:close], brace


def gated_values(condition: str, symbol: str, op: str) -> set:
    """门条件能把 symbol 钉成哪些字面量；看不清就返回空集（宁可不收窄，也不收窄错）。

    只看顶层同一种连接符，`&&`/`||` 混用要真解析优先级才算得清，直接放弃：
      * 正向门（进块才发帧）：`&&` 链里其余子句只会再收窄 ⇒ 取 `symbol == LIT` 的字面量；
        `||` 链则必须**整条**都是 `symbol == LIT`，否则 `if (_sub==5 || 别的)` 里发帧时
        _sub 可能是任何值。
      * 反向门（`!=` 配 return/throw，块后可达）：对偶地，`||` 链允许掺别的子句
        （`if (_sub != 0x05 || b.Length < 56) return;` 过了门就必有 _sub==0x05 —— 本仓
        常见，旧单值正则认不出它）；`&&` 链必须整条都是 `!=`。
    """
    parts = re.split(r"(\|\||&&)", condition)
    joiners = set(parts[1::2])
    if len(joiners) > 1:
        return set()
    clause = re.compile(r"\s*" + re.escape(symbol) + r"\s*" + re.escape(op) +
                        r"\s*(0x[0-9A-Fa-f]+|\d+)\s*")
    matched = [clause.fullmatch(part) for part in parts[::2]]
    values = {literal(m[1]) for m in matched if m}
    if not values:
        return set()
    allows_extra = (op == "==" and joiners <= {"&&"}) or (op == "!=" and joiners <= {"||"})
    return values if allows_extra or all(matched) else set()


def literal(expr: str) -> str:
    m = HEX.match(expr.strip())
    if not m:
        return ""
    value = int(m.group(1), 16) if m.group(1) else int(m.group(2), 10)
    return f"0x{value:02X}" if value <= 255 else ""


def invocations(source: str, name: str):
    code = mask_csharp(source)
    pat = re.compile(r"\b" + re.escape(name) + r"\s*\(")
    for match in pat.finditer(code):
        # Skip method declarations; these are definitions, not send sites.
        line_start = code.rfind("\n", 0, match.start()) + 1
        prefix = code[line_start:match.start()]
        if re.search(r"\b(?:Task(?:\s*<[^>\n]+>)?|ValueTask(?:\s*<[^>\n]+>)?|void|int|bool)\s+$", prefix):
            continue
        start = match.end(); depth = 1; i = start
        while i < len(code) and depth:
            if code[i] == "(": depth += 1
            elif code[i] == ")": depth -= 1
            i += 1
        if depth == 0:
            yield match.start(), split_args(source[start:i - 1])


def scan_file(path: Path):
    rel = path.relative_to(ROOT).as_posix()
    if TEST_FILE.search(rel):
        return []
    source = path.read_text(encoding="utf-8-sig", errors="replace")
    code = mask_csharp(source)
    method_pat = re.compile(r"(?m)(?<!\w)\s*(?:(?:public|private|internal|protected)\s+)?(?:(?:static|async|virtual|override|sealed|new)\s+)*(?:Task(?:\s*<[^>\n]+>)?|ValueTask(?:\s*<[^>\n]+>)?|void|int|bool)\s+(\w+)\s*\(")
    methods = []
    for declaration in method_pat.finditer(code):
        # Only real block method bodies: delegates and expression-bodied members
        # must not claim a later method's brace and hide its enclosing scope.
        cursor, parens = declaration.end(), 1
        while cursor < len(code) and parens:
            parens += (code[cursor] == "(") - (code[cursor] == ")")
            cursor += 1
        while cursor < len(code) and code[cursor].isspace(): cursor += 1
        if cursor >= len(code) or code[cursor] != "{": continue
        brace = cursor
        depth = 1; end = brace + 1
        while end < len(code) and depth:
            if code[end] == "{": depth += 1
            elif code[end] == "}": depth -= 1
            end += 1
        methods.append((brace, end, declaration.group(1)))

    def delivery_at(pos, fallback):
        enclosing = ""
        for start, end, method in methods:
            if start <= pos < end:
                enclosing = method
                break
        if enclosing in {"BroadcastFrameAsync", "BroadcastDevsFrameAsync", "BroadcastDevsFrameTaggedAsync", "BroadcastDevsFrameToGroupAsync"}:
            return {"BroadcastFrameAsync": "broadcast", "BroadcastDevsFrameToGroupAsync": "group multicast"}.get(enclosing, "broadcast/tagged" if "Tagged" in enclosing else "broadcast")
        if enclosing in {"SendToServerCodeAsync", "TryRelayToServerCodeAsync"}:
            return "targeted by ServerCode"
        if enclosing == "SendToSlotAsync":
            return "targeted by slot"
        return fallback

    rows = []
    for name, (hi, si, mode) in CALLS.items():
        for pos, args in invocations(source, name):
            line = source.count("\n", 0, pos) + 1
            if name == "BroadcastFrameAsync":
                head, sub, status, expr = "0xE0", "0x00", "static", "head=0xE0,sub=0x00 (implementation)"
            elif hi is None or si is None or max(hi, si) >= len(args):
                head, sub, status, expr = "", "", "unresolved", "send signature not statically mapped"
            else:
                hx, sx = literal(args[hi]), literal(args[si])
                head, sub = hx, sx
                status = "static" if hx and sx else "dynamic/unresolved"
                expr = f"head={args[hi]};sub={args[si]}"
            rows.append((rel, line, head, sub, delivery_at(pos, mode), status, expr, name))

    # Delegated sends are listed at their call sites; the target implementation
    # or injected delegate may determine fan-out, so do not infer it.
    for match in DELEGATES.finditer(code):
        pos = match.start()
        prefix = code[max(0, pos - 80):pos]
        if re.search(r"\b(?:Task|void|ValueTask)\s+$", prefix):
            continue
        line = source.count("\n", 0, pos) + 1
        name = code[match.start():match.end()].split("(", 1)[0].strip()
        enclosing = next((method for start, end, method in methods if start <= pos < end), "")
        evidence = FULL_FRAME_METHODS.get((path.name, enclosing))
        if evidence:
            head, sub = "0xE0", "0x00"
            rows.append((rel, line, head, sub, "delegated send", "static",
                         f"full-frame delegate; head={head};sub={sub}; evidence={evidence}", "delegate"))
            continue
        call = next((args for start, args in invocations(source, name) if start == pos), [])
        # These delegates have the same (frame, head, sub, ...) contract as
        # BroadcastDevsFrameAsync. Guild direct/broadcast delegates instead take
        # complete frames: never interpret their cancellation token as an opcode.
        head = literal(call[1]) if len(call) >= 4 else ""
        sub = literal(call[2]) if len(call) >= 4 else ""
        if head and sub:
            rows.append((rel, line, head, sub, "delegated send", "static",
                         f"head={call[1]};sub={call[2]}; direction=outbound", "delegate"))
            continue
        rows.append((rel, line, "", "", "delegated send", "dynamic/unresolved",
                     "delegate invocation; inspect target/captured arguments", "delegate"))
    return rows


def blind_spots(rows, src: Path = SRC):
    """Warn about `f(frame, 0xHH, 0xSS, ...)`-shaped calls that produced no row.

    The whitelist of sink/delegate names is the one place this census can silently
    lose an outbound edge, and a lost edge reads as "the original sends it and we
    do not". Keep this check advisory, never fatal.
    """
    covered: dict[str, set[int]] = {}
    for rel, line, *_ in rows:
        covered.setdefault(rel, set()).add(int(line))
    hits = []
    for path in production_sources(src):
        rel = path.relative_to(ROOT).as_posix()
        if TEST_FILE.search(rel):
            continue
        code = mask_csharp(path.read_text(encoding="utf-8-sig", errors="replace"))
        lines = covered.get(rel, set())
        for m in OPCODE_CALL.finditer(code):
            line = code.count("\n", 0, m.start()) + 1
            # A wrapped call puts the sink row on the statement's first line, while the
            # opcode-shaped match lands on the argument line; treat the two as one site.
            if any(n in lines for n in range(line - 2, line + 1)):
                continue
            prefix = code[max(0, m.start() - 90):m.start()]
            if re.search(r"\b(?:Task(?:\s*<[^>\n]+>)?|ValueTask(?:\s*<[^>\n]+>)?|void|bool|int)\s+$", prefix):
                continue
            hits.append("%s:%d %s(...)" % (rel, line, m.group(1)))
    return hits


def collect(src: Path = SRC):
    rows = []
    for path in production_sources(src):
        rows.extend(scan_file(path))
    rows = classify_dynamic(rows, src)
    return sorted(set(rows), key=lambda r: (r[0].casefold(), r[1], r[7], r[2], r[3]))


def production_sources(src: Path):
    """Yield hand-authored C# only; build outputs are not production evidence."""
    excluded_dirs = {"bin", "obj", ".git"}
    return sorted((p for p in src.rglob("*.cs")
                   if not excluded_dirs.intersection(part.lower() for part in p.relative_to(src).parts)
                   and not p.name.lower().endswith((".g.cs", ".generated.cs"))), key=lambda p: p.as_posix().casefold())



def classify_dynamic(rows, src):
    """Classify dynamic sinks conservatively; registered candidates are not proven edges.

    Transport methods forward caller-supplied opcodes, and are never compared to
    the inbound dispatcher family denominator. Constructor candidates are backed
    by actual new Handler(literal,...) sites, not by comments or class names.
    """
    corpus = {p: p.read_text(encoding="utf-8-sig") for p in production_sources(src) if not TEST_FILE.search(str(p))}
    masked = {p: mask_csharp(code) for p, code in corpus.items()}
    registration = "\n".join(masked.values())
    result = []
    for row in rows:
        if row[5] != "dynamic/unresolved":
            result.append(row); continue
        rel, line, head, sub, delivery, status, expr, sink = row
        path = ROOT / rel
        code = masked.get(path, "")
        pos = sum(len(part) for part in code.splitlines(keepends=True)[:line - 1])
        call_at = re.search(r"\b" + re.escape(sink) + r"\s*\(", code[pos:])
        if call_at: pos += call_at.start()
        if path.name == "DataServerHost.cs":
            result.append((rel, line, head, sub, delivery, "transport/forwarded",
                           expr + "; direction=outbound; opcode arguments forwarded from classified callers", sink))
            continue
        declarations = list(re.finditer(r"\bclass\s+(\w+)\s*(?::[^\{]+)?\{", code[:pos]))
        cls = declarations[-1].group(1) if declarations else ""
        class_start = declarations[-1].end() if declarations else 0
        body = code[class_start:]
        # Scope to this class; nested method braces are balanced rather than
        # stopping at the first method end or reading a later sibling handler.
        depth, end = 1, 0
        while end < len(body) and depth:
            depth += (body[end] == "{") - (body[end] == "}")
            end += 1
        body = body[:end]
        offset = pos - class_start
        notes = []

        def resolve(expression):
            if literal(expression): return {literal(expression)}
            symbol = expression
            prop = re.search(r"\b" + re.escape(symbol) + r"\s*=>\s*(0x[0-9A-Fa-f]+|\d+|_\w+)\s*;", body)
            if prop:
                if literal(prop[1]): return {literal(prop[1])}
                symbol = prop[1]
            # if (symbol == X) { … } —— 只有**该块仍把发送点包在里面**时才能收定子码。
            # 数括弧在「块内再无括弧」这种最常见形状下会算错，而门已在发送点之前闭合时
            # 必须让给后面的规则，否则会把已经 return 掉的分支也算成候选。
            local = body[:offset]
            for cond, brace in reversed(list(if_gates(local))):
                gate = gated_values(cond, symbol, "==")
                if gate and block_encloses(local, brace):
                    return gate
            # 反向门：`if (symbol != X …) { … return/throw … }` 之后的代码只在 symbol==X 时可达。
            # （只端正向门会把 0x75 的写支 06/08 也算成这条回帧的候选 ⇒ 凭空多出原版没有的出站键。）
            for cond, brace in reversed(list(if_gates(local))):
                if block_encloses(local, brace):
                    continue                      # 门没闭合 ⇒ 这段不是「挡在前面就 return」的门
                endb = matching_brace(local, brace)
                if not endb or not re.search(r"\b(?:return|throw)\b", local[brace:endb]):
                    continue
                gate = gated_values(cond, symbol, "!=")
                if gate:
                    return gate
            if symbol == "resp[6]":
                assigns = re.findall(r"\bresp\[6\]\s*=\s*(0x[0-9A-Fa-f]+|\d+)\s*;", local)
                if assigns: return {literal(assigns[-1])}
            assignment = re.search(r"\b" + re.escape(symbol) + r"\s*=\s*(\w+)\s*;", body)
            if assignment:
                parameter = assignment[1]
                ctor = re.search(r"\b" + re.escape(cls) + r"\s*\(([^)]*)\)", body)
                if ctor:
                    params = [re.findall(r"\b\w+\b", part)[-1] for part in split_args(ctor[1])]
                    if parameter in params:
                        index = params.index(parameter)
                        values = set()
                        for start, args in invocations(registration, cls):
                            if not re.search(r"\bnew\s*$", registration[max(0, start-20):start]): continue
                            if index < len(args) and literal(args[index]): values.add(literal(args[index]))
                        if values:
                            notes.append(f"{symbol}<-{cls} constructor arg {index}; production new sites")
                            return values
            # Helper opcode parameter: collect the literals that call sites pass at that
            # position, inside this class. Same contract as the constructor rule below —
            # a candidate set, never a proven send edge.
            decl = list(re.finditer(
                r"(?:(?:public|private|internal|protected)\s+)?(?:(?:static|async|override)\s+)*"
                r"(?:Task(?:\s*<[^>\n]+>)?|ValueTask(?:\s*<[^>\n]+>)?|void|bool|int)\s+(\w+)\s*\(([^)]*)\)",
                body[:offset]))
            if decl:
                method_name, param_text = decl[-1][1], decl[-1][2]
                param_names = [(re.findall(r"\b\w+\b", part) or [""])[-1] for part in split_args(param_text)]
                if symbol in param_names and method_name != cls:
                    idx = param_names.index(symbol)
                    values = set()
                    for call in re.finditer(r"\b" + re.escape(method_name) + r"\s*\(", body):
                        cursor, parens = call.end(), 1
                        while cursor < len(body) and parens:
                            parens += (body[cursor] == "(") - (body[cursor] == ")")
                            cursor += 1
                        args = split_args(body[call.end():cursor - 1])
                        if idx < len(args) and literal(args[idx]):
                            values.add(literal(args[idx]))
                    if values:
                        notes.append(f"{symbol} = parameter {idx} of {method_name}; call-site literals")
                        return values
            # QueryManager helpers receive sub from a switch(sub) case; preserve
            # possible variants rather than calling the whole registered head dead.
            if symbol == "sub":
                starts = list(re.finditer(r"\b(?:Task|void)(?:<[^>]+>)?\s+(\w+)\s*\([^)]*\)\s*\{", local))
                if starts:
                    method = starts[-1][1]
                    vals = {literal(m[1]) for m in re.finditer(r"case\s+(0x[0-9A-Fa-f]+|\d+)\s*:\s*await\s+" + re.escape(method) + r"\(", body)}
                    if vals:
                        notes.append("switch case -> helper argument")
                        return vals
            # Abstract Head/SubCode are finite overrides on registered concrete subclasses.
            if symbol in {"Head", "SubCode"}:
                values = set()
                for other in masked.values():
                    for m in re.finditer(r"class\s+(\w+)\s*:\s*" + re.escape(cls) + r"\s*\{", other):
                        rest = other[m.end():]
                        boundary = re.search(r"\bclass\s+\w+", rest)
                        rest = rest[:boundary.start()] if boundary else rest
                        prop = re.search(r"override\s+byte\s+" + symbol + r"\s*=>\s*(0x[0-9A-Fa-f]+|\d+)\s*;", rest)
                        if prop and re.search(r"\bnew\s+" + re.escape(m[1]) + r"\s*\(", registration): values.add(literal(prop[1]))
                if values:
                    notes.append("registered concrete property overrides")
                    return values
            return set()

        match = re.match(r"head=(.*);sub=(.*)", expr)
        hs, ss = (resolve(match[1]), resolve(match[2])) if match else (set(), set())
        if match:
            # 候选集里要剔掉「发送点之前已经 return 掉的同子码分支」：
            # `if (_sub == 0x23) { 写库; return; }` 之后的那句回帧不可能带着 0x23 出去。
            # 但**不得剔空**：全被排除说明这条发送点在该 handler 里根本到不了（或本行还有别的
            # 形状没看懂），此时保持原候选，宁可留噪也不要把已证存在的出站键判成缺失。
            before = body[:offset]
            hdrop, sdrop = early_returned(before, match[1].strip()), early_returned(before, match[2].strip())
            if hs - hdrop:
                hs = hs - hdrop
            if ss - sdrop:
                ss = ss - sdrop
            # 读/写拆方法的形状：只保留被 switch(_sub) 派发到「本发送点所在方法」的那些子码。
            decls = list(re.finditer(
                r"(?:(?:public|private|internal|protected)\s+)?(?:(?:static|async|override)\s+)*"
                r"(?:Task(?:\s*<[^>\n]+>)?|ValueTask(?:\s*<[^>\n]+>)?|void|bool|int)\s+(\w+)\s*\(", body[:offset]))
            here = decls[-1][1] if decls else ""
            for part, name in ((match[1].strip(), "head"), (match[2].strip(), "sub")):
                if part.isidentifier() and here and here != cls:
                    routed = method_routed_subs(body, part, here)
                    current = hs if name == "head" else ss
                    if routed and current & routed and current - routed:
                        if name == "head":
                            hs = current & routed
                        else:
                            ss = current & routed
        if hs and ss:
            hvals, svals = "|".join(sorted(hs)), "|".join(sorted(ss))
            status = "resolved/constant" if len(hs) == len(ss) == 1 else "classified/registered-candidates"
            expr += f"; outbound candidate sets={hvals}/{svals}; " + "; ".join(notes)
            bindings = [re.search(r"constructor arg (\d+)", note) for note in notes]
            bindings = [int(m[1]) for m in bindings if m]
            if len(bindings) == 2:
                pairs = set()
                for start, args in invocations(registration, cls):
                    if not re.search(r"\bnew\s*$", registration[max(0, start-20):start]): continue
                    if max(bindings) < len(args):
                        h, s = literal(args[bindings[0]]), literal(args[bindings[1]])
                        if h in hs and s in ss: pairs.add(h + "/" + s)
                if pairs: expr += "; correlated constructor pairs=" + ",".join(sorted(pairs))
            head, sub = hvals, svals
        else:
            status = "unresolved/dataflow"
            expr += "; direction=outbound; inspect source dataflow; never infer inbound absence"
        result.append((rel, line, head, sub, delivery, status, expr, sink))
    return result

def write(rows, out: Path = OUT):
    out.parent.mkdir(parents=True, exist_ok=True)
    with out.open("w", encoding="utf-8", newline="\n") as f:
        f.write("evidence_file\tline\thead\tsub\tdelivery\tstaticity\texpression\tsink\n")
        for row in rows:
            f.write("\t".join(str(x).replace("\t", " ").replace("\n", " ") for x in row) + "\n")


def main():
    rows = collect()
    write(rows)
    from collections import Counter
    counts = Counter(r[5] for r in rows)
    print(f"[production source] {len(rows)} outbound sink/delegation sites; classifications={dict(counts)}")
    print("[scope] Current source tree including untracked files; this is not the original binary's complete send-site inventory.")
    spots = blind_spots(rows)
    if spots:
        print(f"[blind-spot advisory] {len(spots)} opcode-shaped call(s) produced no row; "
              "a missed site reads as a phantom outbound gap, so triage them:")
        for spot in spots:
            print("  " + spot)
    else:
        print("[blind-spot check] no opcode-shaped call left unattributed")
    print(f"[write] {OUT.relative_to(ROOT).as_posix()}")


if __name__ == "__main__":
    main()
