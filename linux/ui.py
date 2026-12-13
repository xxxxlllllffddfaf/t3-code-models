#!/usr/bin/env python3
"""Native Linux frontend for the T3 Code Models catalog."""
import math
import queue
import threading
import tkinter as tk
from dataclasses import dataclass
from datetime import datetime
from functools import partial
from tkinter import font, ttk

import catalog


BG, SIDE, PANEL, EDGE = "#101116", "#16171d", "#1b1c24", "#30313b"
WHITE, MUTED, FAINT = "#f2f1f7", "#acafc1", "#9294a6"
ACCENT, LILAC, GREEN, GOLD = "#c4adff", "#322a47", "#75ddb1", "#ffcf74"
SORTS = ("Сначала доступные", "По названию", "По провайдеру", "Больше уровней")
LIBRARY = {"models": "Все модели", "ready": "Доступные", "star": "Избранное"}


def count(n, one, few, many):
    form = many
    if not 11 <= n % 100 <= 14:
        if n % 10 == 1:
            form = one
        elif 2 <= n % 10 <= 4:
            form = few
    return f"{n} {form}"


@dataclass
class Entry:
    provider: dict
    model: dict
    rank: int

    @property
    def key(self):
        instance = self.provider["Id"]
        return f"{len(instance)}:{instance}{self.model['Id']}"

    @property
    def ready(self):
        return self.provider["Enabled"] and self.provider["Status"] == "ready"

    @property
    def state(self):
        if self.ready:
            return "Доступна", GREEN, "#18322d"
        if not self.provider["Enabled"] or self.provider["Status"] == "disabled":
            return "Отключена", MUTED, "#2a2b35"
        if self.provider["Status"] == "unauthenticated":
            return "Нужен вход", GOLD, "#382f25"
        return "Недоступна", MUTED, "#2a2b35"

    @property
    def family(self):
        for name in ("gemini", "claude"):
            if self.model["Id"].casefold().startswith(name):
                return name
        return self.provider["Driver"].casefold()

    def matches(self, words):
        text = " ".join((self.model["Id"], self.model["Name"],
                         self.provider["Id"], self.provider["Name"])).casefold()
        return all(word in text for word in words)


def select(entries, section, stars, query, sort):
    words = query.casefold().split()
    result = []
    for item in entries:
        if section == "star" and item.key not in stars:
            continue
        if section == "ready" and not item.ready:
            continue
        if section.startswith("p:") and item.provider["Id"] != section[2:]:
            continue
        if not words or item.matches(words):
            result.append(item)
    # Interleave ready providers without changing their individual rankings.
    keys = (lambda x: (not x.ready, x.rank if x.ready else 0),
            lambda x: x.model["Name"].casefold(),
            lambda x: (x.provider["Name"].casefold(), x.provider["Id"]),
            lambda x: (-len(x.model["Reasoning"]), not x.ready))
    return sorted(result, key=keys[sort])


class Surface(tk.Canvas):
    """Canvas with reusable hit targets and keyboard navigation."""

    def __init__(self, parent, app, bg=BG, height=1, scroll=False):
        super().__init__(parent, bg=bg, bd=0, highlightthickness=0, width=1,
                         height=height, takefocus=True, yscrollincrement=1)
        self.app = app
        self.targets = []
        self.active = None
        self.bind("<Motion>", self._motion)
        self.bind("<Leave>", lambda _: self._activate(None))
        self.bind("<Button-1>", self._click)
        self.bind("<FocusIn>", lambda _: self._activate(0 if self.targets else None))
        self.bind("<FocusOut>", lambda _: self._activate(None))
        for key in ("<Return>", "<space>"):
            self.bind(key, self._invoke)
        for key in ("<Left>", "<Up>", "<Right>", "<Down>"):
            self.bind(key, self._move)
        if scroll:
            for sequence in ("<MouseWheel>", "<Button-4>", "<Button-5>"):
                self.bind(sequence, self._wheel)
            self.bind("<Prior>", lambda _: self.yview_scroll(-1, "pages"))
            self.bind("<Next>", lambda _: self.yview_scroll(1, "pages"))

    def _wheel(self, event):
        self._activate(None)
        up = event.num == 4 or event.delta > 0
        self.yview_scroll(-78 if up else 78, "units")

    def _activate(self, index):
        if self.active == index:
            return
        if self.active is not None:
            _, shape, _, normal, _ = self.targets[self.active]
            self.itemconfigure(shape, fill=normal)
        self.active = index
        self.configure(cursor="hand2" if index is not None else "")
        if index is not None:
            _, shape, _, _, hover = self.targets[index]
            self.itemconfigure(shape, fill=hover)

    def _find(self, event):
        x, y = event.x, self.canvasy(event.y)
        for i in reversed(range(len(self.targets))):
            (l, t, r, b), *_ = self.targets[i]
            if l <= x <= r and t <= y <= b:
                return i
        return None

    def _motion(self, event):
        self._activate(self._find(event))

    def _click(self, event):
        if self.app.detail and self != self.app.drawer:
            self.app.close_detail()
            return
        self.focus_set()
        self._activate(self._find(event))
        self._invoke(event)

    def _invoke(self, _):
        if self.active is not None:
            self.targets[self.active][2]()
        return "break"

    def _move(self, event):
        if not self.targets:
            return
        step = 1 if event.keysym in ("Right", "Down") else -1
        self._activate(((self.active or 0) + step) % len(self.targets))
        if self["scrollregion"]:
            _, top, _, bottom = self.targets[self.active][0]
            y = self.canvasy(0)
            if top < y or bottom > y + self.winfo_height():
                self.yview_scroll(round(top - y), "units")
        return "break"

    def reset(self):
        self.delete("all")
        self.targets.clear()
        self.active = None
        self.configure(cursor="")

    def region(self, height):
        self.configure(scrollregion=(0, 0, self.winfo_width(), max(height, self.winfo_height())))

    def box(self, bounds, fill, border="", radius=8):
        l, t, r, b = bounds
        a = min(radius, (r - l) / 2, (b - t) / 2)
        return self.create_polygon(l+a,t, r-a,t, r,t, r,t+a, r,b-a, r,b, r-a,b,
                                   l+a,b, l,b, l,b-a, l,t+a, l,t, smooth=True,
                                   splinesteps=12, fill=fill, outline=border)

    def action(self, bounds, callback, bg=PANEL, border="", hover="#343442", radius=8):
        shape = self.box(bounds, bg, border, radius)
        self.targets.append((bounds, shape, callback, bg, hover))

    def text(self, x, y, value, size=13, color=WHITE, bold=False, anchor="w",
             limit=None, mono=False, **kw):
        face = self.app.face(size, bold, mono)
        if limit is not None and face.measure(value) > limit:
            lo, hi = 0, len(value)
            while lo < hi:
                mid = (lo + hi + 1) // 2
                if face.measure(value[:mid]+"…") <= limit:
                    lo = mid
                else:
                    hi = mid-1
            value = value[:lo]+"…"
        return self.create_text(x, y, text=value, font=face, fill=color, anchor=anchor, **kw)

    def dot(self, x, y, color, radius=3):
        self.create_oval(x-radius, y-radius, x+radius, y+radius, fill=color, outline="")

    def icon(self, name, x, y, color=MUTED, size=18, filled=False):
        """Small vector symbols using a common 20-unit viewport."""
        scale = size / 20

        def coords(*points):
            return [v * scale + (x if i % 2 == 0 else y) for i, v in enumerate(points)]

        def line(*points, ink=color, weight=1.5, **kw):
            self.create_line(*coords(*points), fill=ink, width=max(1, weight*scale),
                             capstyle="round", joinstyle="round", **kw)

        def ring(*points):
            self.create_oval(*coords(*points), outline=color, width=1.5)

        if name == "star":
            points = []
            for i in range(10):
                a, r = math.pi*i/5, 9.5 if i % 2 == 0 else 4.7
                points.extend((r*math.sin(a), -r*math.cos(a)))
            self.create_polygon(*coords(*points), fill=color if filled else "", outline=color, width=1.4)
        elif name == "copy":
            line(2,-5, 2,-8, -8,-8, -8,2, -5,2)
            line(-3,-3, 7,-3, 7,7, -3,7, -3,-3)
        elif name == "ready":
            ring(-9,-9,9,9)
            line(-4,0, -1,3, 4,-3)
        elif name == "search":
            ring(-8,-8,4,4)
            line(3,3, 8,8)
        elif name == "open":
            line(1,-8, 8,-8, 8,-1)
            line(8,-8, -1,1)
            line(-3,-7, -7,-7, -7,7, 7,7, 7,3)
        elif name == "refresh":
            for angle in (30, 210):
                self.create_arc(*coords(-8,-8,8,8), style="arc", start=angle, extent=138,
                                outline=color, width=1.6)
            line(-8,-6,-8,-1,-3,-1)
            line(8,6,8,1,3,1)
        elif name == "grid":
            for i in (-8, 2):
                for j in (-8, 2):
                    self.create_rectangle(*coords(i,j,i+6,j+6), outline=color, width=1.4)
        elif name == "list":
            for j in (-6,0,6):
                line(-8,j,-7,j)
                line(-3,j,8,j)
        elif name == "sort":
            line(-5,-8,-5,8)
            line(-9,-4,-5,-8,-1,-4)
            line(5,-8,5,8)
            line(1,4,5,8,9,4)
        elif name == "x":
            line(-5,-5,5,5)
            line(-5,5,5,-5)
        elif name == "codex":
            for i in range(6):
                a = math.pi*i/3
                h, k = 4*math.cos(a), 4*math.sin(a)
                self.create_oval(*coords(h-4.8,k-4.8,h+4.8,k+4.8), outline="#d9dce6", width=1.2)
            self.dot(x, y, "#262832", scale*3.2)
        elif name == "gemini":
            self.create_polygon(*coords(0,-11, 3,-3, 11,0, 3,3, 0,11, -3,3, -11,0, -3,-3),
                                fill="#a089fc", outline="")
            self.create_polygon(*coords(0,-11, -3,-3, -11,0, -3,3, 0,11), fill="#708fff", outline="")
        elif name == "antigravity":
            line(-8,6, -6,4, 0,-12, 6,4, 8,6, ink="#359dfd", weight=3.1, smooth=True)
            line(1,-6, 6,4, 8,6, ink="#deac58", weight=2.8)
        elif name in ("claude", "claudeagent"):
            for i in range(13):
                a = math.pi*i*2/13
                line(0,0, 8.6*math.cos(a), 8.6*math.sin(a), ink="#f59168", weight=2.1)
        elif name == "kiro":
            line(-7,7,-7,-3,-4,-7,0,-8,4,-7,7,-3,7,7,4,5,0,7,-4,5,-7,7,ink=ACCENT)
            for i in (-2.5,2.5):
                line(i,-1,i,1.5,ink=ACCENT)
        elif name in ("fx","pi"):
            self.text(x,y,"ƒx" if name=="fx" else "π",16,"#7ddbd8",True,anchor="center")
        else:
            line(-9,-4, 0,-9, 9,-4, 0,1, -9,-4)
            for i in (0,4):
                line(-9,i, 0,5+i, 9,i)

    def badge(self, item, x, y, size):
        color = {"gemini": "#2b2949", "claude": "#3b2923"}.get(item.family, "#292c35")
        d = size/2
        self.box((x-d, y-d, x+d, y+d), color)
        self.icon(item.family, x, y, size=size*.7)

    def status(self, item, x, y):
        text, fg, bg = item.state
        width = self.app.face(12).measure(text)+29
        self.box((x,y-12,x+width,y+12), bg, radius=12)
        self.dot(x+11,y,fg)
        self.text(x+20,y,text,12,fg)

    def levels(self, item, x, y):
        n = len(item.model["Reasoning"])
        if not n:
            self.text(x,y,"По умолчанию",12,MUTED,anchor="e")
            return
        name = count(n,"уровень","уровня","уровней")
        self.text(x,y,name,12,"#c2c1d0",anchor="e")
        start = x - self.app.face(12).measure(name) - 25
        for i, color in enumerate(("#81719e","#9784bb","#ad95d8",ACCENT)):
            xx = start + i*5
            self.create_line(xx,y+6,xx,y+1-3*i,fill=color,width=3)


class App:
    def __init__(self, root):
        self.root = root
        root.title("T3 Code Models")
        root.configure(bg=BG)
        root.minsize(790, 500)
        width = min(root.winfo_screenwidth()-36, 1236)
        height = min(root.winfo_screenheight()-90, 820)
        root.geometry(f"{width}x{height}")

        families = set(font.families(root))
        self.sans = next((f for f in ("Inter","Segoe UI","Noto Sans","DejaVu Sans") if f in families), "sans")
        self.mono = font.nametofont("TkFixedFont", root=root).actual("family")
        self.fonts = {}
        self.snapshot = catalog.cached() or {"Providers": [], "Live": False, "UpdatedUtc": "", "Warning": ""}
        self.snapshot["Live"] = False
        prefs = catalog.read_preferences() or {}
        self.table = bool(prefs.get("table", False))
        self.sort = prefs.get("sort", 0)
        if type(self.sort) is not int or self.sort not in range(len(SORTS)):
            self.sort = 0
        self.stars = {s for s in prefs.get("stars", []) if isinstance(s, str)}
        self.busy = False
        self.detail = None
        self.section = "models"
        self.results = queue.Queue()
        self.timer = self.resize_job = None
        self.query = tk.StringVar(master=root)

        style = ttk.Style(root)
        style.theme_use("clam")
        style.configure("Dark.Vertical.TScrollbar", background="#444653", troughcolor=BG,
                        bordercolor=BG, lightcolor="#444653", darkcolor="#444653",
                        width=9, arrowsize=8, arrowcolor=MUTED, gripcount=0)
        style.map("Dark.Vertical.TScrollbar", background=[("active", "#636679")])

        sidebar = tk.Frame(root, bg=SIDE, width=225)
        sidebar.pack(side="left", fill="y")
        sidebar.pack_propagate(False)
        tk.Frame(root, bg=EDGE, width=1).pack(side="left", fill="y")
        brand = Surface(sidebar, self, SIDE, 79)
        brand.configure(takefocus=False)
        brand.pack(fill="x")
        brand.box((20,23,52,55), ACCENT, radius=11)
        brand.icon("models",36,39,"#332656",22)
        brand.text(63,39,"T3 Code",16,WHITE,True)
        brand.text(68+self.face(16,True).measure("T3 Code"),39,"Models",16,ACCENT,True)
        self.footer = Surface(sidebar, self, SIDE, 128)
        self.footer.pack(fill="x", side="bottom")
        self.nav = Surface(sidebar, self, SIDE, scroll=True)
        self.nav.pack(fill="both", expand=True)
        self.nav.bind("<Configure>",lambda _: self.draw_nav())

        main = tk.Frame(root, bg=BG)
        main.pack(fill="both", expand=True, padx=(30,19))
        self.head = Surface(main, self, height=153)
        self.head.pack(fill="x", padx=(0,12))
        self.search = tk.Entry(self.head, textvariable=self.query, font=self.face(14), relief="flat",
                               borderwidth=0, highlightthickness=0, bg=PANEL, fg=WHITE,
                               insertbackground=WHITE, selectbackground=LILAC, selectforeground=WHITE)
        self.hint = tk.Label(self.head, bg=PANEL, fg=FAINT, font=self.face(13), cursor="xterm",
                             bd=0, padx=0, pady=0, anchor="w")
        self.hint.bind("<Button-1>", self.focus_search)
        self.search.bind("<FocusIn>", lambda _: self.draw_header())
        self.search.bind("<FocusOut>", lambda _: self.draw_header())
        self.search.bind("<Button-1>", self._search_click)
        self.menu = tk.Menu(root, tearoff=False, bd=1, activeborderwidth=2, relief="flat",
                            font=self.face(13), bg=PANEL, fg=WHITE,
                            activeforeground=ACCENT, activebackground=LILAC)
        self.body = Surface(main, self, scroll=True)
        bar = ttk.Scrollbar(main, orient="vertical", command=self.body.yview, style="Dark.Vertical.TScrollbar")
        bar.pack(side="right", fill="y", padx=(4,0))
        self.body.configure(yscrollcommand=bar.set)
        self.body.pack(fill="both", expand=True)
        self.drawer = Surface(root, self, "#191a22", scroll=True)
        self.toast_label = tk.Label(root, bg="#393644", fg=WHITE, font=self.face(13, True), padx=17, pady=11)
        self.head.bind("<Configure>", self.schedule)
        self.body.bind("<Configure>", self.schedule)
        self.drawer.bind("<Configure>", lambda _: self.draw_detail())
        self.query.trace_add("write", lambda *_: self.render(top=True))
        root.bind("<Control-k>", self.focus_search)
        root.bind("<Control-c>", self.copy_detail)
        root.bind("<Escape>", self.escape)
        root.bind("<F5>", lambda _: self.reload(True))
        self.reindex()
        self.reload(False)

    def face(self, size, bold=False, mono=False):
        key = size, bold, mono
        if key not in self.fonts:
            self.fonts[key] = font.Font(root=self.root, family=self.mono if mono else self.sans,
                                        size=-size, weight="bold" if bold else "normal")
        return self.fonts[key]

    def schedule(self, _):
        if self.resize_job:
            self.root.after_cancel(self.resize_job)
        self.resize_job = self.root.after(28, self.render)

    def reindex(self):
        self.providers = [p for p in self.snapshot["Providers"] if p["Models"]]
        self.entries = [Entry(p,m,i) for p in self.providers for i,m in enumerate(p["Models"])]
        if self.section.startswith("p:") and not any("p:"+p["Id"] == self.section for p in self.providers):
            self.section = "models"
        if self.detail:
            item = next((m for m in self.entries if m.key == self.detail.key), None)
            if item:
                self.detail = item
            else:
                self.close_detail()

    def reload(self, refresh):
        if self.busy:
            return
        self.busy = True
        self.render()
        out = self.results

        def worker():
            try:
                out.put(catalog.load(refresh=refresh))
            except Exception:
                out.put(None)

        # The worker must be able to revoke the session after the window closes.
        threading.Thread(target=worker, daemon=False).start()
        self.root.after(80, self.poll, refresh)

    def poll(self, refresh):
        try:
            result = self.results.get_nowait()
        except queue.Empty:
            self.root.after(80, self.poll, refresh)
            return
        self.busy = False
        if result is None:
            self.snapshot.update(Live=False, Warning="Не удалось обновить каталог. Проверьте подключение к T3 Code.")
        else:
            self.snapshot = result
            if refresh and result["Live"] and not result.get("Warning"):
                self.toast("Каталог обновлён")
        self.reindex()
        self.render()

    def open_t3(self):
        try:
            catalog.open_t3()
        except (RuntimeError, OSError):
            self.toast("Не удалось открыть T3 Code. Проверьте установку приложения.")
            return
        if not self.snapshot["Live"]:
            self.toast("Открываем T3 Code…")
            self.root.after(3500, lambda: self.reload(False) if not self.snapshot["Live"] else None)

    def toast(self, text):
        if self.timer:
            self.root.after_cancel(self.timer)
        self.toast_label.configure(text=text, wraplength=max(400, self.root.winfo_width()-60))
        self.toast_label.place(relx=.5, rely=1, y=-20, anchor="s")
        self.toast_label.lift()
        self.timer = self.root.after(2300, self.toast_label.place_forget)

    def copy(self, item):
        try:
            self.root.clipboard_clear()
            self.root.clipboard_append(item.model["Id"])
            self.toast("ID скопирован  ·  " + item.model["Id"])
        except tk.TclError:
            self.toast("Буфер обмена недоступен. Повторите попытку.")

    def copy_detail(self, _):
        if self.detail:
            self.copy(self.detail)
            return "break"

    def save(self):
        try:
            prefs = {"table": self.table, "sort": self.sort, "stars": sorted(self.stars)}
            if catalog.save_preferences(prefs) is False:
                self.toast("Не удалось сохранить настройки")
        except OSError:
            self.toast("Не удалось сохранить настройки")

    def favorite(self, item):
        self.stars.symmetric_difference_update({item.key})
        self.save()
        self.render()

    def navigate(self, key):
        self.section = key
        self.query.set("")

    def set_view(self, table):
        self.table = table
        self.save()
        self.render(top=True)

    def set_sort(self, index):
        self.sort = index
        self.save()
        self.render(top=True)

    def show_menu(self, x):
        self.menu.delete(0, "end")
        for i, label in enumerate(SORTS):
            self.menu.add_command(label=("✓   " if self.sort == i else "     ") + label,
                                  command=partial(self.set_sort,i))
        try:
            self.menu.tk_popup(self.head.winfo_rootx()+x, self.head.winfo_rooty()+140)
        finally:
            self.menu.grab_release()

    def _search_click(self, _):
        if self.detail:
            self.close_detail()

    def focus_search(self, _=None):
        self.close_detail()
        self.search.focus_set()
        self.search.select_range(0, "end")
        return "break"

    def clear(self):
        self.query.set("")
        self.focus_search()

    def escape(self, _=None):
        if self.detail:
            self.close_detail()
        elif self.query.get():
            self.clear()
        return "break"

    def render(self, top=False):
        self.visible = select(self.entries, self.section, self.stars, self.query.get(), self.sort)
        self.draw_nav()
        self.draw_footer()
        self.draw_header()
        self.draw_body()
        if top:
            self.body.yview_moveto(0)
        if self.detail:
            self.draw_detail()

    def draw_nav(self):
        c = self.nav
        c.reset()
        c.text(25,20,"БИБЛИОТЕКА",11,FAINT,True)

        def choice(key, name, num, icon, y):
            selected = key == self.section
            fg = ACCENT if selected else "#d7d7e2"
            c.action((13,y,212,y+40),partial(self.navigate,key),LILAC if selected else SIDE,
                     hover="#3d3453" if selected else "#24252e")
            c.icon(icon,36,y+20,ACCENT if selected else MUTED)
            c.text(57,y+20,name,13,fg,selected,limit=115)
            c.text(199,y+20,str(num),12,ACCENT if selected else FAINT,anchor="e")

        totals = (len(self.entries),sum(e.ready for e in self.entries),sum(e.key in self.stars for e in self.entries))
        y = 37
        for key, n in zip(LIBRARY, totals):
            choice(key,LIBRARY[key],n,key,y)
            y += 44
        c.create_line(23,y+16,201,y+16,fill=EDGE)
        c.text(25,y+46,"ПРОВАЙДЕРЫ",11,FAINT,True)
        y += 64
        for p in sorted(self.providers,key=lambda p: p["Status"]!="ready"):
            choice("p:"+p["Id"],p["Name"],len(p["Models"]),p["Driver"].casefold(),y)
            y += 44
        if not self.providers:
            c.text(25,y+17,"Нет моделей",13,FAINT)
        c.region(y+28)

    def draw_footer(self):
        c = self.footer
        c.reset()
        c.create_line(21,3,204,3,fill=EDGE)
        live = self.snapshot["Live"]
        c.dot(28,29,ACCENT if self.busy else GREEN if live else GOLD,4)
        c.text(42,29,"Синхронизация…" if self.busy else "T3 Code на связи" if live else "Автономный режим",13,WHITE,True)
        try:
            dt = datetime.fromisoformat(self.snapshot["UpdatedUtc"].replace("Z","+00:00")).astimezone()
            stamp = dt.strftime("%H:%M" if dt.date()==datetime.now().date() else "%d.%m %H:%M")
            label = ("Обновлено " if live else "Снимок ") + stamp
        except (ValueError, KeyError, AttributeError):
            label = "Читаем каталог" if self.busy else "Нет сохранённых данных"
        c.text(42,48,label,12,FAINT)
        c.action((17,67,207,107),self.open_t3,border=EDGE)
        c.text(100,87,"Открыть T3 Code",13,WHITE,True,anchor="center")
        c.icon("open",177,87,WHITE,16)

    def draw_header(self):
        c = self.head
        c.reset()
        w = max(c.winfo_width(),450)
        provider = next((p for p in self.providers if "p:"+p["Id"]==self.section),None)
        title = provider["Name"] if provider else LIBRARY.get(self.section)
        c.text(0,38,"Каталог моделей" if self.section=="models" else title,26,WHITE,True,limit=w-164)
        n = len(self.visible)
        pieces = [count(n,"модель","модели","моделей")]
        if self.query.get().strip():
            pieces[0] = f"Найдено {n} из {len(self.entries)}"
        if self.section != "ready":
            pieces.append(f"Доступно {sum(e.ready for e in self.visible)}")
        if provider and provider.get("Version"):
            pieces.append("v" + provider["Version"])
        elif not provider and n:
            pieces.append(count(len({e.provider["Id"] for e in self.visible}),"провайдер","провайдера","провайдеров"))
        c.text(1,69,"    ·    ".join(pieces),13,MUTED,limit=w-150)

        if self.busy:
            c.box((w-146,32,w-1,73),"#8e80b7")
        else:
            c.action((w-131,32,w-1,73),partial(self.reload,True),ACCENT,hover="#d5c6ff")
        c.icon("refresh",w-(125 if self.busy else 105),52,"#201539",17)
        c.text(w-(109 if self.busy else 89),52,"Обновление…" if self.busy else "Обновить",13,"#201539",True)

        sort_left = w - (303 if w>720 else 141)
        end = sort_left-12
        c.action((1,94,end,135),self.focus_search,PANEL,
                 ACCENT if self.root.focus_get()==self.search else EDGE,hover=PANEL)
        c.icon("search",21,114)
        self.search.place(x=39,y=101,width=end-98,height=27)
        if self.query.get():
            self.hint.place_forget()
            c.action((end-36,99,end-5,130),self.clear)
            c.icon("x",end-20,114)
        else:
            if self.root.focus_get()!=self.search:
                self.hint.configure(text="Поиск по названию, ID или провайдеру" if end>=393 else "Поиск моделей")
                self.hint.place(x=39,y=101,width=end-99,height=27)
                self.hint.lift()
            else:
                self.hint.place_forget()
            c.box((end-54,104,end-10,125),"#272831",EDGE,5)
            c.text(end-32,114,"Ctrl K",11,MUTED,anchor="center")
        c.action((sort_left,94,w-93,135),partial(self.show_menu,sort_left),border=EDGE)
        c.icon("sort",sort_left+22,114,WHITE,16)
        if w>720:
            c.text(sort_left+40,114,SORTS[self.sort],13,WHITE,limit=146)
            c.create_line(w-117,112,w-112,117,w-107,112,fill=MUTED,width=1.5)
        c.box((w-81,94,w-1,135),PANEL,EDGE)
        for i, symbol in enumerate(("grid","list")):
            x = w-59+i*36
            c.action((x-18,98,x+17,131),partial(self.set_view,bool(i)),LILAC if i==self.table else PANEL)
            c.icon(symbol,x,114,ACCENT if i==self.table else MUTED,17)
        y = 153
        if self.snapshot.get("Warning"):
            text = c.text(13,y+9,self.snapshot["Warning"],13,"#f4cd93",anchor="nw",width=w-26)
            bottom = c.bbox(text)[3]+10
            c.tag_lower(c.box((1,y,w-1,bottom),"#31291f"))
            y = bottom+14
        if self.table and self.visible:
            for x, name in zip(self.column_positions(w),("Модель","Провайдер","Рассуждение","Статус")):
                if x:
                    c.text(x,y+9,name,12,MUTED,True)
            y += 29
        if int(c["height"]) != y:
            c.configure(height=y)

    @staticmethod
    def column_positions(w):
        status = w-208
        levels = status-150 if w>=785 else None
        return 17, int((levels or status)*.64), levels, status

    def draw_body(self):
        c = self.body
        c.reset()
        w = max(c.winfo_width(),450)
        self.columns = 1 if self.table else max(1,min(6,(w+12)//276))
        if not self.visible:
            self.empty(c,w)
            c.region(0)
            return
        stride = 72 if self.table else 174
        for i, item in enumerate(self.visible):
            row, col = divmod(i,self.columns)
            y = row*stride+1
            if self.table:
                self.row(c,item,w,y)
            else:
                x = col*(w+12)//self.columns+1
                right = (col+1)*(w+12)//self.columns-13
                self.tile(c,item,x,right,y)
        c.region(math.ceil(len(self.visible)/self.columns)*stride+12)

    def actions(self,c,item,sx,sy,cx,cy):
        active = item.key in self.stars
        c.action((sx-15,sy-15,sx+15,sy+15),partial(self.favorite,item))
        c.icon("star",sx,sy,GOLD if active else MUTED,17,active)
        c.action((cx-15,cy-15,cx+15,cy+15),partial(self.copy,item))
        c.icon("copy",cx,cy,MUTED,16)

    def tile(self,c,item,x,r,y):
        c.action((x,y,r,y+160),partial(self.show_detail,item),border=EDGE,hover="#24242f")
        c.badge(item,x+31,y+29,28)
        c.text(x+54,y+29,item.provider["Name"],13,"#c9cad7",limit=r-x-104)
        c.text(x+17,y+65,item.model["Name"],17,WHITE,True,limit=r-x-34)
        c.text(x+17,y+90,item.model["Id"],12,MUTED,mono=True,limit=r-x-66)
        c.status(item,x+17,y+134)
        c.levels(item,r-17,y+134)
        self.actions(c,item,r-27,y+28,r-27,y+90)

    def row(self,c,item,w,y):
        _, provider, levels, status = self.column_positions(w)
        c.action((1,y,w-1,y+65),partial(self.show_detail,item),border=EDGE,hover="#24242f")
        c.badge(item,34,y+33,35)
        c.text(64,y+22,item.model["Name"],14,WHITE,True,limit=provider-75)
        c.text(64,y+44,item.model["Id"],12,MUTED,limit=provider-75,mono=True)
        c.text(provider,y+33,item.provider["Name"],13,limit=(levels or status)-provider-10)
        if levels:
            c.levels(item,status-35,y+33)
        c.status(item,status,y+33)
        self.actions(c,item,w-27,y+33,w-62,y+33)

    def empty(self,c,w):
        x, y = w//2,max(60,c.winfo_height()//2-60)
        button, callback = "Все модели", partial(self.navigate,"models")
        symbol = "models"
        if self.query.get().strip():
            title, note = "Ничего не найдено", "Попробуйте другое название, ID или имя провайдера."
            button, callback, symbol = "Сбросить поиск", self.clear, "search"
        elif not self.entries:
            if self.busy:
                c.text(x,y+24,"Загружаем каталог…",17,WHITE,True,anchor="center")
                return
            title, note = "Каталог пуст", "Откройте T3 Code и проверьте настройки провайдеров."
            button, callback = "Открыть T3 Code", self.open_t3
        elif self.section=="star":
            title, note = "В избранном пока пусто", "Нажмите звезду рядом с моделью, чтобы сохранить её здесь."
            symbol = "star"
        else:
            title, note = "Нет доступных моделей", "Проверьте вход в настройках провайдеров T3 Code."
        c.icon(symbol,x,y-24,ACCENT,33)
        c.text(x,y+19,title,18,WHITE,True,anchor="center")
        c.text(x,y+52,note,13,MUTED,anchor="center",width=w-40,justify="center")
        c.action((x-91,y+85,x+91,y+126),callback,border=EDGE)
        c.text(x,y+105,button,13,anchor="center")

    def show_detail(self,item):
        self.detail = item
        self.drawer.place(relx=1,y=0,width=404,relheight=1,anchor="ne")
        # Use the widget stacking order instead of changing canvas item order.
        tk.Misc.lift(self.drawer)
        self.drawer.focus_set()
        self.draw_detail()
        self.drawer.yview_moveto(0)

    def close_detail(self):
        if self.detail:
            self.detail = None
            self.drawer.place_forget()
            self.body.focus_set()

    def draw_detail(self):
        item = self.detail
        if not item:
            return
        c = self.drawer
        c.reset()
        c.text(26,38,"Сведения о модели",13,MUTED,True)
        c.action((345,21,379,55),self.close_detail,border=EDGE)
        c.icon("x",362,38,WHITE)
        c.badge(item,50,100,46)
        c.status(item,263,100)

        def wrapped(y,value,size,color,bold=False,mono=False):
            label = c.text(27,y,value,size,color,bold,anchor="nw",mono=mono,width=344)
            return c.bbox(label)[3]

        y = wrapped(140,item.model["Name"],22,WHITE,True)+30
        c.text(27,y,"ID модели",13,MUTED,True)
        label = c.text(39,y+30,item.model["Id"],14,WHITE,mono=True,anchor="nw",width=289)
        end = c.bbox(label)[3]+14
        c.tag_lower(c.box((26,y+16,377,end),BG))
        c.action((336,y+23,369,y+55),partial(self.copy,item),BG)
        c.icon("copy",352,y+39)
        c.text(27,end+32,"Провайдер",13,MUTED,True)
        version = item.provider.get("Version")
        name = item.provider["Name"] + ("   ·   v" + version if version else "")
        y = wrapped(end+49,name,15,WHITE,True)
        y = wrapped(y+6,item.provider["Id"],13,MUTED,mono=True)+36
        c.text(27,y,"Уровни рассуждения",13,MUTED,True)
        x, y = 27,y+18
        for level in item.model["Reasoning"]:
            if x+min(350,self.face(13,True).measure(level)+23)>378:
                x,y = 27,y+37
            size = min(350,self.face(13,True).measure(level)+23)
            c.box((x,y,x+size,y+29),LILAC,radius=6)
            c.text(x+11,y+14,level,13,ACCENT,True,limit=328)
            x += size+7
        if not item.model["Reasoning"]:
            c.text(x,y+14,"Провайдер не указал уровни",13,MUTED)
        y += 46
        if not self.snapshot["Live"]:
            y = wrapped(y,"Статус из сохранённого каталога. Откройте T3 Code и обновите список.",13,MUTED)
        elif not item.ready:
            y = wrapped(y,"Проверьте подключение и вход в аккаунт провайдера в настройках T3 Code.",13,MUTED)
        y += 20
        starred = item.key in self.stars
        c.action((26,y,377,y+43),partial(self.favorite,item),"#23242f","#3e3e4b")
        c.icon("star",89,y+21,GOLD if starred else WHITE,17,starred)
        c.text(111,y+21,"Убрать из избранного" if starred else "Добавить в избранное",13,WHITE,True)
        c.action((26,y+54,377,y+97),partial(self.copy,item),ACCENT,hover="#d5c6ff")
        c.icon("copy",127,y+76,"#201539",17)
        c.text(147,y+76,"Копировать ID",13,"#201539",True)
        height = max(c.winfo_height(),y+130)
        c.create_line(0,0,0,height,fill="#3d3f4a",width=2)
        c.region(height)


if __name__ == "__main__":
    root = tk.Tk(className="T3CodeModels")
    App(root)
    root.mainloop()
