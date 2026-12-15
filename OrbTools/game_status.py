"""Per-launch chapter tracking. Only small integer keys reach the GUI or peer."""
from contextlib import contextmanager
import os
from pathlib import Path
import re
import threading

import chapters


def _stamp(path):
    try:
        info = path.stat()
        return info.st_ino, info.st_size, info.st_mtime_ns
    except OSError:
        return None


class ChapterTracker:
    def __init__(self, root, role, emit):
        self.role, self.emit = role, emit
        self.value = 0
        if role == "join":
            return  # The guest's own save belongs to a different playthrough.
        self.log = Path(root) / "Orbitals.log"
        self.save = Path(root) / "Orbitals_data/save/user/AutoSave"
        self.log_stamp = _stamp(self.log)
        self.more = False
        self.save_stamp = _stamp(self.save)
        self.offset = 0
        self.tail = b""
        self._menu()

    def _menu(self):
        self.playing = False
        self.in_intro = False
        self.load = self.intro = None
        self.checkpoint = 0

    def current(self):
        return self.value

    def _set(self, chapter):
        if chapter != self.value:
            self.value = chapter
            if self.emit:
                self.emit(f"@chapter {chapter}")

    def received(self, chapter):
        if self.role == "join":
            self._set(chapter if type(chapter) is int and chapter in chapters.TITLES else 0)

    def _event(self, line):
        cam = re.search(rb"\[cam\] present \d+: path ([1-4]) ", line)
        if cam:
            if cam[1] in (b"3", b"4"):
                self.playing = True
            elif self.playing:
                self._menu()
            return
        if self.role == "offline":
            if b"romfs: /Orbitals/Content/Movies/Cutscenes/bk2/BK2_Orbitals_S01_Animatics.bk2" in line:
                self.playing, self.in_intro, self.checkpoint = True, True, 0
            return
        if b"LAN: " not in line:
            return
        event = line.split(b"LAN: ", 1)[1]
        if event.startswith((b"host returned to menu", b"session ended by host", b"peer disconnected")):
            self._menu()
            return
        # A load number is a sequence number, never a chapter index.
        load = re.match(rb"load (\d+) peer \d+ loading ", event)
        if load and self.load != load[1]:
            self._menu()
            self.load = load[1]
        intro = re.match(rb"playback (\d+) story 1 requested", event)
        if intro:
            self.intro = intro[1]
        shown = re.match(rb"playback (\d+) first present submitted", event)
        if shown and shown[1] == self.intro:
            self.playing, self.in_intro, self.checkpoint, self.intro = True, True, 0, None
        if re.match(rb"scene \d+ visible present submitted", event):
            self.playing = True

    def poll(self):
        stamp = _stamp(self.log)
        if self.more or stamp != self.log_stamp:
            if not stamp or not self.log_stamp or stamp[0] != self.log_stamp[0] or stamp[1] < self.offset:
                self.offset, self.tail = 0, b""
                self._menu()
            if stamp:
                try:
                    with self.log.open("rb") as stream:
                        stream.seek(self.offset)
                        # Limit work if a diagnostic log is growing unusually quickly.
                        block = stream.read(256 * 1024)
                except OSError:
                    return
                self.offset += len(block)
                lines = (self.tail + block).split(b"\n")
                self.tail = lines.pop()[-512:]
                for line in lines:
                    if b"[cam]" in line or b"LAN:" in line or b"BK2_Orbitals_S01" in line:
                        self._event(line)
            self.log_stamp = stamp
            self.more = bool(stamp and self.offset < stamp[1])
            if self.more:
                return
        save = _stamp(self.save)
        if save != self.save_stamp:
            # Never reuse the checkpoint that was on disk when the launcher started.
            chapter = chapters.read_chapter(self.save) if save else 0
            if save != _stamp(self.save):
                return
            self.save_stamp = save
            self.checkpoint = chapter if self.playing or self.load is not None else 0
            if self.checkpoint:
                self.in_intro = False
        self._set((1 if self.in_intro else self.checkpoint) if self.playing else 0)

    def watch(self, stop):
        while not stop.wait(.5):
            self.poll()


@contextmanager
def observe(root, role, enabled, emit, env=None):
    """Keep save reads and all Discord I/O off the game and render threads."""
    if not enabled and role != "host":
        yield
        return
    if env is None:
        env = os.environ
    import internet
    tracker = ChapterTracker(root, role, emit if enabled else None)
    stop = threading.Event()
    worker = None
    old = env.get("SWR_TRACE_CAM")
    lifetime = env.get("WITCHWARE_LIFETIME")
    if role != "join":
        env["SWR_TRACE_CAM"] = "1"
        worker = threading.Thread(target=tracker.watch, args=(stop,), daemon=True, name="Chapter")
        worker.start()
    if role != "offline":
        internet.chapter_bridge = tracker
    try:
        # bridge.py launches directly. level.py forwards this private
        # environment to the Python launcher for the isolated session.
        if enabled:
            env["WITCHWARE_LIFETIME"] = "1"
        yield
    finally:
        if enabled:
            if lifetime is None:
                env.pop("WITCHWARE_LIFETIME", None)
            else:
                env["WITCHWARE_LIFETIME"] = lifetime
        if internet.chapter_bridge is tracker:
            internet.chapter_bridge = None
        if worker:
            stop.set()
            worker.join(timeout=1)
            if old is None:
                env.pop("SWR_TRACE_CAM", None)
            else:
                env["SWR_TRACE_CAM"] = old
        tracker._set(0)
