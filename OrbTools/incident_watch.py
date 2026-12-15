"""Per-launch, local-only event log. Never collect pixels, audio, input or network identifiers."""
from contextlib import contextmanager
import os
import queue
import time

import maintenance as m
from incident_network import MAX_LOCAL, Network
from incident_scan import Detector
from incident_store import Store


def enabled(root):
    try:
        return not m._local(root/m.COMPONENTS/"Diagnostics"/"Incidents.off").exists()
    except (OSError,ValueError,RuntimeError):
        return False


class Tail:
    """Observe only files changed since game start. Cap reads and wait for complete lines."""
    def __init__(self,path,initial):
        self.path=path
        self.last=initial
        self.pos=0

    def read(self,stamp):
        if not stamp or stamp==self.last:return ()
        if self.last and (self.last[0]!=stamp[0] or stamp[1]<self.pos):self.pos=0
        with m._local(self.path).open("rb") as f:
            s=os.fstat(f.fileno())
            if s.st_nlink!=1 or s.st_size<self.pos:return ()
            if s.st_size-self.pos>524288:
                f.seek(-524288,os.SEEK_END)
                f.readline(4096)
            else:f.seek(self.pos)
            data=f.read(524288)
            end=data.rfind(b"\n")+1
            self.pos=f.tell()-len(data)+end
        self.last=stamp
        return (line.decode("utf8","replace") for line in data[:end].splitlines() if len(line)<=4096)


def describe(kind,values):
    # Extract bounded integers by fixed key. No source line or arbitrary string is accepted.
    def num(key):
        n=values.get(key)
        if type(n) is not int or not 0<=n<=10**12:raise ValueError(key)
        return n
    if kind=="hitch":
        return f"Долгий кадр  ·  {num('duration_ms')} мс  ·  кадр {num('frame')}"
    if kind=="low_fps":
        rate=f"{num('fps_x10')/10:.1f}".replace(".",",")
        duration=f"{num('window_ms')/1000:.1f}".replace(".",",")
        return (f"Просадка  ·  {rate} FPS за {duration} с"
                f"  ·  макс. {num('worst_ms')} мс  ·  кадр {num('frame')}")
    if kind in ("flicker_half","flicker_local"):
        side={1:"слева",2:"справа"}[num("side")]
        event="Затемнение половины экрана" if kind=="flicker_half" else "Локальное затемнение"
        areas=f"  ·  участков {num('regions')}" if kind=="flicker_local" else ""
        return f"{event} {side}  ·  кадров подряд {num('frames')}{areas}  ·  кадр {num('frame')}"
    if kind=="network_local_drop":
        outgoing,incoming,queue=(num(k) for k in ("outgoing","incoming","queue_overflow"))
        if not 0<max(outgoing,incoming,queue)<=MAX_LOCAL:raise ValueError("counter")
        return (f"На этом ПК отброшено пакетов  ·  к напарнику {outgoing}"
                f"  ·  к игре {incoming}  ·  в очереди WebRTC {queue}")
    if kind in ("network_lost","network_recovered","network_unstable"):
        name={"network_unstable":"Связь нестабильна","network_recovered":"Связь восстановилась",
              "network_lost":"Связь завершена"}[kind]
        if values.get("waiting")==1:name="Напарник перестал отвечать на пробы"
        items=[name]
        for k,title,unit in (("ping_ms","Пинг"," мс"),("jitter_ms","Джиттер"," мс"),("loss_pct","Потери проб","%")):
            if k in values:items.append(title+" "+str(num(k))+unit)
        return "  ·  ".join(items)
    raise ValueError("unknown event")


class Session:
    def __init__(self,root,profile,role,emit):
        self.store=Store(root)
        self.emit=emit
        self.profile="Слабый ПК" if profile=="light" else "Мощный ПК"
        self.mode="Локально" if role=="offline" else "По сети"
        self.pending=queue.Queue(maxsize=64)
        self.network=Network(self.enqueue)
        self.batch=[]
        self.detector=Detector(self.collect)
        self.origin=None
        self.begin=time.monotonic()
        self.chapter=0
        self.saved=self.failed=self.unstable=False

    def status(self,line):
        if line.startswith("@chapter ") and line[9:].isdigit() and len(line)<12:
            self.chapter=int(line[9:])
        self.emit(line)

    def attach(self,health):
        self.origin=health.started
        self.log=Tail(health.log,health.oldlog)
        self.frames=Tail(health.frames,health.initial)

    def enqueue(self,kind,values):
        # Called by LAN/WebRTC. Never touch files on a network thread.
        try:self.pending.put_nowait((time.monotonic(),kind,values))
        except queue.Full:pass

    def drain(self):
        for _ in range(64):
            try:when,kind,values=self.pending.get_nowait()
            except queue.Empty:break
            # A normal BYE also produces 'lost'. Never create a report on a clean exit.
            if kind in ("network_recovered","network_lost") and not self.unstable:continue
            if kind!="network_local_drop":
                self.unstable=kind=="network_unstable"
            self.collect(kind,values,when)

    def collect(self,kind,values,when=None):
        key=values.get("at_ms") if when is None else int((when-(self.origin or self.begin))*1000)
        if type(key) is int:self.batch.append((key,kind,values,when))

    def publish(self):
        if not self.batch:return
        batch,self.batch=self.batch,[]
        if self.failed:return
        lines=[]
        for _,kind,values,when in sorted(batch,key=lambda item:item[0]):
            line=self._format(kind,values,when,not self.saved and not lines)
            if line:lines.append(line)
        if lines:
            written=self.store.append_many(lines)
            if written:self.saved=True
            if written!=len(lines):self.failed=True

    def _format(self,kind,values,when,first):
        try:
            text=describe(kind,values)
            lobby=when is not None and (self.origin is None or when<self.origin)
            ms=values.get("at_ms") if when is None else int((when-(self.begin if lobby else self.origin))*1000)
            if type(ms) is not int or not 0<=ms<10**12:return
            mins,r=divmod(ms,60000)
            prefix="Комната " if lobby else ""
            chapter=f"  ·  Глава {self.chapter}" if 1<=self.chapter<=12 and not lobby else ""
            settings=f"  ·  {self.mode}  ·  {self.profile}" if first else ""
            return f"{prefix}{mins:02d}:{r//1000:02d},{r%1000:03d}  ·  {text}{chapter}{settings}"
        except (ValueError,KeyError,TypeError,OverflowError):
            return

    def tick(self,frames,log):
        if self.failed:return
        try:
            self.drain()
            self.detector.graphics(self.log.read(log))
            self.detector.frames(self.frames.read(frames))
            self.publish()
        except Exception:
            self.failed=True  # An optional diagnostic failure must not affect recovery.

    def finish(self):
        try:
            self.drain()
            self.detector.finish()
            self.publish()
            if self.saved:self.emit("События сеанса сохранены на ПК. Откройте «Сервис» → «Журнал событий».")
            if self.failed:self.emit("Часть событий записать не удалось. Проверьте доступ к папке диагностики и свободное место.")
        except Exception:
            pass


@contextmanager
def observe(root,profile,role,emit):
    if not enabled(root):
        yield None
        return
    import internet
    old=internet.incident_sink
    try:
        session=Session(root,profile,role,emit)
    except Exception:
        emit("Журнал событий недоступен. Можно продолжать игру.")
        yield None
        return
    internet.incident_sink=session.network.line
    try:
        yield session
    finally:
        internet.incident_sink=old
        session.finish()
