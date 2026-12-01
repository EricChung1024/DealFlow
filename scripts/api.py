"""小工具：用 API 操作系統（模擬不同人登入）。只用 Python 標準庫。"""
import json
import os
import urllib.error
import urllib.request

BASE = os.environ.get("DEALFLOW_API", "http://localhost:5076")
PASSWORD = os.environ.get("DEALFLOW_DEMO_PASSWORD", "demo1234")
_tokens = {}


def login(email):
    if email not in _tokens:
        _tokens[email] = call("POST", "/api/auth/login", {"email": email, "password": PASSWORD}, token=None)["token"]
    return _tokens[email]


def call(method, path, body=None, as_user=None, token="auto"):
    if token == "auto":
        token = login(as_user or "admin@chihaya.example.com")
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r:
            raw = r.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as e:
        msg = e.read().decode()
        try:
            msg = json.loads(msg).get("message", msg)
        except Exception:
            pass
        raise RuntimeError(f"{method} {path} → {e.code}：{msg}") from None
