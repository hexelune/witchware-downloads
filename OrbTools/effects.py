"""Optional, local Orbitals Vulkan prewarm data. No shader code or archives.

Orbitals.wwfx is ASCII, a single tab-separated header followed by additional
G/C rows with LF endings. SHA-256 checks integrity, not the sender's identity.
Each revision contains the full set of additions for one exact built-in seed.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import sys
import tempfile

if __name__ == "__main__":
    sys.path.insert(0, str(Path(__file__).resolve().parent))
from maintenance import _local

HOME = Path(__file__).resolve().parents[1]
BUILD = "d6efcc0a51c1c792e1a83d986077ce97"
BASE_SHA = "031c8a9683e6a92b0dcec86e15ed08e0e0ae9e614867f90b1c45029d94af1eec"
BASE_COUNT = 2591
TOOLS = Path("Liftoff-Dev/tools/nxshader")
SEED = TOOLS / "pipeline_seeds" / (BUILD + ".tsv")
FILE = "Orbitals.wwfx"
ENV = "NXRT_VK_PIPELINE_SEED"
MAX_MODULE = 256 * 1024
MAX_ROWS = 2048
MAX_KEYS = 1024
MAX_SOURCE = 2 * 1024 * 1024
GFX = (("vs",), ("ps",), ("gs",), ("hs", "tcs"), ("ds", "tes"))
KEY = re.compile(rb"[0-9a-f]{16}(?:/v([1-9][0-9]{0,7}):([012]{1,32}))?")


def _read(path, limit):
    path = _local(path)
    info = path.stat()
    if not stat.S_ISREG(info.st_mode) or not 0 < info.st_size <= limit:
        raise ValueError("Недопустимый размер или тип файла.")
    with path.open("rb") as stream:
        data = stream.read(limit + 1)
    if len(data) != info.st_size:
        raise ValueError("Файл изменился при чтении.")
    return data


def _base(home):
    raw = _read(home / SEED, MAX_SOURCE)
    rows = set(raw.splitlines())
    if hashlib.sha256(raw).hexdigest() != BASE_SHA or len(rows) != BASE_COUNT:
        raise ValueError("Не совпадает встроенная таблица прогрева. Проверьте компоненты.")
    return raw, rows


def _validate(rows, stock):
    if not rows or len(rows) > MAX_ROWS or len(set(rows)) != len(rows) or stock.intersection(rows):
        raise ValueError("Нужны уникальные дополнения без повторов встроенной таблицы.")
    # Never supply the renderer with arbitrary fixed-function state bytes.
    states = {row.rsplit(b"\t", 1)[1] for row in stock if row.startswith(b"G\t")}
    keys = {}
    for row in rows:
        fields = row.split(b"\t")
        if fields[0] == b"C" and len(fields) == 2 and fields[1] != b"-":
            stages = (("cs",),)
        elif (fields[0] == b"G" and len(fields) == 7 and fields[1] != b"-"
              and (fields[4] == b"-") == (fields[5] == b"-")
              and re.fullmatch(rb"[0-9a-f]{82}", fields[6]) and fields[6] in states):
            stages = GFX
        else:
            raise ValueError("Неизвестный формат или состояние конвейера Vulkan.")
        for field, stage in zip(fields[1:], stages):
            if field == b"-":
                continue
            match = KEY.fullmatch(field)
            if not match or (match[1] and (stage != GFX[0] or int(match[1], 16).bit_count() != len(match[2]))):
                raise ValueError("Недопустимый ключ или вариант шейдера.")
            if keys.setdefault(field[:16].decode("ascii"), stage) != stage:
                raise ValueError("Один шейдер указан для разных стадий.")
    if len(keys) > MAX_KEYS:
        raise ValueError("Слишком много шейдеров в одном модуле.")
    return keys


def _prefix():
    return f"WWFX1\tOrbitals\t{BUILD}\t{BASE_SHA}\t".encode("ascii")


def _parse(raw, stock):
    header, _, payload = raw.partition(b"\n")
    prefix = _prefix()
    if not header.startswith(prefix):
        raise ValueError("Модуль не подходит к этой версии Orbitals или таблице прогрева.")
    match = re.fullmatch(rb"([1-9][0-9]{0,8})\t([0-9a-f]{64})", header[len(prefix):])
    if (len(raw) > MAX_MODULE or not match or not payload.endswith(b"\n")
            or hashlib.sha256(payload).hexdigest().encode("ascii") != match[2]):
        raise ValueError("Повреждён заголовок или содержимое модуля.")
    rows = payload[:-1].split(b"\n")
    return int(match[1]), rows, _validate(rows, stock)


def _publish(path, data, previous=None):
    """Same-volume atomic publication, refusing links and unexpected targets."""
    with tempfile.TemporaryDirectory(dir=_local(path.parent), prefix=".wwfx-") as work:
        part = Path(work) / "data"
        with part.open("xb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        if _read(part, len(data)) != data:
            raise ValueError("Не удалось проверить сохранённые данные.")
        if previous is None:
            if _local(path).exists():
                raise ValueError("Файл уже существует. Выберите другую папку.")
            part.rename(path)  # Windows refuses to replace an existing destination.
        else:
            if _read(path, MAX_MODULE) != previous:
                raise ValueError("Установленный модуль изменился.")
            part.replace(path)


def pack(version, sources, out):
    """Build a compact supplement from recordings, never from executable content."""
    if type(version) is not int or not 1 <= version <= 999999999 or not 1 <= len(sources) <= 16:
        raise ValueError("Укажите положительный номер до 9 цифр и от 1 до 16 таблиц TSV.")
    _, stock = _base(HOME)
    extra = set()
    for path in sources:
        if path.suffix.lower() != ".tsv":
            raise ValueError("Принимаются только таблицы TSV.")
        raw = _read(path, MAX_SOURCE).replace(b"\r\n", b"\n").removesuffix(b"\n")
        for row in raw.split(b"\n"):
            if row not in stock:
                extra.add(row)
            if len(extra) > MAX_ROWS:
                raise ValueError("Слишком много новых записей прогрева.")
    if not extra:
        raise ValueError("Новых записей прогрева нет. Все строки уже есть во встроенной таблице.")
    payload = b"\n".join(sorted(extra)) + b"\n"
    raw = _prefix() + f"{version}\t{hashlib.sha256(payload).hexdigest()}\n".encode("ascii") + payload
    _parse(raw, stock)
    target = _local(out) / FILE
    _publish(target, raw)
    return target, len(extra)


def _check_shaders(home, game, keys):
    # Same cache fingerprint and stage names as the installed runtime. Read
    # reflection metadata only; shader binaries always stay on this machine.
    from tools.native_lan import launch
    folder = launch.shader_folder(game, home / TOOLS, BUILD)
    if (not folder or folder.parent != game / "Orbitals_nvn"
            or not re.fullmatch("prepared-[0-9a-f]{20}", folder.name)):
        raise ValueError("Не найден подготовленный кэш шейдеров.")
    vk = _local(folder / "vk")
    chain = _read(vk / "CHAIN", 64).decode("ascii").strip()
    _read(folder / "LAYOUT", 64)
    _read(folder / "PREPARED", 64 * 1024)
    if not re.fullmatch("[0-9a-f]{16}", chain) or not launch.prepared_counts(folder):
        raise ValueError("Неизвестная версия кэша шейдеров.")
    for key, stages in keys.items():
        spv = _local(vk / (key + ".spv"))
        meta = json.loads(_read(vk / (key + ".json"), 128 * 1024))
        if (not isinstance(meta, dict) or meta.get("spirv_val") != "ok" or meta.get("stage") not in stages
                or not isinstance(meta.get("cache"), dict) or meta["cache"].get("chain") != chain
                or not spv.is_file() or not spv.stat().st_size):
            raise ValueError("В модуле есть шейдеры, не совпадающие с кэшем игры.")


def configure(home, game, emit=print):
    """Called under the launcher's instance lock. Default launch picks the stock seed."""
    os.environ.pop(ENV, None)
    if os.environ.get("WITCHWARE_FX_DISABLE") == "1":
        return None
    try:
        home, game = _local(home), _local(game)
        inbox = _local(os.environ.get("WITCHWARE_FX_DIR") or home)
        if _local(inbox / (FILE + ".off")).is_file():
            return None
        incoming = _local(inbox / FILE)
        directory = _local(home / "Orbitals_components/Effects")
        installed = _local(directory / FILE)
        if not incoming.exists() and not installed.exists():
            return None
        from tools.native_lan import launch
        _local(game / "Orbitals_data/exefs/main")
        if launch.build_id(game / "Orbitals_data") != BUILD:
            raise ValueError("Модуль предназначен для полной версии Orbitals 1.0.5.")
        try:
            base, stock = _base(home)
        except (OSError, ValueError):
            # launch.configure_prewarm uses setdefault. Never pass a damaged
            # built-in table to Vulkan when even the fallback is untrusted.
            os.environ[ENV] = ""
            emit("Прогрев по таблице отключён. Проверьте встроенные компоненты Orbitals.")
            return None
        current = _read(installed, MAX_MODULE) if installed.exists() else None
        raw = _read(incoming, MAX_MODULE) if incoming.exists() else current
        revision, rows, keys = _parse(raw, stock)
        if current and current != raw and revision <= _parse(current, stock)[0]:
            raise ValueError("Для замены модуля нужен более высокий номер версии.")
        _check_shaders(home, game, keys)
        output = _local(directory / f"Orbitals-{revision}.tsv")
        if len(str(output).encode("utf-16-le")) >= 520:
            raise ValueError("Путь к таблице слишком длинный.")
        merged = base + b"\n".join(rows) + b"\n"
        directory.mkdir(parents=True, exist_ok=True)
        if not output.exists():
            _publish(output, merged)
        if _read(output, len(merged)) != merged:
            raise ValueError("Сохранённая таблица изменилась.")
        if current != raw:
            _publish(installed, raw, current)
        os.environ[ENV] = str(output)
        emit(f"Прогрев Vulkan · модуль {revision} · дополнительных записей {len(rows)}.")
        return output
    except (OSError, ValueError, ImportError, RecursionError) as exc:
        emit("Модуль прогрева пропущен. Использую встроенную таблицу. " + str(exc))
        return None


def main():
    parser = argparse.ArgumentParser(description="Сборка дополнения к таблице прогрева Orbitals.")
    parser.add_argument("command", choices=["pack"])
    parser.add_argument("--version", type=int, required=True)
    parser.add_argument("--out", type=Path, required=True, help="Существующая папка для Orbitals.wwfx")
    parser.add_argument("sources", type=Path, nargs="+")
    args = parser.parse_args()
    try:
        path, count = pack(args.version, args.sources, args.out)
    except (OSError, ValueError) as exc:
        parser.exit(1, f"Не удалось собрать модуль. {exc}\n")
    print(f"Модуль {args.version} · новых записей {count} · {path}")


if __name__ == "__main__":
    main()
