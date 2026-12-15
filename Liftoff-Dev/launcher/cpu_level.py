"""x86-64-v3 (AVX2, FMA, BMI1/2, F16C, MOVBE, LZCNT): a module compiled for it runs ~2-5 % faster on the game thread but stops with an
illegal instruction on a processor or an OS without it. It is only ever chosen in Liftoff (Tools > Performance) where this PC has it,
recorded in the module's manifest (its compile flags), and checked again before every launch and quick update."""
import os
import subprocess
import sys
import tempfile
from functools import lru_cache
from pathlib import Path

LEVEL_FLAG = "-march=x86-64-v3"
LINUX_FLAGS = {"avx", "avx2", "bmi1", "bmi2", "fma", "f16c", "movbe", "abm", "osxsave"}
PROBE = 'int main(void){__builtin_cpu_init();return __builtin_cpu_supports("x86-64-v3")?0:3;}\n'


def linux_supports(cpuinfo=Path("/proc/cpuinfo")):
    """The kernel lists avx/avx2 only when it saves their registers (XSAVE), so the flags cover the OS as well as the CPU."""
    try:
        text = cpuinfo.read_text(encoding="ascii", errors="replace")
    except OSError:
        return False
    for line in text.splitlines():
        if line.startswith("flags"):
            flags = set(line.split(":", 1)[1].split())
            return LINUX_FLAGS <= flags or (LINUX_FLAGS - {"abm"}) <= flags and "lzcnt" in flags
    return False


def probe_supports(cc):
    """libgcc's __builtin_cpu_supports checks CPUID and that the OS enabled the AVX state (XGETBV)."""
    if not cc or not Path(cc).is_file():
        return False
    flags = subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0
    env = dict(os.environ, PATH=str(Path(cc).parent) + os.pathsep + os.environ.get("PATH", ""))
    with tempfile.TemporaryDirectory(prefix="orbitals-cpu-") as tmp:
        src, exe = Path(tmp) / "probe.c", Path(tmp) / ("probe.exe" if os.name == "nt" else "probe")
        src.write_text(PROBE, encoding="ascii")
        try:
            subprocess.run([str(cc), "-O0", str(src), "-o", str(exe)], check=True, capture_output=True, timeout=60,
                           creationflags=flags, env=env)
            return subprocess.run([str(exe)], capture_output=True, timeout=10, creationflags=flags).returncode == 0
        except (OSError, subprocess.SubprocessError):
            return False


@lru_cache(maxsize=1)
def supports_v3():
    from . import core
    if sys.platform.startswith("linux"):
        return linux_supports()
    if core.WINDOWS:
        return probe_supports(core.REPO / "gcc/Library/bin/x86_64-w64-mingw32-gcc.exe")
    return False


def module_flags(manifest):
    """The processor flag a compiled module was built with ([] for the portable baseline)."""
    try:
        compile_flags = manifest["inputs"]["options"]["compile"]
    except (KeyError, TypeError):
        return []
    return [LEVEL_FLAG] if LEVEL_FLAG in compile_flags else []


def module_runs_here(manifest):
    return not module_flags(manifest) or supports_v3()
