# Orbitals PC Recomp, a work based on SwitchRecomp by MZ Labs. GNU AGPL v3.0 with the additional terms of NOTICE.txt (LICENSE.txt).
"""Zig 0.15.2 (ziglang.org): the C compiler that builds the Linux ELF files on Windows (tools/steamdeck/cross/build.py) and, as the optional
Clang, the game's code on Windows and on Linux (Liftoff's Optimize compiled game, setup -Clang). Downloaded once into this folder, checked against
its pinned SHA-256 (the ones ziglang.org publishes in download/index.json), unpacked to zig-x86_64-windows-0.15.2/ or zig-x86_64-linux-0.15.2/.

  python tools/linux-cross/fetch_zig.py            (the host's zig: 88 MB on Windows, 54 MB on Linux)
On Windows then: python tools/linux-cross/prepare-linux-sysroot.py and prepare-opus.py (Ubuntu 24.04 headers and libraries, each package checked
against the archive's own SHA-256)."""
import hashlib, io, os, sys, tarfile, urllib.request, zipfile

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

if __name__ == '__main__':
    dest = os.path.join(HERE, NAME)
    if os.path.isfile(os.path.join(dest, EXE)): raise SystemExit(f'already there: {dest}')
    cache = os.path.join(HERE, CACHE)
    data = open(cache, 'rb').read() if os.path.isfile(cache) else None
    if not data or hashlib.sha256(data).hexdigest() != SHA:
        print(f'downloading {URL} ({SIZE})', flush=True)
        with urllib.request.urlopen(URL, timeout=300) as r: data = r.read()
        if hashlib.sha256(data).hexdigest() != SHA: raise SystemExit('the download is damaged (SHA-256 differs)')
        open(cache, 'wb').write(data)
    if sys.argv[1:] == ['--download-only']:
        # A cancellable prefetch may leave an incomplete cache (rechecked above),
        # but must never leave a partially installed compiler.
        raise SystemExit(0)
    if WINDOWS: zipfile.ZipFile(io.BytesIO(data)).extractall(HERE)
    else:
        with tarfile.open(fileobj=io.BytesIO(data), mode='r:xz') as t:
            if sys.version_info >= (3, 12): t.extractall(HERE, filter='data')
            else: t.extractall(HERE)
    print(f'zig in {dest}')
