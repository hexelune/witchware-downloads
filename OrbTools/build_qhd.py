"""Rebuild the generic Windows renderer, leaving the installed game untouched."""
import os
from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1] / "Liftoff-Dev"
os.chdir(root)
sys.path.insert(0, str(root))
gcc = root / "gcc/Library/bin"
compiler = gcc / "x86_64-w64-mingw32-gcc.exe"
os.environ["PATH"] = os.pathsep.join([str(gcc), str(root / "games/toolchain/vulkan-bin"), os.environ["PATH"]])
os.environ["VULKAN_SDK"] = str(root / "runtime/edenvk/deps/vulkan-headers")
tmp = root / "build/temp"
tmp.mkdir(exist_ok=True, parents=True)
for k in ("TEMP", "TMP", "TMPDIR"):
    os.environ[k] = str(tmp)
import switchrecomp as sw
from tools import build_nvn as nvn

def build():
    # Keep the original CPU instruction set and normal FP semantics. Use a
    # separate object directory so previous -O2 objects cannot sneak back in.
    flags = "-O3 -flto=6 -fno-strict-aliasing -mtune=generic"
    out = root / "build/qhd-pads"
    out.mkdir(exist_ok=True, parents=True)
    nvn.INC[nvn.INC.index("-I" + nvn.OUT)] = "-I" + str(out)
    nvn.OUT = str(out)
    os.environ["RT_EXTRA"] = flags
    nvn.AR = "x86_64-w64-mingw32-gcc-ar"
    # GCC quotes spaces in dependency paths. A whitespace-only parser can
    # silently accept obsolete objects when the game folder contains spaces.
    mode = os.getenv("ORBITALS_PGO", "")
    if mode not in ("", "train", "use", "core"):
        raise ValueError("ORBITALS_PGO must be train, use or core")
    selected = {"vk_replay.c", "vk_mem.c", "vk_tex.c"}
    if mode=="core":
        selected.discard("vk_tex.c")  # texture worker has a different graph from the training capture
    def feedback(src):
        # Keep identical absolute object names for GCC's two phases and
        # never let the normal incremental build reuse training objects.
        stage = root / "build" / "renderer-feedback"
        stage.mkdir(parents=True, exist_ok=True)
        obj = stage / (Path(src).stem + ".o")
        data = obj.with_suffix(".gcda")
        if mode == "train":
            if data.exists():
                raise RuntimeError("Archive the previous training profile before starting: "+str(data))
            opts = ["-fprofile-generate", "-fprofile-update=atomic"] if Path(src).name in selected else ["-DORBITALS_TRAIN_RENDERER"]
        else:
            if not data.exists() or data.stat().st_size < 128:
                raise RuntimeError("Missing or incomplete profile: "+str(data))
            opts = ["-fprofile-use", "-fprofile-correction", "-fprofile-partial-training",
                    "-Werror=missing-profile", "-Werror=coverage-mismatch"]
        cmd=[nvn.CC, "-std=gnu17", *[x for x in nvn.CF if x!="-w"], *nvn.INC,
             *flags.split(), *opts, "-c", src, "-o", str(obj)]
        p=subprocess.run(cmd,capture_output=True,text=True)
        if p.returncode: return str(obj), str(src)+" : "+p.stderr[-3000:]
        print("PGO", mode, obj)
        return str(obj),None
    original = nvn.compile1
    def checked(src):
        if mode and (Path(src).name in selected or (mode=="train" and Path(src).name=="gfx_vk.c")):
            return feedback(src)
        obj = out / (os.path.relpath(src,nvn.N).replace(os.sep,"_").replace(".","_")+".o")
        deps = obj.with_suffix(".d")
        if obj.is_file() and deps.is_file():
            lines = deps.read_text(errors="replace").replace("\\\n"," ").replace("\\ ","\0")
            files = [Path(name.replace("\0"," ")) for name in lines.split()[1:]]
            if any(not f.is_file() or f.stat().st_mtime_ns>obj.stat().st_mtime_ns for f in [Path(src),*files]):
                deps.unlink()
        return original(src)
    nvn.compile1 = checked
    nvn.main()
    # Use the individual objects for LTO even if a stale archive index from
    # a previous GCC/binutils installation could not see their symbols.
    objects = [s.strip('"') for s in (out / "objs.rsp").read_text().splitlines()]
    dest = out / "runtime_win64_win32.exe"
    run = sw.run_cc
    def link(cmd, cc, **kw):
        lib = str(root / "build/nvn/libnvn.a")
        if lib in cmd:
            i = cmd.index(lib)
            cmd[i:i+1] = objects
        else:
            # A fresh portable install comes with the renderer binary, not a
            # build/nvn archive. Put C++ sources before the static libraries.
            i = cmd.index("-lstdc++")
            cmd[i:i] = ["-DSWR_HAVE_NVN",*objects,"-lbcrypt","-luuid"]
        if mode == "train":
            cmd.append("-lgcov")
        return run(cmd, cc, **kw)
    sw.run_cc = link
    sw.build_runtime(str(compiler),str(dest),True,"win32",print)
    subprocess.run([sys.executable,"-B","switchrecomp.py","--check-runtime",str(dest)], check=True)
    assert b"NXRT_VK_DESC_FAST" in dest.read_bytes()
    print("Validated",dest)

if __name__ == "__main__":
    build()
