import http.server, os, sys, urllib.parse
root = sys.argv[1]; port = int(sys.argv[2])
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        p = urllib.parse.unquote(self.path.split("?")[0])
        if p == "/serverFiles":
            items = "".join(f"<a href='/{f}' download>{f}&nbsp&nbspSize bits = {os.path.getsize(os.path.join(root,f))}</a><br>"
                            for f in sorted(os.listdir(root)) if f.endswith(".txt"))
            body = f"<html><body><h2>Files</h2>{items}</body></html>".encode()
            ct = "text/html"
        else:
            f = os.path.join(root, os.path.basename(p))
            if not os.path.isfile(f): self.send_error(404); return
            body = open(f,"rb").read(); ct = "text/plain"
        self.send_response(200); self.send_header("Content-Type", ct); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)
    def log_message(self, *a): pass
http.server.ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()
