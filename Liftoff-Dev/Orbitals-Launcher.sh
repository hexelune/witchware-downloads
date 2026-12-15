#!/usr/bin/env bash
# Orbitals PC Recomp launcher for Linux. Use a suitable system Python or download the same pinned
# Python distributed in the AppImage into the user's cache. --menu adds a desktop entry after asking.
here="$(cd -- "$(dirname -- "$(readlink -f "${BASH_SOURCE[0]}")")" && pwd)"
cd "$here" || exit 1

say() {   # a message in a window when there is no terminal
  if command -v kdialog >/dev/null 2>&1; then kdialog --title "Orbitals PC Recomp" --error "$1"
  elif command -v zenity >/dev/null 2>&1; then zenity --error --title="Orbitals PC Recomp" --width=480 --text="$1"
  elif command -v notify-send >/dev/null 2>&1; then notify-send "Orbitals PC Recomp" "$1"
  else echo "$1" >&2; fi
}
ask() {
  if command -v kdialog >/dev/null 2>&1; then kdialog --title "Orbitals PC Recomp" --yesno "$1"
  elif command -v zenity >/dev/null 2>&1; then zenity --question --title="Orbitals PC Recomp" --width=480 --text="$1"
  else return 1; fi
}

if [[ "${1:-}" == "--menu" ]]; then
  target="${XDG_DATA_HOME:-$HOME/.local/share}/applications/orbitals-pc-recomp.desktop"
  if ask "Add Orbitals PC Recomp to the application menu?

$target
(it starts $here/Orbitals-Launcher.sh)"; then
    mkdir -p "$(dirname "$target")"
    cat > "$target" <<EOF
[Desktop Entry]
Type=Application
Name=Orbitals PC Recomp
Comment=Launcher: install from your own game files, profiles, graphics settings, bug reports
Exec="$here/Orbitals-Launcher.sh"
Path=$here
Icon=$here/launcher/assets/orbitals-icon.png
Terminal=false
Categories=Game;
EOF
    chmod +x "$target"
  fi
  exit 0
fi

headless=0
check='import sys, tkinter; assert sys.version_info >= (3, 12); tkinter.Tcl()'
if [[ "${1:-}" == "--prepare" ]] ||
   [[ "${1:-}" == "--play" && ( "${RECOMPLAUNCHER:-}" != 1 || -n "${RECOMPLAUNCHER_VERSION:-}" ) ]]; then
  headless=1
  check='import sys; assert sys.version_info >= (3, 12)'
fi

py=""
for c in python3.14 python3.13 python3.12 python3; do
  if command -v "$c" >/dev/null 2>&1 && "$c" -c "$check" >/dev/null 2>&1; then
    py="$c"; break
  fi
done
if [[ -z "$py" ]]; then
  source "$here/tools/release/linux-python.sh" || exit 1
  cache="${XDG_CACHE_HOME:-$HOME/.cache}/orbitals-launcher"
  python_dir="$cache/$ORBITALS_PYTHON_SHA"
  py="$python_dir/bin/python3"
  if [[ ! -x "$py" ]]; then
    echo "Downloading the local Python runtime..." >&2
    if ! (mkdir -p -- "$cache" &&
          work="$(mktemp -d "$cache/.python.XXXXXXXX")" &&
          trap 'rm -rf -- "$work"' EXIT &&
          curl -fsSL --retry 3 --connect-timeout 20 -o "$work/python.tar.gz" "$ORBITALS_PYTHON_URL" &&
          sha256sum -c --quiet <<< "$ORBITALS_PYTHON_SHA  $work/python.tar.gz" &&
          tar -xzf "$work/python.tar.gz" -C "$work" &&
          [[ -x "$work/python/bin/python3" ]] &&
          { mv -T -- "$work/python" "$python_dir" || [[ -x "$py" ]]; }); then
      say "Could not set up the local Python runtime. Check your internet connection and try again."
      exit 1
    fi
  fi
  if ! "$py" -c "$check" >/dev/null 2>&1; then
    say "The local Python runtime could not start. See BUILDING.md for the supported Linux systems."
    exit 1
  fi
fi
if [[ "$headless" == 1 ]]; then
  exec "$py" -B -m launcher "$@"
fi
mkdir -p "${XDG_STATE_HOME:-$HOME/.local/state}/orbitals-launcher"
exec "$py" -B -m launcher "$@" 2>>"${XDG_STATE_HOME:-$HOME/.local/state}/orbitals-launcher/stderr.log"
