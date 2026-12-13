"""Exercise the desktop UI without accessing T3 Code, disk preferences or the clipboard."""
import time
import unittest
from unittest.mock import patch

try:
    import tkinter as tk
    import ui
except ModuleNotFoundError as e:
    if e.name not in ("tkinter", "_tkinter"):
        raise
    raise unittest.SkipTest("Tk is not installed")


def sample():
    def model(name, levels):
        return dict(Name=name, Id=name.lower(), Reasoning=levels)

    one = dict(Id="first", Name="Codex", Driver="codex", Status="ready", Enabled=True,
               Version="1.0", Models=[model("Shared", ["low","high"]),model("Alpha",[])])
    two = dict(Id="second", Name="Antigravity", Driver="antigravity", Status="disabled", Enabled=False,
               Version="", Models=[model("Shared", ["max","high","low"])])
    return dict(Providers=[one,two], Live=True, Warning="", UpdatedUtc="2026-03-01T10:00:00+00:00")


class Views(unittest.TestCase):
    def setUp(self):
        try:
            self.root = tk.Tk()
        except tk.TclError as e:
            self.skipTest(f"No Tk display: {e}")
        self.root.withdraw()
        self.errors = []
        self.root.report_callback_exception = lambda _type, error, _tb: self.errors.append(error)
        self.addCleanup(self.cleanup)
        backend = patch.object(ui, "catalog")
        self.addCleanup(backend.stop)
        self.backend = backend.start()
        self.backend.read_preferences.return_value = {"table":False, "sort":0, "stars":[]}
        self.backend.cached.return_value = sample()
        self.backend.load.return_value = sample()
        self.app = ui.App(self.root)
        self.wait_for_load()

    def cleanup(self):
        if hasattr(self, "app"):
            self.app.head.unbind("<Configure>")
            self.app.body.unbind("<Configure>")
        self.root.update_idletasks()
        for job in self.root.tk.call("after", "info"):
            self.root.after_cancel(job)
        self.root.destroy()
        if self.errors:
            raise self.errors[0]

    def wait_for_load(self):
        deadline = time.monotonic() + 4
        while self.app.busy and time.monotonic() < deadline:
            self.root.update()
            time.sleep(.005)
        self.assertFalse(self.app.busy)

    def test_selection(self):
        app = self.app
        self.assertEqual(len(app.visible),3)
        for width,columns in [(930,3),(540,2),(490,1)]:
            with patch.object(app.body,"winfo_width",return_value=width):
                app.render()
                self.assertEqual(app.columns, columns)
        app.query.set("shared CODEX")
        self.assertEqual(len(app.visible),1)
        app.favorite(app.visible[0])
        app.navigate("star")
        self.assertEqual([x.provider["Id"] for x in app.visible],["first"])
        app.navigate("p:second")
        self.assertNotIn(app.visible[0].key,app.stars)
        app.navigate("ready")
        self.assertEqual(len(app.visible),2)
        app.set_view(True)
        app.set_sort(1)
        self.assertEqual(app.visible[0].model["Id"],"alpha")
        prefs = self.backend.save_preferences.call_args[0][0]
        self.assertEqual((prefs["table"],prefs["sort"],len(prefs["stars"])),(True,1,1))
        app.query.set("nothing")
        self.assertFalse(app.visible)
        app.clear()
        self.assertEqual(len(app.visible),2)

    def test_details_and_offline(self):
        app = self.app
        app.show_detail(app.visible[0])
        text = [app.drawer.itemcget(i,"text") for i in app.drawer.find_all() if app.drawer.type(i)=="text"]
        self.assertIn("high",text)
        with patch.object(self.root,"clipboard_clear"), patch.object(self.root,"clipboard_append") as copy:
            app.copy_detail(None)
            copy.assert_called_once_with("shared")
        app.escape()
        self.assertIsNone(app.detail)
        self.backend.load.return_value = dict(Providers=[],Live=False,Warning="Offline",UpdatedUtc="")
        app.reload(True)
        self.wait_for_load()
        self.backend.load.assert_called_with(refresh=True)
        self.assertFalse(app.visible)
        self.assertFalse(app.snapshot["Live"])
        app.open_t3()
        self.backend.open_t3.assert_called_once_with()
