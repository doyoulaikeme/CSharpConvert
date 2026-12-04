"""本地 mock 模型服务：模拟 OpenAI 兼容的 /v1/chat/completions，用来验证 translate 链路。
不依赖任何第三方包：python mock_llm.py 18090
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, HTTPServer

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 18090

JAVA_BODY = """// MOCK: 由本地 mock 模型返回的占位实现
// TODO: 接真实模型后这里会是完整业务逻辑
return null;
"""


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        length = int(self.headers.get("Content-Length", "0"))
        self.rfile.read(length)
        payload = {
            "choices": [
                {"index": 0, "message": {"role": "assistant", "content": JAVA_BODY}, "finish_reason": "stop"}
            ],
            "usage": {"prompt_tokens": 100, "completion_tokens": 40},
        }
        body = json.dumps(payload).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        body = json.dumps({"data": [{"id": "mock-coder"}]}).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, fmt, *args):
        pass


if __name__ == "__main__":
    print("mock listening on", PORT, flush=True)
    HTTPServer(("127.0.0.1", PORT), Handler).serve_forever()