"""HTTP integration smoke test against the actual ASP.NET Core process.

Run after build: DOTNET=/path/to/dotnet python3 tests/integration.py
No third-party test packages required. A temporary data file is deleted after the test.
"""
import datetime
import json
import os
import pathlib
import socket
import subprocess
import tempfile
import time
import unittest
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[1]
DLL = ROOT / "src" / "AssetCare" / "bin" / "Release" / "net8.0" / "AssetCare.dll"
PROJECT = ROOT / "src" / "AssetCare"
DOTNET = os.environ.get("DOTNET", "dotnet")


class IntegrationTest(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.path = pathlib.Path(self.temp.name) / "test.json"
        self.proc = None
        self.start()

    def tearDown(self):
        self.stop()
        self.temp.cleanup()

    def start(self):
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        self.url = "http://127.0.0.1:" + str(port)
        self.proc = subprocess.Popen(
            [DOTNET, str(DLL), "--urls", self.url, "--AssetCare:DataFile", str(self.path)],
            cwd=PROJECT,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.STDOUT,
            env={**os.environ, "ASPNETCORE_ENVIRONMENT": "Production"},
        )
        for _ in range(100):
            if self.proc.poll() is not None:
                self.fail("Application process exited before serving.")
            try:
                if self.request("GET", "/api/health")[0] == 200:
                    return
            except OSError:
                time.sleep(0.1)
        self.fail("Application did not become healthy.")

    def stop(self):
        if self.proc and self.proc.poll() is None:
            self.proc.terminate()
            try:
                self.proc.wait(5)
            except subprocess.TimeoutExpired:
                self.proc.kill()
                self.proc.wait()

    def request(self, method, path, body=None):
        payload = json.dumps(body).encode() if body is not None else None
        req = urllib.request.Request(self.url + path, data=payload, method=method,
                                     headers={"Content-Type": "application/json"})
        try:
            response = urllib.request.urlopen(req, timeout=4)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            raw = response.read()
            if raw and "json" in response.headers.get("Content-Type", ""):
                return response.status, json.loads(raw)
            return response.status, raw.decode()

    def data(self, method, path, body=None, expected=200):
        status, data = self.request(method, path, body)
        self.assertEqual(status, expected, data)
        return data

    @staticmethod
    def asset(code="AT-900"):
        return {"code": code, "name": "Synthetic test motor", "location": "Demo lab",
                "status": "Operational", "nextService": None}

    @staticmethod
    def order(asset_id):
        return {"assetId": asset_id, "title": "Test inspection", "assignee": "Demo operator",
                "priority": "Critical", "dueDate": datetime.date.today().isoformat()}

    def test_dashboard_and_static_entrypoint(self):
        page = self.data("GET", "/")
        self.assertIn("Keep equipment ready.", page)
        self.assertIn("app.js", page)
        self.assertIn("async function api", self.data("GET", "/app.js"))
        self.assertIn(".dashboard-grid", self.data("GET", "/styles.css"))
        d = self.data("GET", "/api/dashboard")
        self.assertEqual(d["totalAssets"], 8)
        self.assertEqual(d["operationalAssets"], 5)
        self.assertEqual(d["activeOrders"], 5)
        self.assertEqual(d["overdueOrders"], 1)
        self.assertEqual(sum(x["count"] for x in d["assetHealth"]), d["totalAssets"])
        self.assertEqual(sum(x["count"] for x in d["orderFlow"]), 6)
        self.assertEqual(self.request("GET", "/api/unknown")[0], 404)

    def test_create_filter_update_delete_asset(self):
        asset = self.data("POST", "/api/assets", self.asset(), 201)
        identifier = asset["id"]
        self.assertEqual(self.data("GET", "/api/assets?q=AT-900"), [asset])
        changed = self.data("PUT", "/api/assets/" + identifier,
                            {**self.asset(), "status": "Maintenance"})
        self.assertEqual(changed["status"], "Maintenance")
        self.assertTrue(any(x["id"] == identifier for x in self.data("GET", "/api/assets?status=Maintenance")))
        self.data("DELETE", "/api/assets/" + identifier, expected=204)
        self.data("GET", "/api/assets/" + identifier, expected=404)

    def test_invalid_and_duplicate_asset(self):
        self.data("POST", "/api/assets", {**self.asset(), "name": ""}, 400)
        self.data("POST", "/api/assets", {**self.asset(), "status": "Unknown"}, 400)
        self.data("POST", "/api/assets", self.asset(), 201)
        self.data("POST", "/api/assets", self.asset("at-900"), 409)

    def test_order_lifecycle_and_reference_integrity(self):
        asset = self.data("POST", "/api/assets", self.asset(), 201)
        order = self.data("POST", "/api/work-orders", self.order(asset["id"]), 201)
        path = "/api/work-orders/" + order["id"]
        self.assertEqual(order["status"], "Open")
        self.assertEqual(order["completedAt"], None)
        self.data("DELETE", "/api/assets/" + asset["id"], expected=409)
        self.data("PATCH", path + "/status", {"status": "Completed"}, 409)
        started = self.data("PATCH", path + "/status", {"status": "In progress"})
        self.assertEqual(started["status"], "In progress")
        updated = self.data("PUT", path, {**self.order(asset["id"]), "title": "Updated inspection"})
        self.assertEqual(updated["title"], "Updated inspection")
        completed = self.data("PATCH", path + "/status", {"status": "Completed"})
        self.assertIsNotNone(completed["completedAt"])
        self.data("PUT", path, self.order(asset["id"]), 409)
        self.data("PATCH", path + "/status", {"status": "Open"}, 409)
        matches = self.data("GET", "/api/work-orders?q=Updated&status=Completed&priority=Critical")
        self.assertEqual([o["id"] for o in matches], [order["id"]])

    def test_order_validation(self):
        self.data("POST", "/api/work-orders", self.order("00000000-0000-0000-0000-000000000000"), 400)
        asset = self.data("GET", "/api/assets")[0]
        self.data("POST", "/api/work-orders", {**self.order(asset["id"]), "priority": "Extreme"}, 400)
        self.data("POST", "/api/work-orders", {**self.order(asset["id"]), "dueDate": None}, 400)

    def test_data_survives_restart(self):
        asset = self.data("POST", "/api/assets", self.asset(), 201)
        order = self.data("POST", "/api/work-orders", self.order(asset["id"]), 201)
        self.stop()
        self.start()
        self.assertEqual(self.data("GET", "/api/assets/" + asset["id"]), asset)
        self.assertEqual(self.data("GET", "/api/work-orders/" + order["id"]), order)


if __name__ == "__main__":
    unittest.main(verbosity=2)
