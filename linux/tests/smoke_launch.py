"""Ensure both distribution entry points create a working Tk window under Xvfb."""
import os
import subprocess
import sys
import tempfile
import time
import tkinter as tk

with tempfile.TemporaryDirectory() as temp:
    env = dict(os.environ, HOME=temp, T3CODE_HOME=temp, XDG_CACHE_HOME=temp, XDG_CONFIG_HOME=temp)
    for path in sys.argv[1:]:
        root = tk.Tk()
        root.withdraw()
        before = set(root.tk.call("winfo", "interps"))
        app = subprocess.Popen([path], cwd=temp, env=env, stderr=subprocess.PIPE, text=True)
        try:
            end = time.monotonic() + 10
            while time.monotonic() < end and app.poll() is None:
                root.update()
                if set(root.tk.call("winfo", "interps")) - before:
                    time.sleep(1)
                    assert app.poll() is None
                    print("Launched", path)
                    break
                time.sleep(.1)
            else:
                raise RuntimeError("Application did not launch")
        finally:
            root.destroy()
            if app.poll() is None:
                app.terminate()
            errors = app.communicate(timeout=5)[1]
            if errors:
                print(errors)
                assert "Traceback" not in errors
