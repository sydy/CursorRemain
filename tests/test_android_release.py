import hashlib
import http.client
import json
import os
import sys
import tempfile
import threading
import unittest
from http.server import ThreadingHTTPServer

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, "web"))
import server as web_server  # noqa: E402


class AndroidReleaseEndpointTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.TemporaryDirectory()
        cls.android_dir = os.path.join(cls.tmp.name, "android")
        os.makedirs(cls.android_dir, exist_ok=True)
        cls.static_dir = os.path.join(cls.tmp.name, "public")
        os.makedirs(cls.static_dir, exist_ok=True)
        with open(os.path.join(cls.static_dir, "android.html"), "w", encoding="utf-8") as f:
            f.write("<html>ok</html>")
        cls.apk_bytes = b"PK\x03\x04fake-apk-payload" * 100
        apk_path = os.path.join(cls.android_dir, "Remain-1.0.0.apk")
        with open(apk_path, "wb") as f:
            f.write(cls.apk_bytes)
        cls.sha = hashlib.sha256(cls.apk_bytes).hexdigest()
        manifest = {
            "versionCode": 1,
            "versionName": "1.0.0",
            "notes": "首个 Android 正式版",
            "sha256": cls.sha,
            "size": len(cls.apk_bytes),
            "apkUrl": "/android/download/Remain-1.0.0.apk",
            "publishedAt": "2026-12-30",
        }
        with open(os.path.join(cls.android_dir, "manifest.json"), "w", encoding="utf-8") as f:
            json.dump(manifest, f, ensure_ascii=False)

        web_server.Handler.static_dir = cls.static_dir
        web_server.Handler.android_dir = cls.android_dir
        web_server.Handler.mode = "proxy"
        cls.httpd = ThreadingHTTPServer(("127.0.0.1", 0), web_server.Handler)
        cls.port = cls.httpd.server_address[1]
        cls.thread = threading.Thread(target=cls.httpd.serve_forever, daemon=True)
        cls.thread.start()

    @classmethod
    def tearDownClass(cls):
        cls.httpd.shutdown()
        cls.httpd.server_close()
        cls.tmp.cleanup()

    def _req(self, method, path, headers=None):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        conn.request(method, path, headers=headers or {})
        resp = conn.getresponse()
        body = resp.read()
        h = dict(resp.getheaders())
        conn.close()
        return resp.status, h, body

    def test_update_manifest(self):
        status, headers, body = self._req("GET", "/api/android/update?current=1")
        self.assertEqual(status, 200)
        data = json.loads(body.decode("utf-8"))
        self.assertEqual(data["versionCode"], 1)
        self.assertEqual(data["sha256"], self.sha)
        self.assertTrue(data["apkUrl"].startswith("https://remain.harker.cn/android/download/"))
        self.assertEqual(headers.get("Cache-Control"), "no-store")

    def test_download_and_head(self):
        status, headers, body = self._req("GET", "/android/download/Remain-1.0.0.apk")
        self.assertEqual(status, 200)
        self.assertEqual(body, self.apk_bytes)
        self.assertEqual(headers.get("Content-Type"), "application/vnd.android.package-archive")

        status2, headers2, body2 = self._req("HEAD", "/android/download/Remain-1.0.0.apk")
        self.assertEqual(status2, 200)
        self.assertEqual(body2, b"")
        self.assertEqual(int(headers2.get("Content-Length")), len(self.apk_bytes))

    def test_traversal_and_missing_rejected(self):
        for bad in ("/android/download/..%2fserver.py", "/android/download/manifest.json", "/android/download/missing.apk"):
            status, _, _ = self._req("GET", bad)
            self.assertEqual(status, 404, bad)

    def test_missing_manifest_returns_404(self):
        old = web_server.Handler.android_dir
        try:
            web_server.Handler.android_dir = tempfile.mkdtemp()
            status, _, _ = self._req("GET", "/api/android/update")
            self.assertEqual(status, 404)
        finally:
            web_server.Handler.android_dir = old


if __name__ == "__main__":
    unittest.main()
