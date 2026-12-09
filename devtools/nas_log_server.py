#!/usr/bin/env python3
"""大屏日志接收服务（部署在飞牛 NAS，Python 3 标准库，无第三方依赖）。

接口：
  POST /log         客户机上报日志   JSON: {device, version, date, content}
  GET  /logs        列出已接收日志文件（JSON 数组）
  GET  /log/<name>  读取某个日志文件内容
  GET  /health      健康检查

日志按 设备名/日期 存到 LOG_DIR，避免多客户机互相覆盖。
只绑定 0.0.0.0:8765，供局域网客户机访问（勿暴露到公网）。
"""
import json
import os
import re
import sys
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, unquote

LOG_DIR = os.environ.get("KIOSK_LOG_DIR", "/home/Aa112211/kiosk-logs")
PORT = int(os.environ.get("KIOSK_LOG_PORT", "8765"))
os.makedirs(LOG_DIR, exist_ok=True)

MAX_BODY = 8 * 1024 * 1024  # 单次上报上限 8MB


def safe_name(s: str) -> str:
    """清洗文件名/目录名，防目录穿越。"""
    s = re.sub(r"[^\w\u4e00-\u9fff.\-]", "_", (s or "unknown").strip())
    return s[:80] or "unknown"


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):
        # 服务自身访问日志写到 stderr，由 nohup 重定向到文件
        sys.stderr.write("[%s] %s\n" % (datetime.now().strftime("%Y-%m-%d %H:%M:%S"), fmt % args))

    def _json(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _text(self, code, text):
        body = text.encode("utf-8", errors="replace")
        self.send_response(code)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        path = urlparse(self.path).path
        if path == "/health":
            return self._json(200, {"ok": True, "time": datetime.now().isoformat(timespec="seconds")})
        if path == "/logs":
            items = []
            for root, _dirs, files in os.walk(LOG_DIR):
                for f in files:
                    if f.endswith(".log"):
                        full = os.path.join(root, f)
                        rel = os.path.relpath(full, LOG_DIR).replace("\\", "/")
                        items.append({"name": rel, "size": os.path.getsize(full),
                                      "mtime": datetime.fromtimestamp(os.path.getmtime(full)).isoformat(timespec="seconds")})
            items.sort(key=lambda x: x["mtime"], reverse=True)
            return self._json(200, {"logs": items[:200]})
        if path.startswith("/log/"):
            name = unquote(path[len("/log/"):])
            full = os.path.normpath(os.path.join(LOG_DIR, name))
            if not full.startswith(os.path.abspath(LOG_DIR)):
                return self._json(403, {"error": "forbidden"})
            if not os.path.isfile(full):
                return self._json(404, {"error": "not found"})
            with open(full, "r", encoding="utf-8", errors="replace") as fh:
                return self._text(200, fh.read())
        return self._json(404, {"error": "not found"})

    def do_POST(self):
        path = urlparse(self.path).path
        if path != "/log":
            return self._json(404, {"error": "not found"})
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            return self._json(400, {"error": "bad content-length"})
        if length <= 0 or length > MAX_BODY:
            return self._json(413, {"error": "body too large or empty"})
        raw = self.rfile.read(length)
        try:
            data = json.loads(raw.decode("utf-8"))
        except Exception as ex:
            return self._json(400, {"error": "bad json: " + str(ex)})

        device = safe_name(str(data.get("device", "unknown")))
        version = safe_name(str(data.get("version", "")))
        date = safe_name(str(data.get("date", datetime.now().strftime("%Y-%m-%d"))))
        content = str(data.get("content", ""))
        if not content:
            return self._json(400, {"error": "empty content"})

        dev_dir = os.path.join(LOG_DIR, device)
        os.makedirs(dev_dir, exist_ok=True)
        target = os.path.join(dev_dir, date + ".log")
        header = "\n===== 上报 %s 版本=%s 设备=%s =====\n" % (
            datetime.now().strftime("%Y-%m-%d %H:%M:%S"), version, device)
        with open(target, "a", encoding="utf-8") as fh:
            fh.write(header)
            fh.write(content if content.endswith("\n") else content + "\n")
        return self._json(200, {"ok": True, "saved": os.path.relpath(target, LOG_DIR).replace("\\", "/"), "bytes": length})


if __name__ == "__main__":
    srv = ThreadingHTTPServer(("0.0.0.0", PORT), Handler)
    print("kiosk log server listening on 0.0.0.0:%d, dir=%s" % (PORT, LOG_DIR), flush=True)
    srv.serve_forever()
