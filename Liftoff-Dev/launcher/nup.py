# Orbitals PC Recomp, based on SwitchRecomp by MZ Labs (AGPL v3, see NOTICE.txt).
"""Read the game and its matching update from a NUP v1 archive. Format: https://github.com/a55uka/nup/blob/meow/SPEC.md."""

import hashlib
import os
import re
import shutil
import stat
import struct
import tempfile
import threading
import unicodedata
from concurrent.futures import FIRST_EXCEPTION, ThreadPoolExecutor, wait
from contextlib import nullcontext
from dataclasses import dataclass
from pathlib import Path

HEADER = struct.Struct("<4sHHQQ32sQQII16s32s")
TOC = struct.Struct("<4sIQQQQQ")
PACKAGE = struct.Struct("<QIIIIBBHIQI20s")
DIRECTORY = struct.Struct("<IIIIQ")
FILE = struct.Struct("<IIQQQ32sB15s")
CHILD = struct.Struct("<I")
META = struct.Struct("<HHI")
KIND_BASE = 0
KIND_UPDATE = 1
UPDATE_TITLE_OFFSET = 0x800
NO_DIR = 0xFFFFFFFF
CHUNK = 1 << 20
MAX_TOC = 64 << 20
MAX_METADATA = 16 << 20
MAX_NODES = 250_000
MAX_DEPTH = 64
MAX_WINDOW_LOG = 27  # 128 MiB of Zstandard history
GAME_TREES = ("exefs", "romfs")
DEVICE = re.compile(r"(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[1-9¹²³])", re.IGNORECASE)
FORBIDDEN = re.compile(r'[<>:"/\\|?*\x00-\x1f]')


class NupError(ValueError):
    """Invalid archive or unsupported NUP feature."""


@dataclass(frozen=True, slots=True)
class Extent:
    size: int
    offset: int
    stored: int
    digest: bytes
    codec: int


# Application IDs seen in Orbitals dumps. A base, its update (+0x800) and its add-ons (+0x1000 + n) share the bits above
# 0x1FFF, so packages are compared by that family. Dumps of the game carry both IDs; others may exist (another region or
# edition), which is why an unknown ID alone does not reject an archive (ArchiveInfo.other_game).
ORBITALS_TITLE_IDS = (0x040032B023CA4000, 0x040004F027560000)
TITLE_FAMILY_MASK = ~0x1FFF
KIND_NAMES = {0: "Base game", 1: "Update", 2: "DLC", 3: "DLC update", 4: "System data"}
META_DISPLAY_VERSION, META_TITLE, META_PUBLISHER, META_BUILD_ID = 4, 5, 6, 7
MAX_META_TEXT = 1024


@dataclass(frozen=True, slots=True)
class PackageInfo:
    title_id: int
    version: int
    kind: int
    standalone: bool
    has_exefs: bool
    has_romfs: bool
    display_version: str = ""
    title: str = ""
    publisher: str = ""
    build_id: str = ""

    @property
    def kind_name(self):
        return KIND_NAMES.get(self.kind, f"Package kind {self.kind}")

    @property
    def version_text(self):
        """The producer's display version, else the raw NCM version: the spec says to treat it as opaque, and decoding
        it guesses wrong (Orbitals' update 1.0.5 is stored as 327680, which the major/minor/micro packing reads as 5.0.0)."""
        return self.display_version or f"v{self.version}"


@dataclass(frozen=True, slots=True)
class ArchiveInfo:
    packages: tuple

    @property
    def base(self):
        base = next((package for package in self.packages if package.kind == KIND_BASE), None)
        if base is not None or len(self.packages) != 1:
            return base
        package, = self.packages
        # Some dumps mark a complete Orbitals application as a standalone update.
        if (package.kind == KIND_UPDATE and package.standalone and package.title_id in ORBITALS_TITLE_IDS
                and package.has_exefs and package.has_romfs):
            return package
        return None

    @property
    def title(self):
        return next((package.title for package in (self.base, *self.packages) if package and package.title), "")

    @property
    def publisher(self):
        return next((package.publisher for package in (self.base, *self.packages) if package and package.publisher), "")

    def other_game(self):
        """True only with evidence of another game: no package of a known Orbitals family, and a title name in the
        metadata that is not Orbitals. An unknown ID without a name (or an archive without IDs) is not judged."""
        families = {title_id & TITLE_FAMILY_MASK for title_id in ORBITALS_TITLE_IDS}
        if any(package.title_id & TITLE_FAMILY_MASK in families for package in self.packages):
            return False
        return bool(self.title) and "orbitals" not in self.title.casefold()

    def update(self):
        """Select a single unambiguous update for the base application."""
        base = self.base
        updates = [package for package in self.packages if package.kind == KIND_UPDATE and package is not base]
        if not updates:
            return None
        if (base is None or not base.title_id
                or any(package.standalone or package.title_id != base.title_id + UPDATE_TITLE_OFFSET for package in updates)):
            raise NupError("The NUP update does not match the base game title ID.")
        if len(updates) != 1:
            raise NupError("This NUP contains several game updates. Choose an archive with the base and the update you want to install.")
        if not (updates[0].has_exefs or updates[0].has_romfs):
            raise NupError("The NUP update has no ExeFS or RomFS content.")
        return updates[0]

    def problem(self):
        """Why setup cannot use this archive, in words for the player, or "" when it has exactly one usable base."""
        if self.other_game():
            name = f" ({self.title})" if self.title else ""
            return f"This NUP is for another game{name}, not Orbitals. Choose a NUP of Orbitals."
        bases = [package for package in self.packages if package.kind == KIND_BASE]
        if len(bases) > 1:
            return "This NUP contains more than one base game package."
        base = self.base
        if base is None:
            found = ", ".join(f"{package.kind_name.lower()} {package.version_text}" for package in self.packages) or "no packages"
            return (f"This NUP has no base game, only: {found}. An update needs the base game too: choose a NUP that "
                    "contains the base game (with or without the update).")
        if not (base.has_exefs and base.has_romfs):
            return "The base game package in this NUP lacks its ExeFS or RomFS."
        try:
            self.update()
        except NupError as error:
            return str(error)
        return ""


def read_meta_fields(stream, offset, size):
    fields = {}
    end = offset + size
    stream.seek(offset)
    while end - stream.tell() >= META.size:
        kind, reserved, length = META.unpack(read_exact(stream, META.size))
        if reserved or length > end - stream.tell():
            raise NupError("Invalid NUP metadata record.")
        wanted = kind in (META_DISPLAY_VERSION, META_TITLE, META_PUBLISHER) and length <= MAX_META_TEXT or kind == META_BUILD_ID and length == 32
        if wanted and kind not in fields:
            fields[kind] = read_exact(stream, length)
        else:
            stream.seek(length, os.SEEK_CUR)
    text = lambda kind: fields.get(kind, b"").decode("utf-8", "replace").strip("\0").strip()
    return {"display_version": text(META_DISPLAY_VERSION), "title": text(META_TITLE), "publisher": text(META_PUBLISHER),
            "build_id": fields[META_BUILD_ID].hex().upper() if META_BUILD_ID in fields else ""}


def describe(archive):
    """What a NUP holds (packages, versions, title), read from its header, TOC and metadata only: fast on any size.

    It does not check the file trees or contents; extraction (read_plan) still validates everything."""
    archive = Path(archive)
    with archive.open("rb") as stream:
        toc, length, _, package_count, _ = read_toc(stream)
        magic, count, ndirs, _, _, _, reserved = TOC.unpack_from(toc)
        if (magic != b"TOC\x01" or count != package_count or reserved
                or not 1 <= package_count <= min(ndirs, (len(toc) - TOC.size) // PACKAGE.size, MAX_NODES)):
            raise NupError("Invalid NUP table of contents.")
        toc_end = HEADER.size + len(toc)
        packages = []
        for index in range(package_count):
            title, _, exefs, romfs, package_version, kind, package_flags, *_, meta_at, meta_size, _ = (
                PACKAGE.unpack_from(toc, TOC.size + index * PACKAGE.size))
            check_metadata_extent(meta_at, meta_size, toc_end, length)
            meta = read_meta_fields(stream, meta_at, meta_size) if meta_size else {}
            packages.append(PackageInfo(title, package_version, kind, bool(package_flags & 1),
                                        exefs != NO_DIR, romfs != NO_DIR, **meta))
    return ArchiveInfo(tuple(packages))


def read_exact(stream, size):
    data = stream.read(size)
    if len(data) != size:
        raise NupError("The NUP archive is truncated.")
    return data


def component(raw):
    try:
        name = raw.decode("utf-8")
    except UnicodeError as error:
        raise NupError("A NUP path is not UTF-8.") from error
    if (not name or name.endswith((".", " ")) or FORBIDDEN.search(name)
            or DEVICE.fullmatch(name.split(".", 1)[0].rstrip(" "))
            or len(raw) > 255):
        raise NupError("The NUP archive contains an unsafe path component.")
    return name


def read_toc(stream):
    """Read the superblock and verify the TOC before using its records."""
    info = os.fstat(stream.fileno())
    if not stat.S_ISREG(info.st_mode):
        raise NupError("Choose a regular .nup file.")
    (magic, header_size, version, toc_start, toc_size, toc_hash, blob_start,
     length, package_count, flags, uuid, reserved) = HEADER.unpack(read_exact(stream, HEADER.size))
    if magic[:3] != b"NUP":
        raise NupError("This file is not a NUP archive (the header is missing or still being written).")
    if (magic, version, flags) != (b"NUP\x01", 1, 0) or any(reserved):
        raise NupError("Unsupported NUP header. Choose a NUP v1 archive.")
    if not (header_size == toc_start == HEADER.size and TOC.size <= toc_size <= MAX_TOC
            and toc_start + toc_size <= blob_start <= length == info.st_size and blob_start % 16 == 0):
        raise NupError("Invalid NUP header or archive size.")
    toc = read_exact(stream, toc_size)
    if hashlib.sha256(toc).digest() != toc_hash:
        raise NupError("The NUP table of contents failed its SHA-256 check.")

    return toc, length, blob_start, package_count, uuid


def check_metadata_extent(offset, size, toc_end, length):
    # Metadata may start in the TOC–blob gap or the blob region.
    if (size > MAX_METADATA or (size and not toc_end <= offset <= length - size)
            or (not size and offset)):
        raise NupError("Invalid NUP metadata extent.")


@dataclass(frozen=True, slots=True)
class InstallPlan:
    directories: list
    entries: list
    version: str | None = None


def read_plan(stream):
    """Return the validated base-only plan."""
    plan = install_plan(stream, with_update=False)
    return plan.directories, plan.entries


def install_plan(stream, *, with_update=True):
    """Validate the archive and resolve the selected game trees before extraction."""
    toc, length, blob_start, package_count, uuid = read_toc(stream)
    toc_size = len(toc)
    toc_end = HEADER.size + toc_size
    magic, count, ndirs, nfiles, pool, pool_size, reserved = TOC.unpack_from(toc)
    dirs_start = TOC.size + package_count * PACKAGE.size
    files_start = dirs_start + ndirs * DIRECTORY.size
    children_start = files_start + nfiles * FILE.size
    node_count = ndirs + nfiles
    slot_count = node_count - package_count
    if (magic != b"TOC\x01" or count != package_count or reserved
            or not 1 <= package_count <= ndirs <= node_count <= MAX_NODES
            or pool != children_start + slot_count * CHILD.size or pool + pool_size > toc_size):
        raise NupError("Invalid NUP table of contents.")

    def name_bytes(offset, length):
        if not (length <= 255 and offset + length <= pool_size):
            raise NupError("Invalid NUP name reference.")
        return toc[pool + offset:pool + offset + length]

    base = None
    packages = {}
    roots = set()
    metadata_ranges = []
    identity = hashlib.sha256()
    for index in range(package_count):
        title, root, exefs, romfs, version, kind, flags, reserved, reserved2, meta_at, meta_size, tail = (
            PACKAGE.unpack_from(toc, TOC.size + index * PACKAGE.size))
        allowed_flags = 1 if kind == KIND_UPDATE else 0  # standalone update
        if (kind > 4 or flags & ~allowed_flags or reserved or reserved2 or any(tail)
                or root >= ndirs or root in roots):
            raise NupError("Invalid NUP package record.")
        if any(directory != NO_DIR and directory >= ndirs for directory in (exefs, romfs)):
            raise NupError("Invalid NUP ExeFS or RomFS directory reference.")
        check_metadata_extent(meta_at, meta_size, toc_end, length)
        roots.add(root)
        package = PackageInfo(title, version, kind, bool(flags & 1), exefs != NO_DIR, romfs != NO_DIR)
        packages[root] = package, exefs, romfs, meta_at, meta_size
        identity.update(struct.pack("<QIB", title, version, kind))
        if meta_size:
            metadata_ranges.append((meta_at, meta_at + meta_size))
        if kind == KIND_BASE:
            if base is not None:
                raise NupError("The NUP archive contains more than one base game package.")
            base = root
    if uuid != identity.digest()[:16]:
        raise NupError("Invalid NUP package identity.")
    archive = ArchiveInfo(tuple(record[0] for record in packages.values()))
    if base is None:
        selected = archive.base
        if selected is None:
            raise NupError("The NUP archive has no base game package. Choose an archive containing the base game.")
        base = next(root for root, record in packages.items() if record[0] is selected)
    if not (packages[base][0].has_exefs and packages[base][0].has_romfs):
        raise NupError("The NUP base package must contain both ExeFS and RomFS.")
    update = archive.update() if with_update else None
    update_root = next((root for root, record in packages.items() if record[0] is update), None)

    dirs = []
    for index in range(ndirs):
        offset, size, first, count, reserved = DIRECTORY.unpack_from(toc, dirs_start + index * DIRECTORY.size)
        if reserved or first + count > slot_count:
            raise NupError("Invalid NUP directory record.")
        dirs.append((name_bytes(offset, size), first, count))

    files = []
    extents = {}
    for index in range(nfiles):
        offset, size, unpacked, start, stored, digest, codec, reserved = FILE.unpack_from(
            toc, files_start + index * FILE.size)
        if codec not in (0, 1) or any(reserved) or (codec == 0 and stored != unpacked):
            raise NupError("Invalid or unsupported NUP file codec.")
        extent = Extent(unpacked, start, stored, digest, codec)
        if unpacked:
            if not (stored and blob_start <= start <= length - stored and start % 16 == 0):
                raise NupError("A NUP file extent lies outside of the blob region.")
            if extents.setdefault(start, extent) != extent:
                raise NupError("Conflicting NUP file extents share an offset.")
        elif start or stored or codec:
            raise NupError("An empty NUP file has an extent.")
        files.append((name_bytes(offset, size), extent))

    ranges = [(offset, offset + entry.stored) for offset, entry in extents.items()]
    ranges.extend(metadata_ranges)
    end = toc_end
    for start, stop in sorted(ranges):
        if start < end:
            raise NupError("NUP blob extents overlap.")
        end = stop
    seen = roots.copy()
    used_slots = bytearray(slot_count)

    def package_tree(root, *, install):
        _, exefs, romfs, meta_at, meta_size = packages[root]
        selected = {}
        if install:
            for index, name in ((exefs, b"exefs"), (romfs, b"romfs")):
                if index != NO_DIR:
                    if index in seen or index in selected:
                        raise NupError("Invalid NUP ExeFS or RomFS directory reference.")
                    selected[index] = name
        directories, entries = [], []

        def walk(index, path, keep, depth):
            _, start, count = dirs[index]
            if depth >= MAX_DEPTH and count:
                raise NupError("The NUP directory tree is too deep.")
            names = set()
            for slot in range(start, start + count):
                child, = CHILD.unpack_from(toc, children_start + slot * CHILD.size)
                if used_slots[slot] or child in seen or child >= node_count:
                    raise NupError("Invalid NUP tree: repeated or out-of-range child.")
                used_slots[slot] = 1
                seen.add(child)
                is_dir = child < ndirs
                child_path = None
                copy = False
                if path is not None:
                    raw = dirs[child][0] if is_dir else files[child - ndirs][0]
                    name = component(raw)
                    folded = unicodedata.normalize("NFC", name.casefold())
                    if folded in names:
                        raise NupError("The NUP tree contains conflicting paths.")
                    names.add(folded)
                    child_path = path / name
                    if child in selected and (index != root or raw != selected[child]):
                        raise NupError("Invalid NUP ExeFS or RomFS directory reference.")
                    copy = keep or child in selected
                if is_dir:
                    if copy:
                        directories.append(child_path)
                    walk(child, child_path, copy, depth + 1)
                elif child_path is not None:
                    entries.append((child_path, files[child - ndirs][1], copy))

        if install and dirs[root][0]:
            component(dirs[root][0])
        walk(root, Path() if install else None, False, 0)
        if not selected.keys() <= seen:
            raise NupError("Invalid NUP ExeFS or RomFS directory reference.")
        metadata = read_meta_fields(stream, meta_at, meta_size) if install and meta_size else {}
        return directories, entries, metadata

    directories, entries, metadata = package_tree(base, install=True)
    if update_root is not None:
        update_dirs, update_entries, metadata = package_tree(update_root, install=True)
        directories, entries = overlay_game_trees(directories, entries, update_dirs, update_entries)
    for other_root in roots - {base, update_root}:
        package_tree(other_root, install=False)
    if len(seen) != node_count:
        raise NupError("The NUP tree has unreachable nodes.")
    display = metadata.get("display_version")
    effective = update or packages[base][0]
    if display and re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9.+ _-]{0,31}", display):
        version = display
    else:
        version = effective.version_text if update or effective.version else None
    return InstallPlan(directories, entries, version)


def overlay_game_trees(base_dirs, base_entries, update_dirs, update_entries):
    """Apply exact update paths. Reject ambiguous case aliases and node type changes."""
    directories, files, paths = {}, {}, {}
    for dirs, entries in ((base_dirs, base_entries), (update_dirs, update_entries)):
        for path, is_dir in [(path, True) for path in dirs] + [(path, False) for path, _, copy in entries if copy]:
            exact = path.as_posix()
            folded = unicodedata.normalize("NFC", exact.casefold())
            if paths.setdefault(folded, (exact, is_dir)) != (exact, is_dir):
                raise NupError("The NUP update contains a path that conflicts with the base game.")
            if is_dir:
                directories.setdefault(exact, path)
        files.update((path.as_posix(), (path, extent, True)) for path, extent, copy in entries if copy)
    ignored = [entry for entry in (*base_entries, *update_entries) if not entry[2]]
    return list(directories.values()), [*files.values(), *ignored]


def game_fingerprint(archive):
    """Identity of the effective ExeFS and RomFS selected for installation."""
    with archive.open("rb") as stream:
        plan = install_plan(stream)
    directories, entries = plan.directories, plan.entries
    digest = hashlib.sha256()
    if plan.version:
        digest.update(b"V" + plan.version.encode("ascii") + b"\0")
    for path in sorted(directory.as_posix() for directory in directories):
        digest.update(b"D" + path.encode("utf-8") + b"\0")
    files = sorted((relative.as_posix(), extent.digest) for relative, extent, copy in entries if copy)
    for path, content in files:
        digest.update(b"F" + path.encode("utf-8") + b"\0" + content)
    return digest.hexdigest()


def file_blocks(stream, extent, zstd):
    remaining = extent.stored
    stream.seek(extent.offset)
    if not extent.codec:
        while remaining:
            data = read_exact(stream, min(CHUNK, remaining))
            remaining -= len(data)
            yield data
        return

    data = read_exact(stream, min(CHUNK, remaining))
    remaining -= len(data)
    if data[:4] != b"\x28\xb5\x2f\xfd" or zstd.get_frame_info(data).decompressed_size != extent.size:
        raise NupError("The NUP Zstandard frame has an invalid content size or header.")
    decoder = zstd.ZstdDecompressor(options={zstd.DecompressionParameter.window_log_max: MAX_WINDOW_LOG})
    while not decoder.eof:
        if decoder.needs_input and not data:
            if not remaining:
                raise NupError("A NUP Zstandard frame is truncated.")
            data = read_exact(stream, min(CHUNK, remaining))
            remaining -= len(data)
        decoded = decoder.decompress(data, max_length=CHUNK)
        data = b""
        if decoded:
            yield decoded
    if remaining or decoder.unused_data:
        raise NupError("Unexpected data after a NUP Zstandard frame.")


def extract_base(archive, destination, get_zstd, progress):
    """Extract only the base game for direct comparison."""
    extract_game(archive, destination, get_zstd, progress, with_update=False)


def extraction_workers():
    """Files extracted side by side (#63). ORBITALS_NUP_WORKERS=1 keeps one file at a time. Each worker holds up to 128 MiB of
    Zstandard history (MAX_WINDOW_LOG), hence the cap of 4."""
    value = os.environ.get("ORBITALS_NUP_WORKERS", "")
    if value.isdigit() and int(value) > 0:
        return min(int(value), 16)
    return max(1, min(4, os.cpu_count() or 1))


class _Stopped(Exception):
    """Another file failed or the extraction was stopped: this worker ends at its next block."""


def _recovery_file(root, path):
    return Path(tempfile.mkdtemp(prefix=".recovered-", dir=root)) / path.name


def extract_file(archive, destination, relative, extent, copy, zstd, report, stop, prefix=None):
    """Write one verified file (or only verify it when copy is false), reading the archive with a stream of its own."""
    decode_error = zstd.ZstdError if zstd is not None else ()
    digest = hashlib.sha256()
    size = 0
    replay = 0
    with archive.open("rb") as stream:
        if prefix:
            info, digest, recovery = prefix
            path = destination / relative
            target = path.open("r+b" if extent.codec else "ab")
            current = os.fstat(target.fileno())
            if not os.path.samestat(info, current) or current.st_size != info.st_size or current.st_nlink != 1:
                target.close()
                raise NupError("The partially extracted file changed during setup.")
            if extent.codec:
                # Zstandard needs the history from the beginning of the frame. Compare its
                # existing prefix as it is decoded, appending only the missing suffix.
                replay, remaining = info.st_size, extent
            else:
                size = info.st_size
                remaining = Extent(extent.size - size, extent.offset + size, extent.stored - size, extent.digest, 0)
        else:
            target = (destination / relative).open("xb") if copy else nullcontext()
            remaining = extent
        with target as output:
            try:
                for block in file_blocks(stream, remaining, zstd):
                    if stop.is_set():
                        raise _Stopped
                    size += len(block)
                    if size > extent.size:
                        raise NupError("A NUP file exceeds its declared size.")
                    digest.update(block)
                    count = len(block)
                    if replay:
                        matched = min(replay, count)
                        if output.read(matched) == block[:matched]:
                            replay -= matched
                            block = block[matched:]
                        else:
                            # Do not destroy unrecognized bytes if a prior write was damaged.
                            shutil.copyfile(path, _recovery_file(recovery, path))
                            output.seek(size - count)
                            replay = 0
                    if output is not None:
                        output.write(block)
                    report(count)
            except decode_error as error:
                raise NupError(f"Invalid Zstandard data in NUP file {relative.as_posix()}.") from error
    if size != extent.size or digest.digest() != extent.digest:
        raise NupError(f"NUP file failed its size or SHA-256 check ({relative.as_posix()}).")


def _resume_files(archive, destination, plan, progress, check_exefs, recovery):
    """Only reuse files named by the current verified TOC, never a saved list of paths or a completion flag."""
    directories = set(plan.directories)
    expected = {path: extent for path, extent, copy in plan.entries if copy}
    stack = [destination]
    while stack:
        directory = stack.pop()
        info = directory.lstat()
        if not stat.S_ISDIR(info.st_mode) or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise NupError("Unsafe directory in the temporary installation.")
        for path in directory.iterdir():
            relative = path.relative_to(destination)
            if relative in directories:
                stack.append(path)
                continue
            info = path.lstat()
            if (relative not in expected and relative != Path(".orbitals-nup.json")
                    or not stat.S_ISREG(info.st_mode) or info.st_nlink != 1
                    or getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
                raise NupError(f"Unexpected file in the temporary installation ({relative}).")

    completed, prefixes = set(), {}
    done = 0
    with archive.open("rb") as source:
        for relative, extent in expected.items():
            path = destination / relative
            if not path.exists():
                continue
            info = path.lstat()
            partial = info.st_size < extent.size
            digest = hashlib.sha256()
            if partial and extent.codec:
                prefixes[relative] = info, digest, recovery
                continue  # verified and counted while replaying the frame
            valid = info.st_size <= extent.size
            if valid:
                if partial:
                    source.seek(extent.offset)
                with path.open("rb") as stream:
                    if not os.path.samestat(info, os.fstat(stream.fileno())):
                        raise NupError("The temporary installation changed during setup.")
                    while block := stream.read(CHUNK):
                        if partial and source.read(len(block)) != block:
                            valid = False
                            break
                        digest.update(block)
                        progress(done)
                    if stream.tell() != info.st_size:
                        valid = False
                if not partial:
                    valid = valid and digest.digest() == extent.digest
            if not valid:
                path.rename(_recovery_file(recovery, path))
                continue
            if partial:
                prefixes[relative] = info, digest, recovery
            else:
                completed.add(relative)
                if relative == Path("exefs/main") and check_exefs is not None:
                    check_exefs(destination / "exefs")
            done += info.st_size
            progress(done)
    return completed, prefixes, done


def extract_game(archive, destination, get_zstd, progress, *, with_update=True, check_exefs=None, workers=None,
                 resume=False, recovery=None):
    """Write the verified game trees and return the installed game version."""
    with archive.open("rb") as stream:
        plan = install_plan(stream, with_update=with_update)
    directories, entries = plan.directories, plan.entries
    main = Path("exefs/main")
    total = sum(entry.size for _, entry, _ in entries)
    done, prefixes = 0, {}
    retry = resume and os.path.lexists(destination)
    if retry:
        progress(0, total)
        complete, prefixes, done = _resume_files(archive, destination, plan, lambda n: progress(n, total), check_exefs,
                                                  recovery or destination.parent)
        entries = [item for item in entries if not item[2] or item[0] not in complete]
    bytes_to_write = sum(entry.size for _, entry, copy in entries if copy) - sum(p[0].st_size for p in prefixes.values())
    if bytes_to_write > shutil.disk_usage(destination.parent).free:
        raise NupError(f"Not enough disk space to extract the NUP ({bytes_to_write / 2**30:.1f} GiB needed).")
    zstd = get_zstd() if any(entry.codec for _, entry, _ in entries) else None
    destination.mkdir(exist_ok=retry)
    for relative in directories:
        (destination / relative).mkdir(exist_ok=retry)

    lock = threading.Lock()
    stop = threading.Event()

    def report(count):
        nonlocal done
        with lock:
            done += count

    if not retry:
        progress(0, total)
    first = [entry for entry in entries if check_exefs is not None and entry[2] and entry[0] == main]
    rest = [entry for entry in entries if not first or entry is not first[0]]
    # Validate the selected executable alone, before unpacking the rest of the game.
    for relative, extent, copy in first:
        extract_file(archive, destination, relative, extent, copy, zstd, report, stop, prefixes.get(relative))
        progress(done, total)
        check_exefs(destination / "exefs")
    # The largest files first, so that no large one starts late and runs alone at the end.
    rest.sort(key=lambda entry: -entry[1].stored)
    count = workers or extraction_workers()
    if count == 1:
        for relative, extent, copy in rest:
            extract_file(archive, destination, relative, extent, copy, zstd,
                         lambda n: (report(n), progress(done, total)), stop, prefixes.get(relative))
        return plan.version
    with ThreadPoolExecutor(max_workers=count) as pool:
        pending = {pool.submit(extract_file, archive, destination, relative, extent, copy, zstd, report, stop,
                               prefixes.get(relative))
                   for relative, extent, copy in rest}
        try:
            # Progress and the Stop button from this thread only; the workers count bytes.
            while pending:
                finished, pending = wait(pending, timeout=0.1, return_when=FIRST_EXCEPTION)
                for future in finished:
                    future.result()
                with lock:
                    current = done
                progress(current, total)
        except BaseException:
            stop.set()
            for future in pending:
                future.cancel()
            wait(pending)
            raise
    return plan.version
