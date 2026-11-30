"""Phục vụ riêng ứng dụng minh họa trên loopback, không gọi dịch vụ sản xuất."""
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import argparse

parser = argparse.ArgumentParser(description="Mở mô hình dây chuyền 3D cục bộ.")
parser.add_argument("--port", type=int, default=8768)
args = parser.parse_args()
root = str(Path(__file__).resolve().parent)

class Handler(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map,
        ".js": "application/javascript", ".mjs": "application/javascript",
        ".css": "text/css", ".html": "text/html; charset=utf-8"}

    def __init__(self, *values, **kwargs):
        super().__init__(*values, directory=root, **kwargs)

print(f"Mô hình 3D: http://127.0.0.1:{args.port}", flush=True)
ThreadingHTTPServer(("127.0.0.1", args.port), Handler).serve_forever()
