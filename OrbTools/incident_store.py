"""Local, bounded problem journals. The caller supplies anonymised, timestamped lines."""
import codecs
from datetime import datetime
import hashlib
import os
from pathlib import Path
import re
import stat
import threading
import uuid

from maintenance import COMPONENTS, STAMP, _local

FOLDER = Path(COMPONENTS) / "Diagnostics/Incidents"
LIMIT = 256 * 1024
KEEP = 10
NAME = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}-[0-9]{6}_[0-9a-f]{12}\.txt")
TITLE = "WitchWare · Orbitals · Журнал неполадок"
HEADER = codecs.BOM_UTF8 + (TITLE + "\r\n\r\n").encode("utf-8")
FOOTER = "\r\nWitchWare 1 · SHA-256  ".encode("utf-8")
BREAK = re.compile(r"[\x00-\x08\x0a-\x1f\x7f-\x9f\u2028\u2029\ufeff]")


def _seal(path, body):
    # Bind the checksum to the local name, not the drive or installation path.
    # Renamed copies and documents edited by the user must survive rotation.
    digest = hashlib.sha256(path.name.encode("ascii") + b"\0" + body).hexdigest()
    return body + FOOTER + digest.encode("ascii") + b"\r\n"


def _identity(info):
    if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or getattr(info, "st_file_attributes", 0) & 0x400:
        raise ValueError("Ожидался обычный файл журнала.")
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns


def _read(path):
    before = _identity(_local(path).lstat())
    if before[2] > LIMIT:
        raise ValueError("Превышен размер журнала.")
    with path.open("rb") as stream:
        raw = stream.read(LIMIT + 1)
    if len(raw) != before[2] or before != _identity(_local(path).lstat()):
        raise ValueError("Журнал изменился во время чтения.")
    return raw, before


def _rotate(folder, active):
    left = KEEP - 1
    for path in sorted(_local(folder).iterdir(), reverse=True):
        if path == active or not NAME.fullmatch(path.name):
            continue
        try:
            data, identity = _read(path)
            body, marker, _ = data.rpartition(FOOTER)
            if (not marker or not body.startswith(HEADER) or len(body) <= len(HEADER)
                    or not body.endswith(b"\r\n") or _seal(path, body) != data):
                continue
            if left:
                left -= 1
            elif _identity(_local(path).lstat()) == identity:
                path.unlink()
        except (OSError, ValueError):
            continue


class Store:
    """Create one journal on the first problem in a game session, never on success."""

    def __init__(self, root: Path):
        self.root = Path(root)
        self.path = None
        self._body = HEADER
        self._identity = None
        self._full = False
        self._lock = threading.Lock()

    def append(self, text: str) -> bool:
        return self.append_many((text,)) == 1

    def append_many(self, lines) -> int:
        """Publish one revision. At the byte limit, commit only the fitting complete lines.

        Return the number saved. Invalid input or a failed commit leaves the
        previous revision intact. A multi-event poll pays for one read/replace.
        """
        if not isinstance(lines, (tuple, list)) or not lines:
            return 0
        with self._lock:
            if self._full:
                return 0
            try:
                budget = LIMIT - len(self._body) - len(FOOTER) - 66
                batch = bytearray()
                count = 0
                for text in lines:
                    if not isinstance(text, str) or len(text) > LIMIT or not text.strip() or BREAK.search(text):
                        return 0
                    row = text.encode("utf-8") + b"\r\n"
                    if len(batch) + len(row) > budget:
                        break
                    batch.extend(row)
                    count += 1
                if not count:
                    self._full = self.path is not None
                    return 0
                body = self._body + batch
                first = self.path is None
                folder = _local(self.root / FOLDER)
                if first:
                    if not _local(self.root).is_dir():
                        return 0
                    folder.mkdir(parents=True, exist_ok=True)
                    name = datetime.now().strftime(STAMP) + "_" + uuid.uuid4().hex[:12] + ".txt"
                    path = folder / name
                else:
                    path = self.path
                self._commit(path, _seal(path, body))
                self.path, self._body = path, body
                self._full = count < len(lines)
            except (OSError, ValueError):
                return 0
            if first:
                try:
                    _rotate(folder, path)
                except (OSError, ValueError):
                    pass  # The new entry was already committed.
            return count

    def _commit(self, path, data):
        # A crash while writing must not truncate earlier events. Only replace
        # the previous revision we wrote, and never write through hard links.
        part = _local(path.parent / (".incident-" + uuid.uuid4().hex + ".tmp"))
        token = None
        try:
            with part.open("xb") as stream:
                token = os.fstat(stream.fileno())
                stream.write(data)
            identity = _identity(_local(part).lstat())
            if identity[2] != len(data) or not os.path.samestat(token, part.lstat()):
                raise ValueError("Неполная запись журнала.")
            if self.path is None:
                if _local(path).exists():
                    raise FileExistsError(path)
                part.rename(path)
            else:
                previous, version = _read(path)
                if version != self._identity or previous != _seal(path, self._body):
                    raise ValueError("Файл журнала изменён.")
                part.replace(path)
            self._identity = identity
        finally:
            try:
                if token and os.path.samestat(token, _local(part).lstat()):
                    part.unlink()
            except FileNotFoundError:
                pass
