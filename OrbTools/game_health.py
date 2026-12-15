"""Local summary only. The game loop never calls this module."""
from contextlib import contextmanager
import os
from pathlib import Path
import re
import tempfile
import threading
import time

# Only unequivocal process failures. An ordinary nonzero game exit, a
# cancelled invitation or a lost connection never rolls the kit back.
CRASHES = {0xC0000005, 0xC000001D, 0xC000007B, 0xC0000135, 0xC0000139,
           0xC0000142, 0xC0000374, 0xC0000409, 0xC00000FD}
DIPS = re.compile(rb"short dips L=(\d{1,9}) R=(\d{1,9}); local dips L=(\d{1,9}) R=(\d{1,9})")
SKIPPED = re.compile(rb"no shader (\d{1,12}), no pipeline (\d{1,12}), no target (\d{1,12})")
TITLE = "WitchWare · Orbitals · Диагностика"
REPORT = "last-session.txt"


def enable_timing(game):
    """The runtime stores timestamps and publication flags only. Never replace an unrelated file."""
    import maintenance as m
    try:
        path=m._local(game/"input-polls.csv")
        if path.exists():
            if not path.is_file() or path.stat().st_nlink!=1:
                return False
            with path.open("rb") as f:
                if f.readline(64).strip()!=b"ms,slot,published":
                    return False
        os.environ["SWR_INPUT_TIMING"]="1"
        return True
    except (OSError,ValueError):
        return False


def poll_report(frames, present_us=None):
    """Tail only. Slot zero is the mandatory 60 Hz update, not proof of high-rate input."""
    import math
    try:
        path=frames.with_name("input-polls.csv")
        if not path.is_file() or path.resolve()!=path.absolute() or not frames.is_file():
            return []
        if abs(path.stat().st_mtime-frames.stat().st_mtime)>3:
            return []
        with path.open("rb") as f:
            if f.readline(64).strip()!=b"ms,slot,published":
                return []
            size=os.fstat(f.fileno()).st_size
            if size>1048576:
                f.seek(size-1048576)
                f.readline(128)
            rows=f.read(1048576).splitlines()
        samples=[]
        for row in rows:
            if not re.fullmatch(rb"[0-9]{1,14}\.[0-9]{3},[0-7],[01]",row):return []
            t,slot,_=row.split(b",")
            ms=float(t)
            if samples and ms<samples[-1][0]:return []
            samples.append((ms,int(slot)))
        if not samples:return []
        # input-polls.csv and frames.csv share the same swr_run_ns clock.
        # Ignore startup and shutdown outside the last minute of recorded frames.
        end=present_us[-1]/1000 if present_us else samples[-1][0]
        start=max(end-60000,present_us[0]/1000 if present_us else 0)
        tail=[(t,slot) for t,slot in samples if start<=t<=end]
        if len(tail)<60 or tail[-1][0]-tail[0][0]<1000:return []
        if not any(slot for ms,slot in tail):
            return ["Ввод · дополнительных опросов не было. Повторите тест в активном окне с геймпадом."]
        # Zero-only periods lack evidence of high-rate input (background,
        # scripts, settings or a missed slot). Keep them separate and visible.
        intervals=[]
        pauses=[]
        for (t,a),(u,b) in zip(tail,tail[1:]):
            if not (a or b):continue
            us,ue=round(t*1000),round(u*1000)
            intervals.append(ue-us)
            if ue-us>=17000:
                pauses.append((us,ue))
        d=sorted(v/1000 for v in intervals)
        active=sum(intervals)/1000
        if len(d)<60 or active<1000:
            return ["Ускоренный опрос был активен меньше секунды. Повторите замер в игре."]
        p50=d[math.ceil(len(d)*.50)-1]
        p95=d[math.ceil(len(d)*.95)-1]
        gaps=[f"Максимальный интервал · {d[-1]:.2f} мс · пауз от 17 мс — {len(pauses)}".replace(".",",")]
        if pauses and present_us:
            from bisect import bisect_right
            # Half-open intervals. Count a poll gap once even if two slow frames overlap.
            i=max(0,bisect_right(present_us,pauses[0][0])-1)
            overlap=0
            for us,ue in pauses:
                while i+1<len(present_us) and present_us[i]<ue:
                    if present_us[i+1]>us and present_us[i+1]-present_us[i]>=50000:
                        overlap+=1
                        break
                    i+=1
            gaps.append(f"Паузы опроса на кадрах от 50 мс · {overlap} из {len(pauses)}")
        return [f"Ускоренный опрос ввода · {active/1000:.1f} из {(tail[-1][0]-tail[0][0])/1000:.1f} с".replace(".",","),
                f"Интервалы при ускоренном опросе · медиана {p50:.2f} мс, 95-й процентиль {p95:.2f} мс".replace(".",","),
                *gaps, "Периоды только с базовым опросом исключены.",
                "Показан интервал между опросами. Задержку от нажатия до экрана он не измеряет."]
    except (OSError,ValueError,OverflowError):
        return []


def stamp(file):
    try:
        s = file.stat()
        return s.st_ino, s.st_size, s.st_mtime_ns
    except OSError:
        return None


class Health:
    def __init__(self, root, profile, emit):
        import maintenance as m
        self.root, self.emit = root, emit
        self.frames = m._local(root/m.GAME/"frames.csv")
        self.log = m._local(root/m.GAME/"Orbitals.log")
        self.profile = "1080p" if profile == "light" else "Мощный ПК"
        self.initial = self.last = stamp(self.frames)
        self.oldlog = stamp(self.log)
        self.started = self.active = time.monotonic()
        self.captured = self.seen = False
        self.peak = 0
        self.failure = None
        self.record = None

    def summary(self, label):
        # Never copy a log line. Only allowlisted numbers may leave this process.
        lines = [TITLE, label, "Профиль · "+self.profile,
                 "С начала запуска · %d с" % max(0, time.monotonic()-self.started)]
        if self.failure is not None:
            lines.append("Код завершения · %08X" % self.failure)
        if self.peak:
            lines.append("Самая долгая пауза в записи кадров · %d с" % self.peak)
        if stamp(self.log) != self.oldlog:
            try:
                with self.log.open("rb") as f:
                    f.seek(max(0, os.fstat(f.fileno()).st_size-384*1024))
                    tail = f.read(384*1024)
                dips = DIPS.findall(tail)
                if dips:
                    left, right, ll, rr = map(int, dips[-1])
                    lines += [f"Краткие затемнения · слева {left}, справа {right}",
                              f"Локальные затемнения · слева {ll}, справа {rr}",
                              "Переходы между сценами тоже могут вызвать затемнения."]
                missed = SKIPPED.findall(tail)
                if missed:
                    sh, pi, rt = map(int, missed[-1])
                    lines += [f"Пропуски отрисовки · шейдер {sh}, конвейер {pi}, цель {rt}"]
            except OSError:
                pass
        return self.save("\n".join(lines)+"\n")

    def save(self, data):
        import maintenance as m
        folder = m._local(self.root/m.COMPONENTS/"Diagnostics")
        folder.mkdir(exist_ok=True, parents=True)
        dst = m._local(folder/REPORT)
        if dst.exists():
            with dst.open("rb") as f:
                if not f.read(150).startswith(TITLE.encode("utf8")):
                    return False
        with tempfile.TemporaryDirectory(dir=folder,prefix=".health-") as tmp:
            part = Path(tmp)/"report.tmp"
            part.write_text(data,encoding="utf-8")
            os.replace(part, dst)
            return True

    def poll(self):
        now = time.monotonic()
        current = stamp(self.frames)
        if self.record:self.record.tick(current,stamp(self.log))
        if current != self.last:
            self.active, self.last = now, current
            if current and current[1]>128:
                self.seen = True
        if self.seen and not self.captured and current and now-self.active>=45:
            self.peak = int(now-self.active)
            self.captured = True
            if self.summary("Данные о кадрах не обновлялись. Возможна долгая загрузка или пауза."):
                self.emit("Кадры не записывались 45 с. Сохранил диагностику. Игра продолжает работать.")

    def watch(self, stop):
        while not stop.wait(3):
            try:
                self.poll()
            except (ValueError,OSError,RuntimeError):
                return

    def finish(self, code, startup_error=False):
        import maintenance as m
        if code is None:
            return
        self.poll()
        code &= 0xffffffff
        crashed = code in CRASHES or startup_error
        failure = crashed and not self.seen and time.monotonic()-self.started < 45
        if crashed or self.captured:
            if crashed:
                self.failure = code
            try:
                saved = self.summary("Аварийный выход до первых кадров." if failure else
                             "Игра завершилась с ошибкой." if crashed else
                             "Сеанс завершён. Была пауза в записи кадров.")
                if saved:
                    self.emit("Диагностика сохранена на ПК. Её можно открыть в разделе «Сервис».")
            except (OSError,ValueError,RuntimeError):
                self.emit("Не удалось записать диагностику. Проверьте свободное место и доступ к папке.")
        if failure or self.seen or code == 0:
            if m.finish_launch(self.root, early_failure=failure, emit=self.emit):
                self.emit("@kit-reverted")


@contextmanager
def observe(launch, root, profile, emit, record=None):
    # This bridge serves exactly one session. Hook the actual process lifetime
    # rather than treating a failed network handshake as a failed game update.
    original = launch._game_process

    @contextmanager
    def monitored(command, exe, env):
        try:
            watcher = Health(root,profile,emit)
            if record:
                record.attach(watcher)
                watcher.record=record
        except (OSError, ValueError, RuntimeError):
            watcher = None
        proc = worker = None
        stop = threading.Event()
        launch_error = None
        try:
            with original(command,exe,env) as proc:
                if watcher:
                    worker = threading.Thread(target=watcher.watch, args=(stop,), daemon=True, name="FPS journal")
                    try:
                        worker.start()
                    except RuntimeError:
                        worker = None
                yield proc
        except OSError as exc:
            if proc is None and getattr(exc,"winerror",None) in (193,216):
                launch_error = exc.winerror
            raise
        finally:
            stop.set()
            if worker:
                worker.join(timeout=3)
            if watcher and not (worker and worker.is_alive()):
                try:
                    watcher.finish(proc.returncode if proc is not None else launch_error, proc is None)
                except (ValueError,OSError,RuntimeError):
                    emit("Не удалось завершить диагностику. Проверьте файлы в меню «Сервис».")
    launch._game_process = monitored
    try:
        yield
    finally:
        launch._game_process = original
