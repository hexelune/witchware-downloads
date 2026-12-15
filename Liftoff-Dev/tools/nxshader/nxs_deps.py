#!/usr/bin/env python3
# SwitchRecomp - Copyright 2026 MZ Labs
# Licensed under the GNU Affero General Public License v3.0, see LICENSE.txt and NOTICE.txt.
# Forks and derived works have to keep the credit to SwitchRecomp by MZ Labs and the startup screen.
"""nxs_deps: the programs shader preparation needs on Linux (SteamOS included), in a private folder, without administrator rights.

  nxs_deps.py --dest DIR [--offline]

  dotnet   .NET runtime 10.0.15, linux-x64 (Microsoft, builds.dotnet.microsoft.com): runs the shader translator  -> DIR/dotnet10
  spirv    SPIRV-Tools 2026.4 (conda-forge linux-64): spirv-val, spirv-opt and libSPIRV-Tools-shared            -> DIR/spirv-tools
  zig      Zig 0.15.2, x86_64-linux (the Zig project's wheel on PyPI, else ziglang.org): its bundled clang compiles the archive
           decoder (nxs_kraken)                                                                                  -> DIR/zig

Downloads are pinned to SHA-256 and kept under DIR/_downloads. Installed components are reused across kit updates.
--only accepts a comma-separated subset of dotnet, spirv and zig. --offline uses only installed components and cached downloads.

One JSON object per line on stdout: {"phase": "deps", "component": ..., "status": kept|downloading|installed} then
{"phase": "deps_ready", "dotnet": ..., "spirv_tools": ..., "cxx": ...} or {"phase": "error", ...}."""
from pathlib import Path

import argparse, hashlib, io, json, os, platform, shutil, sys, tarfile, tempfile, zipfile

from nxs_fetch import publish_download, verified_download

PKGS = {   # name: (url, algorithm, digest, size)
    'dotnet': ('https://builds.dotnet.microsoft.com/dotnet/Runtime/10.0.15/dotnet-runtime-10.0.15-linux-x64.tar.gz', 'sha256',
               '6fd6f9029008e0985271f3bd285de9efe249e38438cd2ea431e3f8a5b2420815', 36659264),
    'spirv': ('https://conda.anaconda.org/conda-forge/linux-64/spirv-tools-2026.4-h7148c6a_2.conda', 'sha256',
              'e8791349946b2c98ffa5cc67cf1525931e066aef8a01800d6f7c151444a3f052', 2433353),
    'zig': ('https://ziglang.org/download/0.15.2/zig-x86_64-linux-0.15.2.tar.xz', 'sha256',
            '02aa270f183da276e5b5920b1dac44a63f1a49e55050ebde3aecc9eb82f93239', 53733924),
}
# SPIRV-Tools uses $ORIGIN/../lib. Keep its C++ runtime there so it can also run on hosts with older GCC libraries.
SPIRV_LIBS = {
    'libstdcxx': ('https://conda.anaconda.org/conda-forge/linux-64/libstdcxx-15.2.0-h934c35e_20.conda', 'sha256',
                  'b5eadda8fb0df262f0d424c4a0c8c1c8d65d904ce622f07936c793ea1b8a39d9', 5857690),
    'libgcc': ('https://conda.anaconda.org/conda-forge/linux-64/libgcc-15.2.0-he0feb66_20.conda', 'sha256',
               'e3b7bb287d1685b15781a6d9e3408d6ddaff23f5a1d0d6c0140619dd3950fe72', 1041122),
}
LAYOUT = {
    'dotnet': ('dotnet10', ('dotnet', 'shared/Microsoft.NETCore.App/10.0.15/libcoreclr.so')),
    'spirv': ('spirv-tools', ('bin/spirv-val', 'bin/spirv-opt', 'lib/libSPIRV-Tools-shared.so',
                              'lib/libSPIRV-Tools-opt.so', 'lib/libSPIRV-Tools.so', 'lib/libstdc++.so.6', 'lib/libgcc_s.so.1')),
    'zig': ('zig', ('zig', 'lib/std/std.zig')),
}
# The same Zig 0.15.2 as the Zig project's Python wheel on PyPI (ziglang): served by PyPI's CDN, tried first (ziglang.org served ~110 KB/s
# to a Steam Deck: 8 min for the tarball); the tarball is the fallback
ALT = {
    'zig': ('https://files.pythonhosted.org/packages/db/81/f9f5c7fd68d80b8edff2a641a1c95ac4125356387d298374227040b8e1e8/'
            'ziglang-0.15.2-py3-none-manylinux_2_12_x86_64.manylinux2010_x86_64.musllinux_1_1_x86_64.whl', 'sha256',
            '806316453d1ede7174ed3fefb8e5348154629089c3bb5fe812dfd0e172fac130', 93508126),
}


def emit(phase, **fields):
    print(json.dumps({'phase': phase, **fields}), flush=True)


def digest(data, algorithm):
    return hashlib.new(algorithm, data).hexdigest()


def fetch(name, dest, offline, table=PKGS):
    url, algo, want, _ = table[name]
    path = os.path.join(dest, '_downloads', url.rsplit('/', 1)[-1])
    if os.path.isfile(path):
        with open(path, 'rb') as archive:
            data = archive.read()
        if digest(data, algo) == want: return data
    if offline: raise RuntimeError(f'{name} is not in {dest} and --offline was given')
    data = verified_download(url, name, algo, want, timeout=90,
                             progress=lambda status: emit('deps', component=name, status=status),
                             retry_message='Check your connection and retry.')
    publish_download(path, data)
    return data


def unpack_tar(data, mode, out, strip=False):
    with tarfile.open(fileobj=io.BytesIO(data), mode=mode) as archive:
        members = None
        if strip:   # Zig's tarball contains a single top-level directory.
            members = (member.replace(name=member.name.split('/', 1)[1]) for member in archive if '/' in member.name)
        archive.extractall(out, members=members, filter='data')


def unzstd(data, cache, offline):
    try:
        from compression import zstd
    except ImportError:
        sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
        from launcher import nup_codec

        def check_cache():
            if offline and not any(cache.glob(f'backports_zstd-{nup_codec.VERSION}-cp{sys.version_info.major}{sys.version_info.minor}-*')):
                raise RuntimeError('The Zstandard decoder is missing from the offline download cache.')

        zstd = nup_codec.load_zstd(cache, check_cache)
    return zstd.decompress(data)


def unpack_wheel(data, out):
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        for info in archive.infolist():
            if info.is_dir() or not info.filename.startswith('ziglang/'):
                continue
            path = info.filename.removeprefix('ziglang/')
            if path.startswith('/') or '..' in path.split('/'):
                continue
            dst = out / path
            dst.parent.mkdir(parents=True, exist_ok=True)
            dst.write_bytes(archive.read(info))
            if info.external_attr >> 16 & 0o111:
                dst.chmod(0o755)


def unpack_conda(data, out, cache, offline, prefixes):
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        payload = next(n for n in archive.namelist() if n.startswith('pkg-') and n.endswith('.tar.zst'))
        with tarfile.open(fileobj=io.BytesIO(unzstd(archive.read(payload), cache, offline))) as tar:
            tar.extractall(out, members=(m for m in tar if m.name.startswith(prefixes)), filter='data')


def install(name, dest, out, offline):
    if name == 'zig':
        try:
            unpack_wheel(fetch(name, dest, offline, ALT), out)
        except (OSError, RuntimeError, zipfile.BadZipFile) as error:
            emit('deps', component=name, status='alternative failed', error=str(error)[:200])
        else:
            return ALT[name][2]
    data = fetch(name, dest, offline)
    if name == 'dotnet':
        unpack_tar(data, 'r:gz', out)
    elif name == 'zig':
        unpack_tar(data, 'r:xz', out, strip=True)
    else:
        cache = dest / '_downloads'
        unpack_conda(data, out, cache, offline, ('bin/', 'lib/libSPIRV-Tools'))
        for library, prefixes in (('libstdcxx', ('lib/libstdc++.so.6',)), ('libgcc', ('lib/libgcc_s.so.1',))):
            unpack_conda(fetch(library, dest, offline, SPIRV_LIBS), out, cache, offline, prefixes)
    return PKGS[name][2]


def ensure(dest, offline=False, components=tuple(LAYOUT)):
    dest = Path(dest)
    dest.mkdir(parents=True, exist_ok=True)
    record = dest / 'VERSIONS.json'
    try:
        rec = json.loads(record.read_text())
    except (OSError, ValueError):
        rec = {}
    if not isinstance(rec, dict):
        rec = {}
    for name in components:
        folder, probes = LAYOUT[name]
        out = dest / folder
        wants = {PKGS[name][2], ALT[name][2]} if name in ALT else {PKGS[name][2]}
        if (rec.get(name) in wants and all((out / probe).is_file() for probe in probes)
                and (name != 'spirv' or all(rec.get(lib) == pkg[2] for lib, pkg in SPIRV_LIBS.items()))):
            emit('deps', component=name, status='kept')
            continue
        with tempfile.TemporaryDirectory(prefix=f'.{name}-', dir=dest) as work:
            stage = Path(work) / folder
            stage.mkdir()
            rec[name] = install(name, dest, stage, offline)
            for probe in probes:
                if not (stage / probe).is_file():
                    raise RuntimeError(f'{name} did not unpack as expected ({probe} missing)')
            if out.is_dir():
                shutil.rmtree(out)
            stage.rename(out)
        if name == 'spirv':
            rec.update({lib: pkg[2] for lib, pkg in SPIRV_LIBS.items()})
        publish_download(record, json.dumps(rec, indent=1).encode())
        emit('deps', component=name, status='installed')
    paths = {'dotnet': ('dotnet', 'dotnet10/dotnet'), 'spirv': ('spirv_tools', 'spirv-tools/bin'), 'zig': ('cxx', 'zig/zig')}
    return {paths[name][0]: str(dest / paths[name][1]) for name in components}


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--dest', required=True, type=Path)
    ap.add_argument('--offline', action='store_true')
    ap.add_argument('--only', default=','.join(LAYOUT))
    a = ap.parse_args(argv)
    components = tuple(dict.fromkeys(name.strip() for name in a.only.split(',')))
    if any(name not in LAYOUT for name in components):
        ap.error('--only accepts dotnet, spirv and zig')
    try:
        if not sys.platform.startswith('linux') or platform.machine().lower() not in ('x86_64', 'amd64'):
            raise RuntimeError('The local shader tools require Linux x86-64.')
        import fcntl
        dest = a.dest.resolve()
        dest.mkdir(parents=True, exist_ok=True)
        with (dest / '.lock').open('a+b') as lock:
            fcntl.flock(lock.fileno(), fcntl.LOCK_EX)
            ready = ensure(dest, a.offline, components)
        emit('deps_ready', **ready)
        return 0
    except (OSError, RuntimeError, ValueError, tarfile.TarError, zipfile.BadZipFile) as error:
        emit('error', error=str(error)[:400]); return 1


if __name__ == '__main__':
    sys.exit(main())
