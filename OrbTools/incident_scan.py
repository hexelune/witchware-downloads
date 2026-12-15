"""Incremental, read-only analysis of a single run. No files, clocks or workers."""
from collections import deque
import re


_INT_MAX = 2**31 - 1
_MS = re.compile(r"[0-9]{1,10}(?:\.[0-9]{1,18})?")
_FRAME = re.compile(r"[0-9]{1,10}")
_VK = r"^(?:\[\s*[0-9.]+\]\s+)?\[vk\] "
_FLICKER = re.compile(
    _VK + r"flicker: (half|local) ([LR]) t=([0-9]{1,7}(?:\.[0-9]{1,6})?) "
    r"frame=([0-9]{1,10}) duration=([123]) (?:[^\r\n]{0,180} )?regions=([0-9]{1,2})(?=\s|$)"
)
_WINDOW = re.compile(
    _VK + r"present: (window minimized, presents dropped from here|presenting again) "
    r"at present ([0-9]{1,10})\s*$"
)


class Detector:
    """Consumes complete lines, including overlapping tails. Times are stream-relative."""

    def __init__(self, emit):
        self._emit = emit
        self._closed = False
        self._columns = (0, 3, 1)  # ms, n, interval in the runtime's headerless tail
        self._n = self._us = 0
        self._hidden = False
        self._changes = deque(maxlen=32)
        self._last_change = 0
        self._last_hitch, self._grade = -5_000_000, 0
        self._last_low = -30_000_000
        self._last_dip = {}
        self._reset(0)

    def _report(self, kind, **numbers):
        try:
            self._emit(kind, numbers)
        except Exception:
            pass  # An optional diagnostic failure must not stop the game's supervisor.

    def _reset(self, us):
        self._start = us
        self._count = self._peak = self._limited = self._near30 = 0

    def frames(self, lines):
        if self._closed:
            return
        for line in lines:
            if not isinstance(line, str) or len(line) > 512:
                continue
            row = line.strip().lstrip("\ufeff").split(",")
            if "ms" in row and "n" in row:
                self._columns = (row.index("ms"), row.index("n"),
                                 row.index("interval") if "interval" in row else None)
                continue
            t, n, iv = self._columns
            if (max(t, n) >= len(row) or not _MS.fullmatch(row[t]) or not _FRAME.fullmatch(row[n])
                    or (iv is not None and (iv >= len(row) or not _FRAME.fullmatch(row[iv])))):
                continue
            frame = int(row[n])
            if not self._n < frame <= _INT_MAX:
                continue
            us = round(float(row[t]) * 1000)
            if self._us <= us <= _INT_MAX * 1000:
                self._sample(frame, us, iv is not None and row[iv] == "2")

    def _sample(self, frame, us, limited):
        prev, delta = self._n, us - self._us
        skip = self._us < 5_000_000 or frame != prev + 1
        self._n, self._us = frame, us
        while self._changes and self._changes[0][0] <= frame:
            _, self._hidden = self._changes.popleft()
            skip = True
        # A hole in the CSV is not a long frame. Don't time startup or a window restore.
        if skip or self._hidden:
            self._reset(us)
            return
        if delta >= 100_000:
            grade = 2 if delta >= 1_000_000 else 1 if delta >= 250_000 else 0
            if us - self._last_hitch >= 5_000_000 or grade > self._grade:
                self._last_hitch, self._grade = us, grade
                self._report("hitch", frame=frame, at_ms=round(us / 1000), duration_ms=round(delta / 1000))

        self._count += 1
        self._peak = max(self._peak, delta)
        self._limited += limited
        self._near30 += 30_000 <= delta <= 37_000
        span = us - self._start
        if span < 2_000_000:
            return
        count = self._count
        fps = round(count * 10_000_000 / span)
        # The menu uses two vblanks per frame. Older captures may lack interval.
        threshold = 25 if self._limited * 2 >= count else 50
        capped = 290 <= fps <= 310 and self._near30 * 5 >= count * 4
        # A single freeze has its own event. Only label sustained pressure if
        # the remaining intervals are slow too. Report the full window's FPS.
        if (us - self._last_low >= 30_000_000 and not capped and fps < threshold * 10
                and (count - 1) * 1_000_000 < threshold * (span - self._peak)):
            self._last_low = us
            self._report("low_fps", frame=frame, at_ms=round(us / 1000), window_ms=round(span / 1000),
                         fps_x10=fps, worst_ms=round(self._peak / 1000))
        self._reset(us)

    def graphics(self, lines):
        if self._closed:
            return
        for line in lines:
            if not isinstance(line, str) or len(line) > 512 or "[vk]" not in line:
                continue
            if " at present " in line and (match := _WINDOW.match(line)):
                frame = int(match[2])
                if self._last_change < frame <= _INT_MAX:
                    self._changes.append((frame, match[1].startswith("window")))
                    self._last_change = frame
                continue
            # Cumulative "checked" totals and nearly black frames aren't events.
            if "flicker:" not in line or not (match := _FLICKER.match(line)):
                continue
            kind = "flicker_" + match[1]
            side = 1 if match[2] == "L" else 2
            at_ms = round(float(match[3]) * 1000)
            frame, duration, regions = map(int, match.groups()[3:])
            if not 0 < frame <= _INT_MAX or at_ms > _INT_MAX or not int(match[1] == "local") <= regions <= 96:
                continue
            last_frame, last_ms = self._last_dip.get((kind, side), (0, -10_000))
            cooldown = 10_000 if match[1] == "local" else 5_000
            if frame <= last_frame or at_ms - last_ms < cooldown:
                continue
            self._last_dip[kind, side] = frame, at_ms
            self._report(kind, frame=frame, at_ms=at_ms, side=side, frames=duration, regions=regions)

    def finish(self):
        # All incidents are emitted immediately. Never extrapolate a partial window.
        self._closed = True
