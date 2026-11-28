# Runs the IDE in VICE with typed keys, then reads memory through the remote
# monitor and prints it. A debugging aid for the host side.
#
#   python tools\vice_probe.py "keys" addr1-addr2 [addr3-addr4 ...]
import json, socket, subprocess, sys, time, pathlib
sys.stdout.reconfigure(errors="replace")

here = pathlib.Path(__file__).resolve().parent.parent
cfg = json.loads((here / "config.json").read_text())
x64sc = cfg["Emulator"]["Path"]
keys = sys.argv[1]
ranges = sys.argv[2:]

p = subprocess.Popen([x64sc, "-silent", "-warp", "-remotemonitor", "-remotemonitoraddress", "127.0.0.1:6510",
                      "-keybuf", keys, "-autostart", str(here / "build" / "c64asm.d64")])
time.sleep(int(sys.argv[2]) if sys.argv[2].isdigit() else 14)
s = socket.create_connection(("127.0.0.1", 6510), timeout=10)
s.settimeout(2)

def cmd(text):
    s.sendall((text + "\n").encode())
    out = b""
    while True:
        try:
            chunk = s.recv(65536)
            if not chunk:
                break
            out += chunk
        except socket.timeout:
            break
    return out.decode(errors="replace")

for r in ranges:
    print(cmd("m " + r.replace("-", " ")))
cmd("quit")
try:
    p.wait(timeout=10)
except subprocess.TimeoutExpired:
    p.kill()
