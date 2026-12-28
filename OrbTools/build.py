"""Rebuild Hex3lune's Witchware.exe from the source bundle. No personal game data is used."""
import hashlib
import fnmatch
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

BASE = Path(__file__).resolve().parents[1]
TOOLS = BASE / "OrbTools"
KIT = BASE / "Liftoff-Dev"
REV = "14ef48e6addbe94bae40d94cbd8b6317398f0689"
# Use a reviewed source tree. No working-directory scans or staged files.
EXTRA_SOURCES = {"runtime/atelier_keys.inc", "runtime/atelier_panel.inc", "runtime/nvn/vk/vk_sequence.inc", "runtime/nvn/vk/vk_multi.inc",
                 "runtime/nvn/vk/vk_tex_worker.inc"}
OMIT = (".github/*", "docs/images/*", "README.md")  # upstream screenshot gallery
SOURCES = ("maintenance.py", "Service.cs", "level.py", "six_levels.py", "build.py", "build_qhd.py", "bridge.py", "fps.py", "OrbitalsPC.cs", "README-RU.txt",
           "HexTheme.cs", "FpsView.cs", "Activation.cs", "ActivationWindow.cs", "Advisor.cs", "IncidentBook.cs", "Library.cs", "DiscordRpc.cs", "WitchPresence.cs", "InputProfiles.cs", "ControlsDesk.cs", "BindingDesk.cs", "GameOptions.cs", "InstallProgress.cs", "Recovery.cs", "Resume.cs", "art/hex3lune.png",
           "art/discord/witchware.ico", "art/discord/witchware.png", "art/orbitals-cover.png", "art/guide.bgra",
           "Atmosphere.cs", "WitchPixels.cs", "AtelierInput.cs", "Adventures.cs", "ReleaseDesk.cs", "CompactUpdate.cs", "SelfUpdate.cs", "DesktopShortcut.cs", "GameLocations.cs", "relocate.py",
           "Uninstall.cs", "uninstall.py", "nup_choice.py", "mods.py", "ModDesk.cs", "SaveDesk.cs",
           "PadDrawing.cs", "Keycaps.cs", "art/atelier.bgra", "art/desktop.bgra", "pad_art.py", "art/xbox_l.bgra", "art/xbox_r.bgra",
           "kit-files.txt", "app.manifest", "test_pair.py", "check.py", "presence.py", "chapters.py", "game_status.py", "game_health.py", "effects.py",
           "incident_scan.py", "incident_network.py", "incident_store.py", "incident_watch.py",
           "DiscordLaunch.cs", "RoomGuide.cs", "virtual_lan.py", "VirtualLanHost.cs", "VirtualLanPackets.cs", "VirtualLanAdapter.cs", "redist/LICENSE-wintun.txt",
           "internet.py", "rtc.py", "ice_select.py", "sdp_code.py", "direct_room.py", "iroh_room.py", "rtc/LICENSE", "rtc/share/licenses/libjuice.txt",
           "rtc/share/licenses/libsrtp.txt", "rtc/share/licenses/OpenSSL.txt",
           "rtc/share/licenses/usrsctp.txt", "redist/COPYING-ooz.txt","redist/NOTICE.txt")

COMPONENTS = {
    "redist/wintun.dll": "e5da8447dc2c320edc0fc52fa01885c103de8c118481f683643cacc3220dafce",
    "redist/iroh-1.2.0-py3-none-win_amd64.whl": "1eedafeb906f57d4252b69379673b039894e28a35bbb9b54ddfdcae83411cfa5",
    "redist/binutils_impl_win-64-2.46.1-default_ha84baeb_103.conda": "4f165824588d2600d202efc14727a5360f75508134a58b12943104f4731c696f",
    "redist/binutils_win-64-2.46.1-default_hd1c8def_103.conda": "85a13f3a1d16b771cdf39715470789eb43981f2900ea5b4bbb0ef90b5301f2e3",
    "redist/gcc-impl.wwpack": "e08e8259ff2cbb0b8cce6afd7af009ef02f0ddd660b363a9157eb55e1f499117",
    "redist/gcc_win-64-16.2.0-h5d11a75_2.conda": "11175ab515a5c7285d1cc91c48727dfb82785d7e8bcf8094b2600a0c415ecba8",
    "redist/gendef-v12.0.0.r1.ggdc42231f0-he1bec0e_2.conda": "ab5e10c99bff6ed9482c7293e2d8231d494756f81bebddfc42109c9d47c64385",
    "redist/glslang-16.6.0-h8fa7867_0.conda": "048f538b07594cc717a14517191a81cb1d3825fdde9c573d132c158b26d15806",
    "redist/gxx_impl_win-64-16.2.0-hdbe55fc_7.conda": "a9ee571df9ca3ec7ac8ec85916a12615e7c5ab0740d17f930abfb8730528935c",
    "redist/ld_impl_win-64-2.46.1-default_hfd38196_103.conda": "4d84eaf3073ccc3935777e73d5508770c370d62279c1af261118cc91c5d55b73",
    "redist/libgcc-16.2.0-h110b43a_7.conda": "59feb6d16cba13a70f22dae70a44670eb2cc45e652e9a34a014814c2ca871132",
    "redist/libgcc-devel_win-64-16.2.0-h254a5e0_107.conda": "ff9a753514d9632ce9ab55e6872c875d15fea24514b999c9078df0151d6a26db",
    "redist/libstdcxx-16.2.0-hae5796f_7.conda": "5984f81dcb289446fb3cdb0117c0680bded57eaa98da193f705400ec94fc71ae",
    "redist/libstdcxx-devel_win-64-16.2.0-h230208c_107.conda": "1345b0c9187a7900370e2078b3568b6444d1c8de241f5d5a97e110fdc2a5f14a",
    "redist/libwinpthread-12.0.0.r4.gg4f2fc60ca-h57928b3_10.conda": "0fccf2d17026255b6e10ace1f191d0a2a18f2d65088fd02430be17c701f8ffe0",
    "redist/libzlib-1.3.2-hfd05255_3.conda": "0629c2cc0404d3bb29d6baa7b4ba62da80797015e86de050db81ea5a07050527",
    "redist/m2-conda-epoch-20250515-0_x86_64.conda": "51e9214548f177db9c3fe70424e3774c95bf19cd69e0e56e83abe2e393228ba1",
    "redist/m2w64-sysroot_win-64-12.0.0.r4.gg4f2fc60ca-hd8ed1ab_10.conda": "fb0ffe6b3c25189038c29abbd1fac2522d87fe2775a09e5f5088e5542dc3309b",
    "redist/mingw-w64-ucrt-x86_64-crt-git-12.0.0.r4.gg4f2fc60ca-hd8ed1ab_10.conda": "de3e42149b498c16bfb485b7729f4ca0fe392be576a2a10ff702d661799b1df3",
    "redist/mingw-w64-ucrt-x86_64-headers-git-12.0.0.r4.gg4f2fc60ca-hd8ed1ab_10.conda": "1add86481f35163215e7076e6f06f22aa9f1f9345a5fff5cb07bc846c13fbec7",
    "redist/mingw-w64-ucrt-x86_64-windows-default-manifest-6.4-he206cdd_7.conda": "5b0df4e0ba8487ffd59f60c34c5dbb9e001ecd2c5d2c66ba88eada40bfa3ecb8",
    "redist/mingw-w64-ucrt-x86_64-winpthreads-git-12.0.0.r4.gg4f2fc60ca-hd8ed1ab_10.conda": "828abb111286940473c4c665fc8ab300d28920f5af83b32295e8bf2256a8f342",
    "redist/zig.zip.xz": "eeb0f4b8fe145171d20b2a9b17bf05c5bc739ffd39ae6730fa0dc91ea26bb166",
    "redist/zstd-1.5.7-h534d264_7.conda": "ca7daae4f218a11fab82cc2857f0ea518ec3f46acec60490485347a4c22c6b3e",
    "rtc/bin/datachannel.dll": "2c80edaf1900e09d62a8cc71c5495f91c2a2b4606565a49b4c0c248ddf5bf2bc",
    "redist/python.nupkg": "7cd9d07aec975212344dc6f7e45019378cf6775dd564181e269010a1eddaaec7",
    "redist/kraken.cpp": "20c48a30db54efa7681f8c9c674f2a16f081373872d033885a6fdf244b9cff01",
    "redist/dotnet-runtime-10.0.15-win-x64.zip": "c9f219ad2ec570478f4b1950ae56f88a48e76cabba75e7f54764a1d8a9009e87",
    "redist/SDL3-3.4.16-win32-x64.zip": "4217944b4e51457af4a59c82d883f8443b3e65964b2acd8943484c492756c4b6",
    "redist/spirv-tools-2026.4-h49e36cd_2.conda": "933e40fe9ca887a63ef742260f0ed801cda317354806504d864764a4ed9749e1",
    "redist/vc_redist.x64.exe": "7aca0477c32519e54d888102ecf02495c8c05f83d61858a73bf75958ddc29835"
}


def git(*args):
    return subprocess.check_output(["git", "-C", str(KIT), *args]).decode("utf-8").strip()


def public_paths(paths):
    exclusions = list(OMIT)
    exclusions.extend(line.strip() for line in
        (KIT / "tools/release/public_exclude.txt").read_text(encoding="utf-8").splitlines()
        if line.strip() and not line.lstrip().startswith("#"))
    return sorted(name for name in paths if not any(
        fnmatch.fnmatchcase(name, mask) for mask in exclusions))


def audit_file(name, path):
    from tools.release import audit_rules
    data = path.read_bytes()
    reason = audit_rules.name_reason(name, data)
    if reason:
        raise ValueError(f"{name}: {reason}")
    # The upstream audit treats even a private network mask as a machine IP.
    # Only the standard subnet and the two synthetic unit-test addresses qualify.
    local_examples = {"tools/native_lan/orbitals_lobby.py": (b"0.0/16",),
                      "tests/native_lan/test_lobby.py": (b"17.5", b"19.255")}
    for suffix in local_examples.get(name, ()):
        data = data.replace(b'"192.168.' + suffix + b'"', b'"EXAMPLE"')
    if audit_rules.text_reasons(name, data):
        raise ValueError(f"Review private data before packaging: {name}")


def activity_data(path):
    """Fixed local catalog for the launcher, including pre-install activities."""
    import presence
    rows = []
    footer = presence._episode_text()
    for key in presence._TEXT:
        activity = presence._activity(key)["args"]["activity"]
        title, goal = footer.get(key, ("", ""))
        rows.append("\t".join((key, activity["details"], activity.get("state", ""), activity["name"],
                               str(activity["type"]), "Orbitals · " + title if title else "", goal)))
    path.write_text("\n".join(rows), encoding="utf-8")


def write_components(z, root, components):
    """Emit contiguous, reproducible local headers and data for compact updates."""
    start = z.fp.tell()
    for name, expected in sorted(components.items()):
        data = (root / name).read_bytes()
        if hashlib.sha256(data).hexdigest() != expected:
            raise ValueError(f"Unverified dependency {name}")
        # A clean checkout can have different file times, attributes and order.
        info = zipfile.ZipInfo("OrbTools/" + name, date_time=(1980, 1, 1, 0, 0, 0))
        info.create_system = 3
        info.external_attr = 0o100644 << 16
        z.writestr(info, data, compress_type=zipfile.ZIP_STORED)
    return start, z.fp.tell() - start


def finish_kit(archive, start, length):
    """Hash the serialized bytes, excluding the manifest and central directory."""
    import maintenance
    if not (0 <= start < 10**10 and 0 < length < 10**10):
        raise ValueError("Invalid component block bounds")
    digest = hashlib.sha256()
    with archive.open("rb") as stream:
        stream.seek(start)
        remaining = length
        while remaining:
            chunk = stream.read(min(remaining, 1024 * 1024))
            if not chunk:
                raise ValueError("Truncated component block")
            digest.update(chunk)
            remaining -= len(chunk)
    # On Windows ZipInfo.from_file retains a native path in orig_filename.
    # Validate the actual names from the serialized central directory.
    with zipfile.ZipFile(archive, "a", zipfile.ZIP_DEFLATED, compresslevel=5) as z:
        maintenance.add_manifest(z)
        if z.getinfo(maintenance.MANIFEST).header_offset != start + length:
            raise ValueError("Component block must end at the manifest header")
        z.comment = f"WWPACK1:{start:010d}:{length:010d}:{digest.hexdigest()}".encode("ascii")


def main():
    sys.path.insert(0, str(KIT))
    listing = TOOLS / "kit-files.txt"
    if (KIT / ".git").exists():
        changed = set(git("diff","--name-only","HEAD").splitlines())
        if git("rev-parse", "HEAD") != REV or changed - {"runtime/plat.c","runtime/mem.c",
                "runtime/main.c", "runtime/lan_link.h", "runtime/lan_link.c", "runtime/nvn/vk/vk_ctl.c",
                "runtime/nvn/vk/vk_page_cooling.h", "tests/test_page_cooling.c",
                "runtime/audio.c", "runtime/audio.h", "runtime/audio_queue.h", "runtime/svc_core.c", "runtime/svc_hid.c", "runtime/settings_win32.inc", "runtime/settings_choices.h",
                "tools/native_lan/launch.py", "tools/native_lan/orbitals_lobby.py", "tests/native_lan/harness.c", "tests/native_lan/test_lobby.py",
                "tool/get_deps.py", "tools/bootstrap-python.ps1", "tools/nxshader/nxs_kraken.py",
                "tools/release/setup-windows.ps1", "tools/linux-cross/fetch_zig.py", "tools/nxshader/nxs_prepare.py",
                "switchrecomp.py", "launcher/tests/test_code_update.py",
                "tools/nxshader/pipeline_seeds/d6efcc0a51c1c792e1a83d986077ce97.tsv",
                "launcher/core.py", "launcher/nup.py", "launcher/tests/test_nup.py",
                "runtime/nvn/vk/vk_dev.c", "runtime/nvn/vk/vk_internal.h",
                "runtime/nvn/vk/vk_shader.c", "runtime/nvn/vk/vk_shader.h",
                "runtime/nvn/vk/vk_submit.c", "runtime/nvn/vk/vk_submit.h", "runtime/nvn/vk/vk_sequence.inc", "runtime/nvn/vk/vk_multi.inc", "runtime/nvn/vk/vk_tex_worker.inc",
                "runtime/nvn/vk/vk_present.c", "runtime/nvn/vk/vk_defer.c", "runtime/svc_fs.c",
                "runtime/nvn/gfx/nvn_dirty.h", "runtime/nvn/gfx/nvn_dirty.c", "runtime/nvn/gfx/nvn_texio.c",
                "runtime/nvn/s2tex/s2tex.c", "runtime/nvn/hle_nvn.c",
                "runtime/gamepad_win32.h", "runtime/gamepad_win32.c",
                "runtime/atelier_keys.inc", "runtime/atelier_panel.inc", "runtime/backend_win32.c", "runtime/orbitals_buttons.h", "runtime/orbitals_buttons.c",
                "runtime/orbitals_buttons_internal.h", "runtime/nvn/vk/vk_tex.c", "runtime/nvn/vk/vk_tex.h",
                "runtime/nvn/vk/gfx_vk.c", "runtime/nvn/vk/vk_mem.c", "runtime/nvn/vk/vk_mem.h", "runtime/nvn/vk/vk_replay.c", "docs/BUTTON_LAYOUT.md"}:
            raise SystemExit("Expected Liftoff-Dev " + REV + " plus the Windows compatibility changes.")
        paths = git("-c", "core.quotepath=false", "ls-tree", "-r", "--name-only", REV).splitlines()
        paths = public_paths(set(paths) | EXTRA_SOURCES)
        listing.write_text("\n".join(paths) + "\n", encoding="utf-8")
    paths = listing.read_text(encoding="utf-8").splitlines()
    if paths != public_paths(set(paths)) or not EXTRA_SOURCES.issubset(paths):
        raise ValueError("Check kit-files.txt for excluded, duplicate or missing files.")
    compiler = Path(os.environ["SystemRoot"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with tempfile.TemporaryDirectory(dir=TOOLS) as temp:
        # Both drawings come from the source, without external assets.
        plate = Path(temp) / "plate.exe"
        subprocess.run([compiler, "/nologo", "/platform:x64", "/optimize+", "/codepage:65001",
                        "/define:PLANET_PLATE", "/out:"+str(plate), "/reference:System.Drawing.dll",
                        TOOLS/"WitchPixels.cs"], check=True)
        subprocess.run([plate, TOOLS / "art/hex3lune.png"], check=True)
        draw = Path(temp) / "draw.exe"
        subprocess.run([compiler, "/nologo", "/platform:x64", "/optimize+", "/out:"+str(draw),
                        "/reference:System.Drawing.dll", TOOLS/"PadDrawing.cs", TOOLS/"Keycaps.cs"], check=True)
        subprocess.run([draw, TOOLS / "art"], check=True)
        archive = Path(temp) / "kit.zip"
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=5) as z:
            for name in paths:
                path = (KIT / name).resolve(strict=True)
                if (not path.is_relative_to(KIT) or path.suffix.lower() in (".nup", ".nca", ".xci", ".exe")
                        or name.split("/")[0] in ("build", "games", "python", "gcc", "portable-data", ".git")
                        or "Orbitals_code" in name):
                    raise ValueError(name)
                audit_file(name, path)
                z.write(path, "Liftoff-Dev/" + name)
            runtime = KIT / "bin/runtime_win64_win32.exe"
            if not runtime.is_file():
                raise FileNotFoundError("Prepare bin/runtime_win64_win32.exe before creating the installer.")
            subprocess.run([sys.executable, "-B", "switchrecomp.py",
                            "--check-runtime", str(runtime)], cwd=KIT, check=True)
            data = runtime.read_bytes()
            if not all(token in data for token in (b"left a Windows mapping",b"SWR_LAN_WAIT_WORLD",
                                                   b"NXRT_VK_DESC_FAST", b"SWR_BUTTON_LAYOUT", b"pad art: loaded",
                                                   b"NXRT_VK_FLICKER", b"NXRT_VK_DEFER_FAST",
                                                   b"NXRT_VK_DESC_STREAM", b"NXRT_VK_TEX_REVISION",
                                                   b"range_revision:", b"SWR_ROMFS_READAHEAD",
                                                   b"NXRT_VK_BIND_PAGES", b"NXRT_VK_STAGING_CACHED",
                                                   b"dynamic buffer image:", b"SWR_INPUT_POLL_HZ",
                                                   b"pad_deadzone_left", b"pad_deadzone_right", b"pad_rumble_percent", b"pad_xinput",
                                                   b"replay_plan", b"NXRT_VK_DRAW_CACHE",
                                                   b"acquire_pace", b"NXRT_VK_TEX_DIRECT", b"NXRT_VK_MIP_REUSE",
                                                   b"NXRT_VK_SEQUENCE", b"NXRT_VK_TARGET_WAKE",
                                                   b"NXRT_VK_BIND_PLAN", b"NXRT_VK_MEM_PLAN",
                                                   b"NXRT_VK_FENCE_SLOTS", b"SWR_PC_PROFILE", b"NXRT_VK_SUBMIT_WAKE",
                                                   b"NXRT_VK_PARALLEL", b"NXRT_VK_UPLOAD_QUEUE")):
                raise ValueError("Rebuild the Windows runtime with the included changes.")
            if (b"NXRT_VK_TEX_WORKER" not in data or b"NXRT_VK_MULTI" not in data
                    or b"NXRT_VK_TEXIO_LEVEL" not in data or b"texio_test enabled" in data
                    or b"PGO: renderer profile dumped" in data):
                raise ValueError("Rebuild the release renderer before packaging.")
            if b"desktop art: loaded key" not in data or b"QA INPUT ONLY" in data or b"SWR_TEST_PAD1" in data or b"Orbitals SDL virtual fixture" in data:
                raise ValueError("A controller test runtime must not be distributed.")
            z.write(runtime,"Liftoff-Dev/bin/runtime_win64_win32.exe")
            for name in SOURCES:
                audit_file("OrbTools/" + name, TOOLS / name)
                z.write(TOOLS / name, "OrbTools/" + name)
            # Keep the byte-identical compiler block reusable by beta.16.
            # The optional room runtime ships separately inside the same verified kit.
            room = {k:v for k,v in COMPONENTS.items() if k.endswith(".whl") or k=="redist/wintun.dll"}
            write_components(z, TOOLS, room)
            start, length = write_components(z, TOOLS, {k:v for k,v in COMPONENTS.items() if k not in room})
        finish_kit(archive, start, length)
        examples = Path(temp) / "Activities.tsv"
        activity_data(examples)
        compile_launcher(compiler,archive,examples,BASE / "Hex3lune's Witchware.exe")

def compile_launcher(compiler,archive,examples,output,repack=True):
        assets=BASE/'components'
        ico = TOOLS / "art/discord/witchware.ico"
        command = [compiler, "/nologo", "/target:winexe", "/platform:x64", "/optimize+",
                        "/codepage:65001", "/out:" + str(output), "/win32icon:" + str(ico),
                        "/win32manifest:" + str(TOOLS / "app.manifest"),
                        "/resource:" + str(TOOLS / "redist/wintun.dll") + ",WitchWare.Wintun.dll",
                        str(TOOLS / "DiscordLaunch.cs"),str(TOOLS / "RoomGuide.cs"),str(TOOLS / "VirtualLanHost.cs"), str(TOOLS / "VirtualLanAdapter.cs"), str(TOOLS / "VirtualLanPackets.cs"),
                        "/resource:" + str(archive) + ",Kit.zip", "/reference:System.IO.Compression.dll", "/reference:System.Security.dll",
                        "/reference:System.Windows.Forms.dll", "/reference:System.Web.Extensions.dll", "/reference:System.Drawing.dll",
                        "/resource:" + str(TOOLS / "art/discord/witchware.png") + ",Witchware.png",
                        "/resource:" + str(TOOLS / "art/orbitals-cover.png") + ",OrbitalsCover.png",
                        "/resource:" + str(TOOLS / "art/guide.bgra") + ",Guide.bgra",
                        "/resource:" + str(examples) + ",Activities.tsv",
                        str(TOOLS / "OrbitalsPC.cs"), str(TOOLS / "Library.cs"), str(TOOLS / "DiscordRpc.cs"), str(TOOLS / "WitchPresence.cs"),
                        str(TOOLS / "HexTheme.cs"), str(TOOLS / "FpsView.cs"), str(TOOLS / "Activation.cs"), str(TOOLS / "ActivationWindow.cs"), str(TOOLS / "Advisor.cs"), str(TOOLS / "IncidentBook.cs"), str(TOOLS / "InstallProgress.cs"), str(TOOLS / "Service.cs"),
                        str(TOOLS / "Resume.cs"),str(TOOLS / "Recovery.cs"),
                        str(TOOLS / "Atmosphere.cs"), str(TOOLS / "WitchPixels.cs"), str(TOOLS / "AtelierInput.cs"),
                        str(TOOLS / "ReleaseDesk.cs"),str(TOOLS / "CompactUpdate.cs"),str(TOOLS / "SelfUpdate.cs"),str(TOOLS / "DesktopShortcut.cs"),str(TOOLS / "GameLocations.cs"),str(TOOLS / "Adventures.cs"), str(TOOLS / "InputProfiles.cs"),str(TOOLS / "ControlsDesk.cs"),str(TOOLS / "BindingDesk.cs"),str(TOOLS / "GameOptions.cs"),
                        str(TOOLS / "Uninstall.cs"),str(TOOLS / "ModDesk.cs"),str(TOOLS / "SaveDesk.cs")]
        command += ['/resource:'+str(TOOLS/'ArmyOfTwo.files')+',ArmyOfTwo.files']+['/resource:'+str(assets/name)+','+name for name in ('ArmyRuntime.files','ArmyRuntime.zip')] + [
            "/resource:" + str(assets/"ArmyCover.jpg") + ",ArmyCover.jpg",
            "/resource:" + str(assets/"ArmyLogo.png") + ",ArmyLogo.png",
            "/resource:" + str(assets/"ArmyUpdate.bin") + ",ArmyUpdate.bin",
            "/resource:" + str(assets/"ArmyOfTwo.ico") + ",ArmyOfTwo.ico",
            *(str(TOOLS/name) for name in ("ArmyInstall.cs","ArmyWork.cs","ArmyPlay.cs","ArmyDesk.cs","ArmySettings.cs","ArmyModes.cs","ArmyLanHost.cs","ArmyLanPackets.cs"))]
        subprocess.run(command,check=True)
        print(output, output.stat().st_size, hashlib.sha256(output.read_bytes()).hexdigest())



if __name__=="__main__":
    compiler=Path(os.environ["SystemRoot"])/"Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    compile_launcher(compiler,BASE/'components/Kit.zip',BASE/'components/Activities.tsv',BASE/"Hex3lune's Witchware.exe")
