#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 2 || $# -gt 3 ]]; then
    echo "Usage: bash tools/build-orbitals-linux.sh GAME_DATA OUT_DIR [JOBS]" >&2
    exit 2
fi

game_data="$(realpath -- "$1")"
out_dir="$(realpath -m "$2")"
jobs="${3:-$(nproc)}"
python="${ORBITALS_PYTHON:-python3}"
echo '[1/5] Checking the Linux build tools and your game files'
if [[ ! -f "$game_data/exefs/main" || ! -f "$game_data/exefs/main.npdm" || ! -d "$game_data/romfs" ]]; then
    echo "GAME_DATA must contain exefs/main, exefs/main.npdm and romfs/ from your local copy." >&2
    exit 2
fi
cc=gcc
if [[ "${ORBITALS_CLANG:-}" == 1 ]]; then
    # the game's code with Clang (zig cc, downloaded once and checked): 2-3 times faster than GCC, the same speed in game
    if ! command -v "$python" >/dev/null; then
        echo 'Python 3 is required. See BUILDING.md.' >&2
        exit 2
    fi
    cc="${ORBITALS_ZIG:-$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)/tools/linux-cross/zig-x86_64-linux-0.15.2/zig}"
    if [[ ! -x "$cc" ]]; then
        echo 'Downloading Clang (zig 0.15.2, 54 MB, checked)'
        "$python" -B "$(dirname -- "${BASH_SOURCE[0]}")/linux-cross/fetch_zig.py"
    fi
    [[ -x "$cc" ]] || { echo 'Clang could not be set up.' >&2; exit 2; }
elif ! command -v "$python" >/dev/null || ! command -v gcc >/dev/null; then
    echo 'Python 3 and GCC are required. See BUILDING.md.' >&2
    exit 2
fi

repo="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo"
echo '[2/5] Preparing the links to your game data'
data_dir="$out_dir/Orbitals_data"
mkdir -p -- "$data_dir"
for name in exefs romfs; do
    target="$data_dir/$name"
    source="$(realpath -- "$game_data/$name")"
    if [[ -L "$target" ]]; then
        if [[ "$(realpath -- "$target")" != "$source" ]]; then
            echo "$target points to a different copy. Choose a fresh installation folder." >&2
            exit 2
        fi
    elif [[ ! -e "$target" ]]; then
        ln -s -- "$source" "$target"
    fi
done

runtime="$repo/bin/runtime_linux_x11"
if [[ -x "$runtime" ]] && "$python" -B switchrecomp.py --check-runtime "$runtime"; then
    echo '[3/5] Using the Linux runtime included in the archive'
else
    echo '[3/5] Building the Vulkan layer and Linux runtime'
    "$python" -B tools/build_nvn.py --linux --jobs "$jobs"
    "$python" -B switchrecomp.py --build-runtime --target linux --backend x11 --cc gcc
fi

echo '[4/5] Recompiling your copy of Orbitals'
ulimit -n "$(ulimit -Hn)" 2>/dev/null || true   # the linker opens every object file (about 1,000) at once; the usual soft limit is 1024
compile_args=("$game_data" --out Orbitals --outdir "$out_dir" --runtime "$runtime" --target linux --backend x11 --cc "$cc" --jobs "$jobs")
if [[ -n "${ORBITALS_OBJECT_CACHE:-}" ]]; then compile_args+=(--object-cache "$ORBITALS_OBJECT_CACHE"); fi
if [[ "${ORBITALS_NO_COPY_DATA:-}" == 1 ]]; then compile_args+=(--no-copy-data); fi
if "$python" -B switchrecomp.py "${compile_args[@]}" --check-module; then
    if ! cmp -s -- "$runtime" "$out_dir/Orbitals"; then
        install -m 755 -- "$runtime" "$out_dir/Orbitals"
    fi
else
    "$python" -B switchrecomp.py "${compile_args[@]}"
fi
echo "[5/5] Ready to play from $out_dir"
