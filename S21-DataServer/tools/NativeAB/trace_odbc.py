"""Trace ODBC handles and return codes of an owned native test process.

Does not read SQLConnect credential arguments or SQLDriverConnect input strings.
Frida is installed only in the caller's private build directory.
"""
import json
from pathlib import Path
import sys
import time

pid, runtime, output, ready = int(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3]), Path(sys.argv[4])
sys.path.insert(0, str(runtime))
import frida

script_text = r"""
const mod = Process.getModuleByName('odbc32.dll');
const counts = {};
function shortResult(value) { return (value.toInt32() << 16) >> 16; }
function hook(name) {
  const address = mod.findExportByName(name);
  if (address === null) return;
  Interceptor.attach(address, {
    onEnter(args) {
      this.handle = args[0].toString();
      this.extra = {};
      if (name === 'SQLAllocHandle') {
        this.extra.handleType = args[0].toInt32();
        this.extra.parent = args[1].toString();
        this.out = args[2];
      }
      if (name === 'SQLExecDirectA' || name === 'SQLPrepareA') {
        try {
          const sql = args[1].readUtf8String().slice(0, 200);
          this.extra.sql = /password|pwd|secret/i.test(sql) ? '[redacted]' : sql;
        } catch (_) { this.extra.sql = '[unreadable]'; }
      }
      if (name === 'SQLGetDiagRecA') {
        this.extra.handleType = args[0].toInt32();
        this.handle = args[1].toString();
      }
    },
    onLeave(value) {
      const rc = shortResult(value);
      const key = name + '|' + this.handle + '|' + rc;
      counts[key] = (counts[key] || 0) + 1;
      if (counts[key] > 3) return;
      if (this.out && rc >= 0) this.extra.allocated = this.out.readPointer().toString();
      send({function: name, handle: this.handle, result: rc, ...this.extra});
    }
  });
}
['SQLConnectA','SQLDriverConnectA','SQLAllocHandle','SQLExecDirectA','SQLPrepareA',
 'SQLExecute','SQLFetch','SQLGetDiagRecA','SQLFreeHandle','SQLDisconnect'].forEach(hook);
send({ready:true});
"""

with output.open("w", encoding="utf-8") as log:
    session = frida.attach(pid)
    script = session.create_script(script_text)
    def message(message, data):
        payload = message.get("payload", {"type": message.get("type"), "error": message.get("description", "")})
        log.write(json.dumps(payload, ensure_ascii=True) + "\n")
        log.flush()
        if payload.get("ready"):
            ready.write_text("ready", encoding="ascii")
    script.on("message", message)
    script.load()
    try:
        while True:
            time.sleep(0.2)
    finally:
        session.detach()
