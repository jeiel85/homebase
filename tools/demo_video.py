"""Films the battery notification's foreground service on an emulator, for Play's foreground-service declaration.

python tools/demo_video.py <Play debug apk> <output folder>

The PC and the second device are simulated by this script and are named so on screen, so no real device is in the film.
The app pairs with the simulated PC the usual way (a pairing link) and reaches it over `adb reverse`.
"""
import base64, datetime, html, json, re, subprocess, sys, threading, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

APK, OUT = sys.argv[1], Path(sys.argv[2])
PKG, PORT = "io.github.jeiel85.homebase", 47901
SERVICE = f"{PKG}/.battery.DeviceWatchService"
SWITCH = "내 기기를 알림창에 고정"
OUT.mkdir(parents=True, exist_ok=True)

def adb(*a): return subprocess.run(["adb", *a], capture_output=True, check=True).stdout.decode("utf-8", "replace")
def sh(c): return adb("shell", c)


class Pc(BaseHTTPRequestHandler):
    """The paired PC: takes the phone's reports and answers with the devices of the group."""
    level, heard, paired = 62, [], False

    def log_message(self, *a): pass

    def answer(self):
        body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        path = self.path.split("?")[0]
        if path == "/api/v1/info": o = {"pcId": "demo-pc", "pcName": "시험용 PC", "agentVersion": "0.78.2", "protocol": 1}
        elif path == "/api/v1/pair":
            Pc.paired = True
            o = {"deviceId": "demo-me", "token": "demo", "pcId": "demo-pc", "pcName": "시험용 PC"}
        elif path in ("/api/v1/presence", "/api/v1/devices"):
            if path.endswith("presence"):
                Pc.heard.append(json.loads(body).get("battery"))
                print("app says", Pc.heard[-1], flush=True)
            now = datetime.datetime.now(datetime.timezone.utc).isoformat()
            o = {"schema": 1, "hub": {"pcId": "demo-pc", "pcName": "시험용 PC", "agentVersion": "0.78.2", "status": {"cpuPct": 5}},
                 "devices": [{"deviceId": "demo-other", "name": "시험용 태블릿", "kind": "phone", "model": "Demo", "lastSeenAt": now,
                              "online": True, "status": {"battery": Pc.level, "charging": False}}]}
        else: o = None
        data = json.dumps(o or {}).encode()
        self.send_response(200 if o else 404)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    do_GET = do_POST = do_PUT = do_DELETE = answer


def nodes():
    for _ in range(5):
        sh("uiautomator dump /data/local/tmp/u.xml >/dev/null 2>&1 || true")
        found = []
        for m in re.finditer(r"<node [^>]*>", sh("cat /data/local/tmp/u.xml 2>/dev/null || true")):
            a = dict(re.findall(r'([\w-]+)="([^"]*)"', m[0]))
            box = tuple(map(int, re.findall(r"-?\d+", a["bounds"])))
            found.append((html.unescape(a.get("text") or a.get("content-desc") or ""), box, a))
        if found: return found
        time.sleep(1)
    return []

def wait(test, what, seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        for n in nodes():
            if test(n): return n
        time.sleep(.5)
    raise SystemExit(f"not on screen: {what}; there is {[n[0] for n in nodes() if n[0]]}")

def see(text, seconds=30): return wait(lambda n: text in n[0], text, seconds)
def tap(n): sh(f"input tap {(n[1][0] + n[1][2]) // 2} {(n[1][1] + n[1][3]) // 2}")

def until(test, what, seconds=30):
    end = time.time() + seconds
    while not test():
        if time.time() > end: raise SystemExit(f"did not happen: {what}")
        time.sleep(.3)

def find(text):
    """Scrolls down until the element that says exactly [text] is comfortably on screen."""
    for _ in range(15):
        for n in nodes():
            if text == n[0] and 300 < n[1][1] < 2200: return n
        sh("input swipe 540 1700 540 900 900"); time.sleep(.7)
    raise SystemExit(f"not found by scrolling: {text}")

def service(): return "isForeground=true" in sh(f"dumpsys activity services {SERVICE}")
def capacity(level): adb("emu", "power", "capacity", str(level))
def open_settings(): tap(wait(lambda n: n[0].startswith("설정"), "the settings button"))


threading.Thread(target=ThreadingHTTPServer(("127.0.0.1", PORT), Pc).serve_forever, daemon=True).start()
adb("reverse", f"tcp:{PORT}", f"tcp:{PORT}")
# A slow CI emulator's "launcher isn't responding" would cover the app.
sh("settings put global hide_error_dialogs 1"); sh("am broadcast -a android.intent.action.CLOSE_SYSTEM_DIALOGS >/dev/null || true")
adb("install", "-r", APK)
sh(f"pm grant {PKG} android.permission.POST_NOTIFICATIONS")
sh("settings put global device_name '내 휴대폰'")
adb("emu", "power", "ac", "off"); adb("emu", "power", "status", "discharging"); capacity(80)

# Preparation, not filmed: pair with the simulated PC.
offer = {"hb": 1, "pcId": "demo-pc", "pcName": "시험용 PC", "code": "demo",
         "endpoints": [{"transport": "loopback", "host": "127.0.0.1", "port": PORT, "tls": False}]}
link = base64.urlsafe_b64encode(json.dumps(offer).encode()).decode().rstrip("=")
for n in nodes():
    if n[0] == "Wait": tap(n)  # one that was already there
sh(f"am start -W -a android.intent.action.VIEW -d homebase://pair/{link} {PKG}")
see("시험용 PC 연결 링크를 열었습니다", 60)
tap(find("붙여넣은 코드로 연결")); until(lambda: Pc.paired, "the app paired"); time.sleep(3)
sh(f"am force-stop {PKG}"); sh(f"am start -W -n {PKG}/.MainActivity"); see("시험용 태블릿", 60)
if service(): raise SystemExit("the service must not run before the user turns it on")

# Filmed.
marks, t0 = [], 0.0
def mark(text): marks.append((round(time.time() - t0, 1), text)); print(marks[-1], flush=True)
film = subprocess.Popen(["adb", "shell", "screenrecord --bit-rate 6000000 --time-limit 170 /sdcard/demo.mp4"])
time.sleep(2); t0 = time.time() - 1.5
mark("home"); time.sleep(4)
open_settings(); row = find(SWITCH); mark("settings"); time.sleep(3)
tap(row); until(service, "the service started"); mark("on"); time.sleep(3)
sh("input keyevent HOME"); mark("closed"); time.sleep(3)
sh("cmd statusbar expand-notifications"); see("내 기기 3대"); see("62%"); mark("notification"); time.sleep(5)
capacity(79); until(lambda: 79 in Pc.heard, "the PC heard the new level"); see("79%"); mark("sent"); time.sleep(5)
# The other device's value comes with the PC's answer to the next report.
Pc.level = 18; capacity(78); see("18%"); mark("received"); time.sleep(6)
sh("cmd statusbar collapse"); time.sleep(1)
sh(f"am start -W -n {PKG}/.MainActivity"); time.sleep(2)
if not any(SWITCH in n[0] for n in nodes()): open_settings()
tap(find(SWITCH)); until(lambda: not service(), "the service stopped"); mark("off"); time.sleep(3)
sh("cmd statusbar expand-notifications"); time.sleep(4); mark("end")
if any("내 기기 3대" in n[0] for n in nodes()): raise SystemExit("the notification stayed after turning it off")
sh("pkill -INT screenrecord || true"); film.wait(30); time.sleep(2)
adb("pull", "/sdcard/demo.mp4", str(OUT / "demo.mp4"))
(OUT / "marks.json").write_text(json.dumps(marks), "utf-8")
if "FATAL EXCEPTION" in adb("logcat", "-d", "-s", "AndroidRuntime:E"): raise SystemExit("the app crashed")
