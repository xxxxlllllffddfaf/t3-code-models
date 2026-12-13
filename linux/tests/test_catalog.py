import json
import os
import sys
import tempfile
import unittest
from contextlib import contextmanager
from pathlib import Path
from unittest.mock import patch, Mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import catalog


def row(instance="one", enabled=True, slug="model-1"):
    return {"instanceId": instance, "driver": "example", "enabled": enabled, "installed": True,
            "auth": {"status": "authenticated", "email": "do-not-store@example.invalid"},
            "status": "ready", "models": [{"slug": slug, "capabilities": {
                "optionDescriptors": [{"id": "effort", "options": [{"id": "high"}, {"id": "low"}]},
                                      {"id": "unrelated", "options": [{"id": "unrelated"}]}]}}]}


class CatalogTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        home = Path(tmp.name)
        (home / "userdata").mkdir()
        for attr, value in (("HOME", home), ("CACHE", home / "cache/list"), ("PREFERENCES", home / "prefs/state")):
            p = patch.object(catalog, attr, value)
            p.start()
            self.addCleanup(p.stop)

    def test_only_local_origins(self):
        runtime = catalog.HOME / "userdata/server-runtime.json"
        for origin in ("http://example.org:8080", "http://127.0.0.1:8000/login", "http://user@localhost:80",
                       "http://127.0.0.1.example.org:9000", "https://localhost:9000", "http://localhost:0"):
            runtime.write_text(json.dumps({"origin": origin}))
            with self.assertRaises(ValueError):
                catalog._port()
        runtime.write_text(json.dumps({"origin": "http://127.0.0.1:8000/"}))
        self.assertEqual(catalog._port(), 8000)

    def test_preferences(self):
        prefs = {"stars": ["one:model-1"], "sort": 2, "table": True}
        catalog.save_preferences(prefs)
        self.assertEqual(catalog.read_preferences(), prefs)
        if os.name == "posix":
            self.assertEqual(catalog.PREFERENCES.stat().st_mode & 0o077, 0)
        catalog.PREFERENCES.write_text("{bad")
        self.assertEqual(catalog.read_preferences()["stars"], [])

    def test_isolated_refresh(self):
        rows = [row(), row("two"), row("three", False)]
        warnings = []
        with patch.object(catalog, "_request", side_effect=[rows, ValueError(), [row("two", slug="new")]]) as call:
            parsed = catalog._fetch(None, True, warnings)
        self.assertEqual(call.call_count, 3)
        self.assertEqual([x["Models"][0]["Id"] for x in parsed], ["model-1", "new", "model-1"])
        self.assertEqual(parsed[0]["Models"][0]["Reasoning"], ["high", "low"])
        self.assertEqual(parsed[-1]["Status"], "disabled")
        self.assertEqual(len(warnings), 1)
        self.assertNotIn("do-not-store", json.dumps(parsed))

    def test_cache_fallback(self):
        @contextmanager
        def fake_connection(*args):
            yield Mock()
        with patch.object(catalog, "_cli", return_value="t3"), patch.object(catalog, "_connection", fake_connection), \
                patch.object(catalog, "_request", return_value=[row()]):
            data = catalog.load()
        self.assertTrue(data["Live"])
        self.assertNotIn("do-not-store", catalog.CACHE.read_text())
        with patch.object(catalog, "_cli", side_effect=OSError("private command output")):
            fallback = catalog.load()
            self.assertFalse(fallback["Live"])
            self.assertNotIn("private command output", fallback["Warning"])
            self.assertEqual(fallback["Providers"], data["Providers"])
            catalog.CACHE.write_text("[]")
            self.assertEqual(catalog.load()["Providers"], [])

    def test_revoke_after_failure(self):
        with patch.object(catalog, "_port", return_value=12345), \
                patch.object(catalog.socket, "create_connection") as connect, \
                patch.object(catalog, "_session", side_effect=['{"token":"test","sessionId":"abc"}', ""]) as auth, \
                patch("websocket.create_connection", side_effect=OSError()) as ws:
            with self.assertRaises(OSError):
                with catalog._connection("t3", []):
                    self.fail("unexpected connection")
            auth.assert_called_with("t3", "revoke", "abc")
            self.assertEqual(ws.call_args.kwargs["redirect_limit"], 0)
            self.assertEqual(connect.call_args.args[0][0], "127.0.0.1")

    def test_batched_response(self):
        ws = Mock()
        ws.recv.return_value = json.dumps([{"_tag": "Ping"}, {"_tag": "Exit", "requestId": "2",
            "exit": {"_tag": "Success", "value": {"providers": [row()]}}}])
        self.assertEqual(catalog._request(ws, 2, "one"), [row()])
        self.assertEqual(json.loads(ws.send.call_args_list[1].args[0]), {"_tag": "Pong"})
        self.assertEqual(json.loads(ws.send.call_args_list[0].args[0])["payload"]["instanceId"], "one")
