"""本地 mock 模型：专门用来验证 CompileFixer 的自愈链路。

收到请求后不"思考"，只做一件事：从提示词里认出是哪个 .java 文件，
把 FIXED_DIR 下同名（正确的）文件原样返回，模拟"模型一次就改对"。
这样可以在没有真实模型/K 的情况下，验证：报错解析 → 请求 → 覆盖写 → 再编译 全链路。

用法：
    python tools/mock_fixer.py 18091 D:\\convert-out\\fix-src
"""
import json
import os
import re
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 18091
FIXED_DIR = sys.argv[2] if len(sys.argv) > 2 else r"D:\convert-out\fix-src"
LOG = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mock_fixer.log")

JAVA_RE = re.compile(r"([A-Za-z0-9_]+\.java)")


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        length = int(self.headers.get("Content-Length", 0))
        raw = self.rfile.read(length).decode("utf-8", "replace")
        prompt = raw
        try:
            body = json.loads(raw)
            msgs = body.get("messages") or []
            prompt = "\n".join(str(m.get("content", "")) for m in msgs)
        except Exception:
            pass

        names = JAVA_RE.findall(prompt)
        content = ""
        for name in names:
            path = os.path.join(FIXED_DIR, name)
            if os.path.isfile(path):
                with open(path, "r", encoding="utf-8") as f:
                    content = f.read()
                break

        with open(LOG, "a", encoding="utf-8") as f:
            f.write("=== 请求 " + (names[0] if names else "?") + " 长度 " + str(len(prompt)) + "\n")
            f.write(prompt[:1500] + "\n")
            f.write("--- 返回长度 " + str(len(content)) + "\n")

        payload = {
            "id": "mock",
            "object": "chat.completion",
            "choices": [{"index": 0, "message": {"role": "assistant", "content": content},
                         "finish_reason": "stop"}],
            "usage": {"prompt_tokens": 0, "completion_tokens": 0, "total_tokens": 0},
        }
        data = json.dumps(payload).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


if __name__ == "__main__":
    ThreadingHTTPServer(("127.0.0.1", PORT), Handler).serve_forever()