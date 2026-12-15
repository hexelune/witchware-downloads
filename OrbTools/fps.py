"""Локальный отчёт по кадрам Orbitals. Только чтение, без запуска игры."""
import argparse
from bisect import bisect_left, bisect_right
import csv
import io
import json
import math
from pathlib import Path
import re
import sys


DEFAULT_GAME = Path(__file__).resolve().parents[1] / "Liftoff-Dev" / "games" / "Orbitals"
SECOND = 1_000_000  # в микросекундах, точность поля ms в frames.csv
BUDGET = math.ceil(SECOND / 60)


def timestamps(lines):
    """Время подачи кадра после ожидания в swr_nvn_frame, runtime/nvn_hook.c."""
    reader = csv.reader(lines)
    header = next(reader, [])
    if "ms" not in header or "n" not in header:
        raise ValueError("Нет заголовка frames.csv. Дождитесь записи первых 60 кадров.")
    time_col, seq_col = header.index("ms"), header.index("n")
    times, previous = [], None
    for row in reader:
        if not row:
            continue
        if len(row) != len(header):
            if len(row) < len(header) and next(reader, None) is None:
                break  # последняя строка ещё записывается
            raise ValueError(f"Неполная строка в frames.csv около строки {reader.line_num}.")
        try:
            us = round(float(row[time_col]) * 1000)
            seq = int(row[seq_col])
        except (ValueError, OverflowError) as exc:
            raise ValueError(f"Не удалось прочитать строку {reader.line_num} в frames.csv.") from exc
        if previous is not None and (seq != previous + 1 or us < times[-1]):
            raise ValueError(f"Нарушена последовательность кадров в строке {reader.line_num}.")
        times.append(us)
        previous = seq
    return times


def measure(times, start=0, end=None, last=None):
    if len(times) < 2:
        raise ValueError("Мало кадров. Дождитесь записи первых 60 кадров.")
    first = times[-1] - round(last * SECOND) if last else round(start * SECOND)
    stop = times[-1] if end is None else round(end * SECOND)
    sample = times[bisect_left(times, first):bisect_right(times, stop)]
    if len(sample) < 2 or sample[0] == sample[-1]:
        raise ValueError("Мало данных в этом отрезке. Проверьте границы в секундах.")
    # Скользящее окно (t, t + 1 с]. Минимум достигается сразу после одного из кадров.
    worst = at = None
    j = 0
    for i, t in enumerate(sample):
        if t + SECOND > sample[-1]:
            break
        while j + 1 < len(sample) and sample[j + 1] <= t + SECOND:
            j += 1
        if worst is None or j - i < worst:
            worst, at = j - i, t / SECOND
    durations = sorted(b - a for a, b in zip(sample, sample[1:]))
    count = len(durations)
    tail = math.ceil(count / 100)
    return dict(source="frames.csv", start_s=sample[0] / SECOND, end_s=sample[-1] / SECOND,
                intervals=count, average_fps=round(count * SECOND / (sample[-1] - sample[0]), 3),
                low_1pct_fps=round(SECOND * tail / sum(durations[-tail:]), 3),
                worst_1s_fps=worst, worst_1s_start_s=at,
                p99_ms=durations[math.ceil(0.99 * count) - 1] / 1000,
                at_least_50ms=count - bisect_left(durations, 50_000),
                max_ms=durations[-1] / 1000, over_budget=count - bisect_right(durations, BUDGET))


PACING = re.compile(
    r"^\[\s*([\d.]+)\]\s+\[nvn\] frame pacing up to frame \d+: ([\d.]+) presents/s; "
    r"present interval p50 [\d.]+ / p95 [\d.]+ / p99 [\d.]+ / max ([\d.]+) ms")


def log_estimate(lines, start=0, end=None, last=None):
    """Резервная оценка по группам из runtime/nvn/hle_nvn.c, без выдуманных минимумов."""
    rows = [tuple(map(float, m.groups())) for line in lines if (m := PACING.match(line))]
    if last and rows:
        start = rows[-1][0] - last
    # В каждом блоке 300 кадров. Время от первого до последнего покрывает 299 интервалов.
    rows = [(t, fps, peak) for t, fps, peak in rows
            if fps > 0 and t - 299 / fps >= start - 0.01 and (end is None or t <= end)]
    if not rows:
        raise ValueError("Нет полных блоков по 300 кадров в Orbitals.log. Проверьте диапазон.")
    return dict(source="Orbitals.log", start_s=round(rows[0][0] - 299 / rows[0][1], 2),
                end_s=rows[-1][0], blocks=len(rows),
                average_fps=round(len(rows) / sum(1 / fps for _, fps, _ in rows), 3),
                max_ms=max(peak for _, _, peak in rows))


def describe(data):
    print(f"{data['source']}   {data['start_s']:.2f}–{data['end_s']:.2f} с")
    print(f"Средняя частота      {data['average_fps']:.2f} FPS")
    if data["source"] == "frames.csv":
        print(f"1% low               {data['low_1pct_fps']:.2f} FPS")
        if data["worst_1s_fps"] is not None:
            print(f"Худшая секунда       {data['worst_1s_fps']} FPS с отметки {data['worst_1s_start_s']:.3f} с")
        else:
            print("В выборке меньше одной секунды.")
        print(f"99-й процентиль      {data['p99_ms']:.3f} мс")
        print(f"Дольше 16,667 мс     {data['over_budget']} из {data['intervals']} интервалов")
        print(f"От 50 мс и дольше    {data['at_least_50ms']} из {data['intervals']} интервалов")
    else:
        print(f"Оценка по {data['blocks']} блокам по 300 кадров. Для минимума нужен frames.csv.")
    print(f"Наибольший интервал  {data['max_ms']:.3f} мс")
    print("Измерена частота подачи кадров игрой. В выборку входят меню, загрузки и паузы.")


FLICKER = re.compile(r"flicker: checked L=(\d{1,10}) R=(\d{1,10}) through \d+(?:\.\d+)? s; "
                     r"near-black frames L=\d+ R=\d+; short dips L=(\d{1,10}) R=(\d{1,10}); "
                     r"local dips L=(\d{1,10}) R=(\d{1,10})\s*$")


def _flicker_counts(line):
    match = FLICKER.search(line)
    if not match:
        return None
    counts = tuple(map(int, match.groups()))
    left, right, fl, fr, ll, lr = counts
    # probe_check records at most one broad OR local event per side per sample.
    if max(counts) <= 2**31 - 1 and fl + ll <= left and fr + lr <= right:
        return counts
    return None


def _flicker_text(counts):
    if not counts:
        return []
    left, right, fl, fr, ll, lr = counts
    if min(left, right) == 0:
        return ["Для проверки мерцания не удалось получить кадры."]
    text = [f"Яркость за весь сеанс · проверено кадров слева {left}, справа {right}",
            f"Короткие затемнения половины экрана   слева {fl}, справа {fr}",
            f"Локальные затемнения отдельных участков   слева {ll}, справа {lr}"]
    if any((fl, fr, ll, lr)):
        text.extend(["Яркость падала на 1–3 кадра. При движении камеры и смене сцен возможны ложные срабатывания.",
                     "По одной яркости нельзя установить, исчезал ли объект."])
    return text


def flicker_report(lines):
    """Only final per-session totals, since the renderer periodically repeats them."""
    last = None
    for line in lines:
        if "flicker:" in line:
            last = _flicker_counts(line) or last
    return _flicker_text(last)


PC_PROFILE = re.compile(
    r"^(?:\[\s*[\d.]+\]\s+)?PC profile (smooth|light), TV size ([0-9]{1,5})x([0-9]{1,5})"
    r"(?: \(0x0 = native\))?\s*$")


def profile_report(lines):
    """Параметры при запуске из runtime/main.c. Настройки лаунчера могли измениться."""
    for line in lines:
        if "PC profile " not in line or not (match := PC_PROFILE.match(line)):
            continue
        key, width, height = match.groups()
        width, height = int(width), int(height)
        if bool(width) != bool(height):
            continue
        name = "Мощный ПК" if key == "smooth" else "Слабый ПК"
        size = f"{width} × {height}" if width else "штатное разрешение игры"
        return [f"Профиль при запуске   {name}  ·  {size}"]
    return []


def chart_series(times, stats):
    """Полные секунды выбранного отрезка, последняя заканчивается на последнем кадре."""
    if not times:
        return [], []
    start, stop = (round(stats[k] * SECOND) for k in ("start_s", "end_s"))
    count = min(60, (stop - start) // SECOND)
    edges = [bisect_right(times, stop - i * SECOND) for i in range(count, -1, -1)]
    counts, peaks = [], []
    for a, b in zip(edges, edges[1:]):
        counts.append(b - a)
        # Attribute an interval to the second in which the next frame arrived.
        peaks.append(max((times[i] - times[i-1] for i in range(a, b)), default=0) / 1000)
    return counts, peaks


PREWARM = re.compile(r"pipeline prewarm done: (\d+) of (\d+) listed made ahead")
SEED_LIST = re.compile(r"pipeline prewarm: (\d+) pipelines listed")
WARMING = re.compile(r"pipelines made ahead by the prewarm up to frame \d+: (\d+)")
GEOMETRY = re.compile(r"present geometry: source (\d+x\d+), viewport (\d+x\d+)\b")
REPLAY = re.compile(
    r"replay up to frame (\d+), per frame: [\d.]+ draws \((\d+(?:\.\d+)?) skipped: "
    r"no shader (\d+), no pipeline (\d+), no target (\d+) in all\).*?; "
    r"(\d+) graphics \+ (\d+) compute pipelines .*? shaders \((\d+) unusable\)")
PACE_FRAME = re.compile(r"frame pacing up to frame (\d+):")


class _Sound:
    """Only numeric diagnostics from audio.c, svc_core.c and lan_link.c."""
    event = re.compile(r"\[ *([0-9]{1,8}\.[0-9]{2})\] (audio:|ns2 audio:|LAN: world [0-9]{1,10}) (.+)")
    mixer = re.compile(
        r"stream ([0-9]{1,10}) fmt=[0-9]{1,3} ch=[0-9]{1,3} rate=[0-9]{1,8} "
        r"r=[0-9]{1,10} w=[0-9]{1,10} cap=[0-9]{1,10} consumed=([0-9]{1,18}) "
        r"underruns=([0-9]{1,12}) dropped=[0-9]{1,10} peak=[0-9]{1,9}\.[0-9]{5} gain=-?[0-9]{1,9}\.[0-9]{3}")
    clock = re.compile(r"device played [0-9]{1,12} frames in ([0-9]{1,8}\.[0-9]{2}) s, "
                       r"([0-9]{1,3}\.[0-9]{4}) of 48000 Hz")
    queue = re.compile(
        r"output queue [0-9]{1,5}\.[0-9] ms average, [0-9]{1,5}\.[0-9] ms max, "
        r"rate min [0-9]\.[0-9]{4}, [0-9]{1,12}\.[0-9] ms of silence skipped, "
        r"([0-9]{1,15}) underrun frames, [0-9]{1,20} producer waits")
    lost = re.compile(r"waveOut(?: stopped consuming output|Write failed \([0-9]{1,10}\))\. "
                      r"Reopening the default device\.")
    opened = re.compile(r"default output reopened \(recovery [0-9]{1,10}\)")
    failed = re.compile(r"waveOutOpen failed \([0-9]{1,10}\), keeping audio timing without output")
    pause = re.compile(r"resume (?:frame|movie|game) after ([0-9]{1,8}) ms")

    def __init__(self):
        self.previous = None
        self.begin = None
        self.total = self.peak = 0
        self.losses = self.failures = self.recoveries = self.held_ms = 0
        self.streams = {}
        self.short_reads = self.short_windows = 0
        self.clock_at = self.clock_samples = self.drift = self.worst = 0

    def add(self, line):
        if len(line) > 256 or not (row := self.event.fullmatch(line.rstrip())):
            return
        stamp, source, msg = row.groups()
        if source == "ns2 audio:":
            if not (match := self.mixer.fullmatch(msg)):
                return
            stream, consumed, count = map(int, match.groups())
            now = float(stamp)
            # smx_pull increments once per incomplete read, regardless of how
            # many frames were missing. Each stream has independent counters.
            if stream in self.streams:
                then, before, old = self.streams[stream]
                if now <= then:
                    return
                if consumed >= before and count > old:
                    self.short_reads += count - old
                    if not self.short_windows:
                        self.first_short = then, now
                    self.last_short = then, now
                    self.short_windows += 1
            elif len(self.streams) >= 128:
                return
            self.streams[stream] = now, consumed, count
        elif source != "audio:":
            if match := self.pause.fullmatch(msg):
                self.held_ms += int(match[1])
        elif match := self.clock.fullmatch(msg):
            now, seconds, rate = float(stamp), float(match[1]), float(match[2])
            if now <= self.clock_at or not 0 < seconds <= now + 0.01:
                return
            self.clock_at = now
            self.clock_samples += 1
            # A diagnostic threshold only. Device cursor timing is not proof
            # that a player heard a dropout.
            deviation = abs(round(rate * 10000) - 10000)
            if deviation > 100:
                self.drift += 1
                if deviation > self.worst:
                    self.worst, self.worst_at = deviation, now
        elif match := self.queue.fullmatch(msg):
            # Cumulative 48 kHz frames. The first reading includes startup.
            # Start a new baseline after a reset, never add totals together.
            now, count = float(stamp), int(match[1])
            if self.previous is not None:
                then, old = self.previous
                if now <= then:
                    return
                delta = count - old
                # Check against time since launch, not wall time between
                # reports: the worker can catch up after a long stall.
                if 0 <= delta and count <= (now + 0.01) * 48000:
                    if self.begin is None:
                        self.begin = then
                    self.end = now
                    self.total += delta
                    if delta > self.peak:
                        self.peak, self.period = delta, (then, now)
            self.previous = now, count
        elif self.lost.fullmatch(msg):
            self.losses += 1
        elif self.failed.fullmatch(msg):
            self.failures += 1
        elif self.opened.fullmatch(msg):
            self.recoveries += 1

    def details(self):
        def stamp(t):
            minutes, seconds = divmod(int(t), 60)
            return f"{minutes:02d}:{seconds:02d}"

        def ms(frames):
            return f"{frames / 48:.2f}".rstrip("0").rstrip(".").replace(".", ",")

        if self.begin is not None:
            title = f"Выходной буфер за {self.begin:.2f}–{self.end:.2f} с   ·   "
            if self.total:
                start, end = self.period
                yield title + f"пуст суммарно ≈ {ms(self.total)} мс"
                yield f"Больше всего за {start:.2f}–{end:.2f} с   ·   ≈ {ms(self.peak)} мс"
                yield "По буферу нельзя определить длительность слышимых пауз."
            else:
                yield title + "нехватки данных не зафиксировано."
        if self.losses or self.failures or self.recoveries:
            yield (f"Аудиовыход   ·   ошибок открытия {self.failures}   ·   сбоев вывода {self.losses}"
                   f"   ·   восстановлений {self.recoveries}")
        if self.short_windows:
            yield (f"Нехватка звука в игре   ·   неполных чтений {self.short_reads}"
                   f"   ·   интервалов {self.short_windows}")
            first, last = self.first_short, self.last_short
            label = f"{stamp(first[0])}–{stamp(first[1])}"
            if self.short_windows > 1:
                label += f" и {stamp(last[0])}–{stamp(last[1])}"
            yield ("Первый и последний интервалы   " if self.short_windows > 2 else "От начала игры   ") + label
        if self.drift:
            peak = f"{self.worst / 100:.2f}".replace(".", ",")
            yield f"Темп аудиовыхода   ·   отклонение свыше 1% в {self.drift} из {self.clock_samples} замеров"
            yield f"Максимальное отклонение {peak}% к отметке {stamp(self.worst_at)}"
        if self.short_windows or self.drift:
            yield "Эти показатели сами по себе не подтверждают слышимые паузы."
        if self.held_ms:
            yield f"Паузы игры при синхронизации с напарником   ·   суммарно {self.held_ms} мс"


def _session(lines, times, sound_details=None):
    """Сводки Vulkan относятся ко всему запуску, в том числе при --last."""
    info = dict(prewarmed=None, listed=None, created=None, minimized=False, source_size=None,
                viewport=None, unusable=None, skipped_draws=None, log_matched=False)
    profile, flicker, reasons = [], None, None
    replay_frame = pacing_frame = 0
    first_offset = None
    sound = _Sound() if sound_details is not None else None
    for line in lines:
        if sound is not None and ("] audio: " in line or "] ns2 audio: stream " in line or "] LAN: world " in line):
            sound.add(line)
        elif "PC profile " in line and not profile:
            profile = profile_report([line])
        elif "flicker:" in line:
            flicker = _flicker_counts(line) or flicker
        elif "frame pacing up to frame " in line and (match := PACING.match(line)):
            pacing_frame = int(PACE_FRAME.search(line)[1])
            if times and 0 < pacing_frame <= len(times):
                # The clocks have different origins, but the offset stays constant.
                offset = float(match[1]) - times[pacing_frame - 1] / SECOND
                if first_offset is None:
                    first_offset = offset
                elif abs(offset - first_offset) > 0.25:
                    return None
        elif "[vk]" not in line:
            continue
        elif match := PREWARM.search(line):
            info["prewarmed"], info["listed"] = map(int, match.groups())
        elif match := SEED_LIST.search(line):
            info["listed"] = (info["listed"] or 0) + int(match[1])
        elif match := WARMING.search(line):
            info["prewarmed"] = int(match[1])
        elif match := GEOMETRY.search(line):
            info["source_size"], info["viewport"] = match.groups()
        elif "window minimized, presents dropped" in line or "present: presenting again at present " in line:
            info["minimized"] = True
        elif match := REPLAY.search(line):
            replay_frame = int(match[1])
            info["skipped_draws"] = max(info["skipped_draws"] or 0.0, float(match[2]))
            reasons = tuple(map(int, match.groups()[2:5]))
            # Cumulative totals, not deltas between the 60-frame summaries.
            info["created"] = int(match[6]) + int(match[7])
            info["unusable"] = int(match[8])

    if times:
        # A previous launch's log may have a similar mtime. Compare its frame
        # counters with the full CSV, allowing for one flush and a partial block.
        if ((replay_frame and not -60 <= len(times) - replay_frame < 120)
                or (pacing_frame and not -60 <= len(times) - pacing_frame < 360)):
            return None
    info["log_matched"] = bool(replay_frame or pacing_frame or info["minimized"]
                               or info["listed"] is not None or info["source_size"]
                               or info["prewarmed"] is not None or profile or flicker)
    # A matching modification time or PC profile alone cannot identify a run.
    # A log-only report gets its timings and counters from the same file.
    linked = times is None or replay_frame > 0 or pacing_frame > 0
    info.update(command_skips=None, half_dips=None, local_dips=None)
    if linked and reasons is not None:
        # Per-frame averages are rounded to one decimal. Even 0.0 can hide
        # a non-zero cumulative counter. Those counters are not an exact total.
        info["command_skips"] = bool(info["skipped_draws"] or any(reasons))
    if linked and flicker and min(flicker[:2]) > 0:
        info["half_dips"], info["local_dips"] = flicker[2:4], flicker[4:6]
    if linked and sound is not None:
        sound_details.extend(sound.details())
    return info, profile, _flicker_text(flicker) if linked else [], reasons


def session_report(path, times, sound_details=None):
    log = path if times is None else path.with_name("Orbitals.log")
    try:
        if times is None or abs(log.stat().st_mtime - path.stat().st_mtime) <= 15:
            with log.open(encoding="utf-8-sig", errors="replace") as stream:
                report = _session(stream, times, sound_details)
                if report:
                    return report
    except FileNotFoundError:
        pass
    except (OSError, ValueError, OverflowError) as error:
        print(f"Дополнительные данные журнала недоступны. {error}", file=sys.stderr)
    return _session([], None)


def describe_session(info, reasons):
    if not info["log_matched"]:
        print("Для этого замера нет подходящего журнала Orbitals.log.")
        return
    print("По журналу всего сеанса")
    if info["source_size"]:
        print(f"Последний размер кадра   {info['source_size']}  ·  область вывода {info['viewport']}")
    if info["prewarmed"] is not None:
        listed = "" if info["listed"] is None else f" из {info['listed']}"
        print(f"Прогрев Vulkan   заранее подготовлено конвейеров {info['prewarmed']}{listed}")
    elif info["listed"] is not None:
        print(f"В списке прогрева {info['listed']} конвейеров. Результат ещё не записан.")
    if info["created"] is not None:
        print(f"Новых конвейеров при отрисовке {info['created']}  ·  непригодных шейдеров {info['unusable']}")
        if info["command_skips"] and not info["skipped_draws"]:
            print("Есть пропуски команд Vulkan. Среднее по блоку округлено до 0,0 на кадр.")
        else:
            print(f"Пропуски команд отрисовки   максимум {info['skipped_draws']:.1f} на кадр в среднем по блоку")
        if any(reasons):
            print(f"Нет шейдера {reasons[0]}  ·  нет конвейера {reasons[1]}  ·  нет цели отрисовки {reasons[2]}")
    if info["minimized"]:
        print("Во время сворачивания окна игра пропускала вывод кадров. FPS отражает их подачу.")


def self_test():
    rows = ["ms,interval,wait_us,n,front_wait_ms,back_wait_ms"]
    rows += [f"{i * 1000 / 60:.3f},1,0,{i + 1},0,0" for i in range(181)]
    series = timestamps(io.StringIO("\n".join(rows + ["3001.0,1,"])))
    steady = measure(series, start=1, end=2)
    assert steady["intervals"] == 60 and steady["average_fps"] == steady["worst_1s_fps"] == 60
    assert steady["over_budget"] == steady["at_least_50ms"] == 0
    assert measure([0,49_999,99_999,150_000])['at_least_50ms'] == 2
    series = [t + (SECOND if i > 60 else 0) for i, t in enumerate(series)]
    stalled = measure(series)
    assert stalled["worst_1s_fps"] == 0 and stalled["over_budget"] == 1
    assert stalled["max_ms"] == 1016.667 and stalled["average_fps"] == 45
    assert measure(series, last=1)["worst_1s_fps"] == 60
    log = ["[   9.99] [nvn] frame pacing up to frame 301: 30.00 presents/s; "
           "present interval p50 33.3 / p95 34.0 / p99 35.0 / max 40.3 ms"]
    assert log_estimate(log)["average_fps"] == 30
    sample = ("[vk] flicker: checked L=700 R=700 through 12.0 s; near-black frames L=3 R=0; "
              "short dips L=2 R=0; local dips L=3 R=4")
    assert "слева 2, справа 0" in flicker_report([sample, sample])[1]
    assert not flicker_report(log)
    profile = "[   0.00] PC profile {}, TV size {} (0x0 = native)\n"
    for key, name, size in (("smooth", "Мощный ПК", "2560x1440"),
                            ("smooth", "Мощный ПК", "3840x2160"),
                            ("light", "Слабый ПК", "1920x1080")):
        messages = profile_report([*log, profile.format(key, size)])
        assert len(messages) == 1 and name in messages[0] and size.replace("x", " × ") in messages[0]
    assert "штатное разрешение игры" in profile_report([profile.format("smooth", "0x0")])[0]
    assert not profile_report([*log, profile.format("unknown", "1920x1080"),
                               profile.format("light", "1920x0"), "PC profile smooth, TV size 2560x"])
    print("Самопроверка пройдена. Проверены 60 FPS, пауза, границы выборки, журнал, мерцание и профили ПК.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path, nargs="?", default=DEFAULT_GAME,
                        help="папка с Orbitals.exe, файл frames.csv или файл Orbitals.log")
    parser.add_argument("--from", dest="start", type=float, metavar="СЕК", help="начало отрезка от старта журнала")
    parser.add_argument("--to", dest="end", type=float, metavar="СЕК", help="конец отрезка от старта журнала")
    parser.add_argument("--last", type=float, metavar="СЕК", help="последние N секунд записи")
    output = parser.add_mutually_exclusive_group()
    output.add_argument("--json", action="store_true", help="вывод JSON для автоматизации")
    output.add_argument("--launcher", action="store_true", help="данные для лаунчера и текст отчёта")
    parser.add_argument("--self-test", action="store_true", help="проверка на синтетических данных в памяти")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    if any(v is not None and (not math.isfinite(v) or v < 0) for v in (args.start, args.end, args.last)):
        parser.error("Время должно быть конечным неотрицательным числом.")
    if args.last is not None and (args.last == 0 or args.start is not None or args.end is not None):
        parser.error("Укажите положительное --last отдельно от --from и --to.")
    if args.end is not None and args.end <= (args.start or 0):
        parser.error("Конец отрезка должен быть позже начала.")
    path = args.game
    if path.is_dir():
        path /= "frames.csv" if (path / "frames.csv").is_file() else "Orbitals.log"
    if not path.is_file():
        parser.error("Нет журнала. Укажите папку с Orbitals.exe после запуска игры.")
    window = dict(start=args.start or 0, end=args.end, last=args.last)
    times = None
    try:
        with path.open(encoding="utf-8-sig", errors="replace", newline="") as stream:
            if path.suffix.lower() == ".log":
                stats = log_estimate(stream, **window)
            else:
                times = timestamps(stream)
                if args.launcher and len(times) < 2:
                    print("@fps-empty")
                    return
                stats = measure(times, **window)
    except (OSError, ValueError, OverflowError, csv.Error) as error:
        print(f"Ошибка измерения. {error}", file=sys.stderr)
        return 2
    if args.json:
        print(json.dumps(stats))
    else:
        sound_details = []
        info, profile, flicker, reasons = session_report(path, times, sound_details)
        if args.launcher:
            counts, peaks = chart_series(times, stats)
            payload = dict(stats, **info, fps_series=counts, peak_ms_series=peaks)
            print("@fps " + json.dumps(payload, separators=(",", ":")))
        describe(stats)
        for msg in profile:
            print(msg)
        describe_session(info, reasons)
        for msg in sound_details:
            print(msg)
        if args.launcher and times is not None and path.with_name("input-polls.csv").is_file():
            sys.path.insert(0,str(Path(__file__).resolve().parent))
            try:
                from game_health import poll_report
                for msg in poll_report(path, times):
                    print(msg)
            except ImportError:
                pass
        if args.last is not None or args.launcher:
            for msg in flicker:
                print(msg)


if __name__ == "__main__":
    for output in (sys.stdout, sys.stderr):
        if not output.isatty():
            output.reconfigure(encoding="utf-8")
    sys.exit(main())
