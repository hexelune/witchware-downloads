# Orbitals PC Recomp, a work based on SwitchRecomp by MZ Labs. GNU AGPL v3.0 with the additional terms of NOTICE.txt (LICENSE.txt).
"""Zig 0.15.2 (ziglang.org): the C compiler that builds the Linux ELF files on Windows (tools/steamdeck/cross/build.py) and, as the optional
Clang, the game's code on Windows and on Linux (Liftoff's Optimize compiled game, setup -Clang). Downloaded once into this folder, checked against
its pinned SHA-256 (the ones ziglang.org publishes in download/index.json), unpacked to zig-x86_64-windows-0.15.2/ or zig-x86_64-linux-0.15.2/.

  python tools/linux-cross/fetch_zig.py            (the host's zig: 88 MB on Windows, 54 MB on Linux)
On Windows then: python tools/linux-cross/prepare-linux-sysroot.py and prepare-opus.py (Ubuntu 24.04 headers and libraries, each package checked
against the archive's own SHA-256)."""
import argparse
import hashlib
import http.client
import io
import lzma
import os
from pathlib import Path
import shutil
import stat
import sys
import tarfile
import tempfile
import urllib.request
import zipfile
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
WINDOWS = os.name == 'nt'
if WINDOWS:
    NAME, EXE, SIZE = 'zig-x86_64-windows-0.15.2', 'zig.exe', '88 MB'
    URL = 'https://ziglang.org/download/0.15.2/zig-x86_64-windows-0.15.2.zip'
    SHA = '3a0ed1e8799a2f8ce2a6e6290a9ff22e6906f8227865911fb7ddedc3cc14cb0c'
    CACHE = 'zig.zip'
else:
    NAME, EXE, SIZE = 'zig-x86_64-linux-0.15.2', 'zig', '54 MB'
    URL = 'https://ziglang.org/download/0.15.2/zig-x86_64-linux-0.15.2.tar.xz'
    SHA = '02aa270f183da276e5b5920b1dac44a63f1a49e55050ebde3aecc9eb82f93239'
    CACHE = 'zig-linux.tar.xz'


# The Windows offline package stores the same files in an uncompressed ZIP
# wrapped in one XZ stream. It must never replace the original zig.zip cache.
PACKED_SHA = 'eeb0f4b8fe145171d20b2a9b17bf05c5bc739ffd39ae6730fa0dc91ea26bb166'
STORED_SHA = 'd30902f48e757be7bc93cd4ac9233deda40f2a0dc897245ea3727d6ece9d8b6c'
STORED_SIZE = 352722268
MAX_BYTES = 128 * 1024 * 1024  # bound a bad HTTP response or a bogus local cache


def _node(path, directory=False):
    """Check one component, with its parent checked by the caller."""
    try:
        info = path.lstat()
    except FileNotFoundError:
        return None
    if (stat.S_ISLNK(info.st_mode) or
            getattr(info, 'st_file_attributes', 0) & getattr(stat, 'FILE_ATTRIBUTE_REPARSE_POINT', 0x400) or
            not (stat.S_ISDIR if directory else stat.S_ISREG)(info.st_mode)):
        raise ValueError(f'unsafe Zig path (link or unexpected file type): {path}')
    return info


def _folder(path, create=False):
    for part in (*reversed(path.parents), path):
        if _node(part, directory=True) is None:
            if not create:
                return False
            part.mkdir()
    return True


def _replace(path, source, size):
    # Never truncate the destination (including a file hard-linked elsewhere).
    # Closing the temporary file first is required for a same-directory rename on Windows.
    if not _folder(path.parent):
        raise ValueError('Zig directory is missing')
    _node(path)
    tmp = None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent, prefix='.zig-', delete=False) as out:
            tmp = Path(out.name)
            shutil.copyfileobj(source, out, length=1024 * 1024)
            if out.tell() != size:
                raise ValueError(f'incomplete Zig file: {path.name}')
        if not _folder(path.parent):
            raise ValueError('Zig directory disappeared during extraction')
        _node(path)
        os.replace(tmp, path)
        tmp = None
    finally:
        if tmp is not None and _folder(path.parent) and _node(tmp):
            tmp.unlink()


def _cached(path, expected=None):
    if not _folder(path.parent):
        return None
    info = _node(path)
    if info and 0 < info.st_size <= MAX_BYTES:
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() == (expected or SHA):
            return data
    return None


def _packed(path):
    packed = _cached(path, PACKED_SHA)
    if packed is None:
        return None
    # Bound output as it is produced. Avoid holding two copies of the large ZIP.
    with lzma.LZMAFile(io.BytesIO(packed), 'rb', format=lzma.FORMAT_XZ) as stream, io.BytesIO() as out:
        while True:
            chunk = stream.read(1024 * 1024)
            if not chunk:
                break
            if out.tell() + len(chunk) > STORED_SIZE:
                raise ValueError('Zig offline archive exceeds its expected size')
            out.write(chunk)
        data = out.getvalue()
    if len(data) != STORED_SIZE or hashlib.sha256(data).hexdigest() != STORED_SHA:
        raise ValueError('Zig offline archive failed verification')
    return data


def _download():
    if os.environ.get('WITCHWARE_OFFLINE') == '1':
        raise ValueError('Zig archive missing or damaged in the offline package. Restore the package and retry.')
    for attempt in (1, 2):
        print(f'downloading {URL} ({SIZE}), attempt {attempt}/2', flush=True)
        try:
            with urllib.request.urlopen(URL, timeout=30) as response:
                data = response.read(MAX_BYTES + 1)
            if len(data) <= MAX_BYTES and hashlib.sha256(data).hexdigest() == SHA:
                return data
        except (OSError, http.client.HTTPException, EOFError):
            pass  # Includes IncompleteRead. Never persist an incomplete response.
    raise ValueError('Zig download failed or SHA-256 differs. Check the connection to ziglang.org and retry.')


def _legacy_install(dest):
    # Older standalone installations need not retain the download.
    for path in (dest / EXE, dest / 'lib' / 'std' / 'std.zig'):
        if not _folder(path.parent):
            return False
        info = _node(path)
        if not info or not info.st_size:
            return False
    return True


def _archive(root, download_only):
    cache = root / CACHE
    data = _cached(cache)
    if data is not None:
        return data
    redist = root.parent.parent.parent / 'OrbTools' / 'redist'
    # --download-only promises the original cache file and its upstream SHA.
    if WINDOWS and not download_only:
        data = _packed(redist / 'zig.zip.xz')
        if data is not None:
            return data
    data = _cached(redist / CACHE)
    if data is None:
        if not download_only and _legacy_install(root / NAME):
            return None
        data = _download()
    _replace(cache, io.BytesIO(data), len(data))
    return data


def _matches(path, item):
    info = _node(path)
    if info is None or info.st_size != item.file_size:
        return False
    crc = 0
    with path.open('rb') as current:
        for chunk in iter(lambda: current.read(1024 * 1024), b''):
            crc = zlib.crc32(chunk, crc)
    return crc == item.CRC


def _repair_zip(root, data):
    # The pinned SHA-256 authenticates the whole archive. CRC is only a quick
    # local damage check. No directory sweep: unrelated files remain untouched.
    changed = 0
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        groups = {}
        executable = root / NAME / EXE
        for item in archive.infolist():
            parts = item.filename.removesuffix('/').split('/')
            if (parts[0] != NAME or (len(parts) == 1 and not item.is_dir()) or
                    any(p in ('', '.', '..') or '\\' in p or ':' in p
                    or p.endswith((' ', '.')) or (hasattr(os.path, 'isreserved') and os.path.isreserved(p))
                    for p in parts) or stat.S_ISLNK(item.external_attr >> 16)):
                raise ValueError(f'unexpected path in Zig archive: {item.filename}')
            path = root.joinpath(*parts)
            if item.is_dir():
                groups.setdefault(path, [])
            else:
                groups.setdefault(path.parent, []).append((path, item))
        if not any(path == executable for path, _ in groups.get(executable.parent, ())):
            raise ValueError('Zig archive is missing the compiler')
        # A first installation interrupted in the middle must not look complete
        # even to older callers that only test for zig.exe.
        groups[executable.parent].sort(key=lambda pair: pair[0] == executable)
        for folder, entries in sorted(groups.items(), key=lambda pair: pair[0] == executable.parent):
            _folder(folder, create=True)
            for path, item in entries:
                if not _matches(path, item):
                    with archive.open(item) as source:
                        _replace(path, source, item.file_size)
                    changed += 1
    print(f'Zig files installed or repaired: {changed}', flush=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description='Install the pinned Zig compiler')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--download-only', action='store_true', help='prepare a verified archive without extracting it')
    mode.add_argument('--repair', action='store_true', help='check and restore existing Windows files from the archive')
    args = parser.parse_args(argv)
    root = Path(HERE).absolute()
    dest = root / NAME
    if not _folder(root):
        raise ValueError('Zig tools directory is missing')
    if not args.download_only and not args.repair and _legacy_install(dest):
        print(f'already there: {dest}')
        return
    data = _archive(root, args.download_only)
    if args.download_only:
        return
    if data is None:
        print(f'already there: {dest}')
        return
    if WINDOWS:
        _repair_zip(root, data)
    else:
        # Keep the standalone Linux tarball, permissions and CLI.
        if _folder(dest):
            for folder, dirs, names in os.walk(dest):
                for name in dirs:
                    _node(Path(folder) / name, directory=True)
                for name in names:
                    _node(Path(folder) / name)
        with tarfile.open(fileobj=io.BytesIO(data), mode='r:xz') as t:
            if sys.version_info >= (3, 12):
                t.extractall(root, filter='data')
            else:
                t.extractall(root)
    print(f'zig in {dest}')


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, EOFError, lzma.LZMAError, zipfile.BadZipFile, tarfile.TarError) as error:
        raise SystemExit(f'Zig: {error}') from None
