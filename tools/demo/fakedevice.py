"""A stand-in Tonefinder for demos and tests: lists and serves the .txt captures in a folder.

    python3 tools/demo/fakedevice.py <folder> <port>            sync only
    python3 tools/demo/fakedevice.py <folder> <port> --direct   also Direct Control (protocol 2)

With --direct it behaves like the firmware TF_43_DIRECT_CONTROL_3_0_2, checked against 3.0.1 and the text in 3.0.2:
  - The status gives the firmware's version. --firmware=N gives another one, and --firmware=none leaves it out, as 3.0.1
    does. Without --direct there is no status page at all, as in TF_42.
  - It closes the connection without a word for a page it doesn't have, as the real one does. It never sends a 404.
  - A start is checked in this order: boot (409), id and name (400), mode (400), an id already used (the same request
    again just gets the status, another mode 409), idle and free (409), exciter (409), room and name (409).
  - The job is "queued" for 0.4 s. Then the Wi-Fi goes off and nothing answers until about a second after the end, so
    "running" is never seen. "busy" is about the device's own work: it's false for a queued or finished job.
  - The result waits, "completed" or "failed", until it's acknowledged. The state then goes back to "idle", but the
    last id, mode and file stay in the status. A restart clears them and changes boot.
  - 100 files at most. Names are compared without regard to capitals. Refusals say why, in plain text.
  - Its update page takes the same form as the real one. It answers 500 with the reason if the file isn't complete or its
    built-in checksum is wrong, else it "restarts" for --reboot=N seconds (4) and comes back with the version in the file.
    --update=refuse says it's busy, =cut closes the connection half-way, =lost gives no answer, =old comes back unchanged,
    =gone never comes back.
How long a measurement takes is made up: --seconds=N, 4 if left out.

The result is one of the folder's own captures with small random changes, saved there under the new name: use a copy of
the folder. A word in the name picks another outcome, so each can be tried, also for a whole batch:
    FAIL  stopped on the touchscreen     BUSY  the device is busy       EXCITER  the exciter isn't connected
    LOST  start accepted, answer lost    BOOT  restarts, file saved     GONE  restarts, nothing saved
    HALF  file without complete curves   DRIFT resistance about 9 % high, to see a pickup fail its check
"""
import hashlib, http.server, os, random, re, sys, threading, time, urllib.parse

args = [a for a in sys.argv[1:] if not a.startswith("--")]
root, port = args[0], int(args[1])
direct = "--direct" in sys.argv
seconds = float(next((a.split("=")[1] for a in sys.argv if a.startswith("--seconds=")), 4))
firmware = next((a.split("=")[1] for a in sys.argv if a.startswith("--firmware=")), "3.0.2")
reboot = float(next((a.split("=")[1] for a in sys.argv if a.startswith("--reboot=")), 4))
update = next((a.split("=")[1] for a in sys.argv if a.startswith("--update=")), "")
slot = "app1"
hexes = lambda n: "".join(random.choice("0123456789abcdef") for _ in range(n))
job = {"boot": hexes(16), "state": "idle", "id": "", "mode": "", "file": ""}
wifi_off = False
lock = threading.Lock()
CAPACITY, QUEUED, RECONNECT = 100, 0.4, 1.0


def names():
    return sorted(f for f in os.listdir(root) if f.endswith(".txt"))


originals = names()


def make(name, mode):
    """A new capture from one of the folder's: the same shape, a few per cent different."""
    pool = [f for f in originals if f.upper().startswith("G_") == (mode == "guitar")] or originals
    text = open(os.path.join(root, pool[0]), encoding="utf-8", errors="replace").read()
    drift = random.uniform(0.985, 1.015)
    fixed = {"filename1": name, "date": time.strftime("%Y-%m-%d"), "hour": time.strftime("%H:%M:%S")}

    def meta(m):
        key, value = m.group(1), m.group(2)
        k = key.lower()
        if k in fixed: return f"{key},{fixed[k]}"
        if k in ("rfinalmetadata", "resistanceat20c", "inductancefromscan"):
            try: return f"{key},{float(value) * (1.09 if 'DRIFT' in name and k[0] == 'r' else drift):.8f}"
            except ValueError: pass
        return m.group(0)

    text = re.sub(r"(?m)^([A-Za-z_0-9]+),([^\r\n]*)", meta, text)
    if "HALF" in name: text = "\n".join(text.splitlines()[:40])
    open(os.path.join(root, name + ".txt"), "w", encoding="utf-8").write(text)


def measure(name, mode):
    global wifi_off
    time.sleep(QUEUED)
    with lock: job["state"], wifi_off = "running", True
    time.sleep(seconds)
    if "BOOT" in name or "GONE" in name:
        if "BOOT" in name: make(name, mode)
        job.update(boot=hexes(16), state="idle", id="", mode="", file="")
    elif "FAIL" in name: job.update(state="failed")
    else:
        make(name, mode)
        job.update(state="completed", file=name + ".txt")
    time.sleep(RECONNECT)
    wifi_off = False


def refusal(form):
    """Why a start is refused, as (status, text), or None. In the firmware's own order."""
    name, mode, id = form.get("name", ""), form.get("mode"), form.get("id", "")
    if form.get("boot") != job["boot"]: return 409, "Device restarted. Check status again."
    if (not re.fullmatch(r"[0-9a-f]{32}", id) or not re.fullmatch(r"[A-Za-z0-9_-]{1,20}", name)
            or re.fullmatch(r"CON|PRN|AUX|NUL|(COM|LPT)[1-9]", name.upper()) or mode not in ("pickup", "guitar")):
        return 400, "Invalid measurement request."
    if id == job["id"]: return None if mode == job["mode"] else (409, "Request ID already used.")
    if job["state"] != "idle" or "BUSY" in name: return 409, "Device busy or previous result awaiting acknowledgement."
    if "EXCITER" in name: return 409, "Connect the exciter before measuring."
    there = names()
    if len(there) >= CAPACITY or (name + ".txt").lower() in (f.lower() for f in there):
        return 409, "No free slot or file name already exists."
    return None


class H(http.server.BaseHTTPRequestHandler):
    def reply(self, body, ct="text/plain", status=200, headers={}):
        self.send_response(status)
        for k, v in headers.items(): self.send_header(k, v)
        self.send_header("Content-Type", ct)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def missing(self):
        """A real Tonefinder closes the connection without a word when it doesn't have a page."""
        self.close_connection = True

    def off(self):
        """Wi-Fi off: drop the connection without an answer."""
        if wifi_off:
            self.close_connection = True
            return True
        return False

    def status(self):
        text = '{"protocol":2,' + ",".join(f'"{k}":"{job[k]}"' for k in ("boot", "state", "id", "mode", "file")) + ',"busy":false'
        if firmware != "none":
            text += f',"firmware":"TF_43","version":"{firmware}","build":"TF_43_DIRECT_CONTROL_{firmware.replace(".", "_")}"'
        text += "}"
        self.reply(text.encode(), "application/json", headers={"Cache-Control": "no-store"})

    def software(self):
        return "TF_42" if not direct else "TF_43_DIRECT_CONTROL_" + ("3_0_1" if firmware == "none" else firmware.replace(".", "_"))

    def install(self):
        """The update page: one form with the file. The image is checked like the real one does before it's used."""
        global wifi_off
        size, kind = int(self.headers["Content-Length"]), self.headers["Content-Type"]
        print("update", self.request_version, dict(self.headers), flush=True)
        body = b""
        while len(body) < size:
            piece = self.rfile.read(min(16384, size - len(body)))
            if not piece: print("update cut off at", len(body), flush=True); self.close_connection = True; return
            body += piece
            time.sleep(0.03)
            if update == "cut" and len(body) > size / 2: self.connection.close(); self.close_connection = True; return
        mark = b"--" + kind.split("boundary=")[1].encode()
        head, image = body.split(b"\r\n\r\n", 1)
        end = b"\r\n" + mark + b"--\r\n"
        if not head.startswith(mark + b"\r\n") or b'name="file"; filename="' not in head or not image.endswith(end):
            return self.reply(b"Firmware update incomplete", status=500)
        image = image[:-len(end)]
        if update == "refuse" or job["state"] != "idle": return self.reply(b"Device busy", status=500)
        if image[:1] != b"\xe9" or hashlib.sha256(image[:-32]).digest() != image[-32:]:
            return self.reply(b"OTA end: Could Not Activate The Firmware", status=500)
        print("installed", len(image), hashlib.sha256(image).hexdigest(), flush=True)
        if update == "lost": self.close_connection = True
        else: self.reply(b"OK: image verified and selected. Rebooting.", headers={"Connection": "close"})
        threading.Thread(target=self.restart, args=(image,), daemon=True).start()

    def restart(self, image):
        global wifi_off, firmware, direct, slot
        time.sleep(0.3)
        wifi_off = True
        if update == "gone": return
        time.sleep(reboot)
        if update != "old":
            firmware = ".".join(re.search(rb"TF_43_DIRECT_CONTROL_(\d)_(\d)_(\d)", image).group(i).decode() for i in (1, 2, 3))
            direct, slot = True, "app0" if slot == "app1" else "app1"
        job.update(boot=hexes(16), state="idle", id="", mode="", file="")
        wifi_off = False

    def do_GET(self):
        if self.off(): return
        p = urllib.parse.unquote(self.path.split("?")[0])
        if p == "/firmware_status":
            return self.reply(f'{{"version":"{self.software()}","heap":110980,"largest_heap":65524,"psram":0,"free_psram":0,"running":"{slot}","boot":"{slot}","reset":1}}'.encode(), "application/json")
        if direct and p == "/pickupLab/control": return self.status()
        if p == "/serverFiles":
            items = "".join(f"<a href='/{f}' download>{f}&nbsp&nbspSize bits = {os.path.getsize(os.path.join(root, f))}</a><br>" for f in names())
            return self.reply(f"<html><body><h2>Files</h2>{items}</body></html>".encode(), "text/html")
        f = os.path.join(root, os.path.basename(p))
        if not os.path.isfile(f): return self.missing()
        self.reply(open(f, "rb").read())

    def do_POST(self):
        if self.path == "/update": return self.off() or self.install()
        form = dict(urllib.parse.parse_qsl(self.rfile.read(int(self.headers.get("Content-Length", 0))).decode()))
        if self.off(): return
        if self.path == "/delete":
            f = os.path.join(root, os.path.basename(form.get("delete", "")))
            if f.endswith(".txt") and os.path.isfile(f): os.remove(f)
            return self.reply(b"OK")
        if not direct or self.path not in ("/pickupLab/start", "/pickupLab/ack"): return self.missing()
        with lock:
            if self.path == "/pickupLab/ack":
                if form.get("boot") != job["boot"] or form.get("id") != job["id"] or job["state"] not in ("completed", "failed"):
                    return self.reply(b"No matching finished job.", status=409)
                job["state"] = "idle"
                return self.status()
            if no := refusal(form): return self.reply(no[1].encode(), status=no[0])
            if form["id"] == job["id"]: return self.status()
            name, mode = form["name"], form["mode"]
            job.update(state="queued", id=form["id"], mode=mode, file="")
            print("start", name, mode, flush=True)
            if "LOST" in name: self.close_connection = True
            else: self.status()
            threading.Thread(target=measure, args=(name, mode), daemon=True).start()

    def log_message(self, *a): pass


http.server.ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()
