# Orbitals PC Recomp launcher

A desktop launcher in Python and Tk for Windows and Linux: installation from your own game files, saves, graphics settings and bug
reports. Its title card, logotype and icon are its own drawings (`tools/launcher_art`), without art of the game. The `launcher/` folder
holds the interface, the local operations and the tests.

## Start

From the repository root, with Python 3.12 or later and Tk.

**Windows**: double-click `Orbitals-Launcher.bat` (it finds a suitable Python and opens the launcher without a console window, or offers
to install Python 3.13 with winget), or:

```powershell
python -B -m launcher
```

`pythonw -B -m launcher` opens the same window without a console. The data folder needs a local NTFS volume (it uses junctions). Python can
live anywhere; it does not have to be next to the Orbitals build. The Python that `Install.bat` downloads for the recompiler has no Tk
and cannot run the launcher.

**Linux x86-64**: double-click `Orbitals-Launcher.desktop` (or `Orbitals-Launcher.sh`) in the file manager. The archive
downloads a verified local Python with Tk if needed. The AppImage includes it. Setup downloads and verifies the local shader tools
and uses Zig when GCC is unavailable. `./Orbitals-Launcher.sh --menu` adds a launcher entry after asking. Some file managers ask once whether to trust or
run a `.desktop` file or a script. From a terminal:

```sh
python3 -B -m tkinter     # checks that Tk works (Debian / Ubuntu: the python3-tk package)
python3 -B -m launcher
```

On the Steam Deck, use the desktop mode with Python and Tk available for the installation (choosing a folder opens the system's own
dialog). **TOOLS → Add to Steam** then starts the launcher from Gaming Mode.

A controller drives the launcher (SDL3, SDL2 or XInput): the directions choose, A takes, B goes back, the shoulders change the settings'
tab and Start plays. Only while its window is in front and no game runs. **General → Controller in the launcher** turns it off;
*Automatic* leaves it off on the Deck's desktop, where Steam Input already turns the controls into keys and a mouse.

`--game-dir` selects a local build explicitly. `--data-dir` uses another folder for saves and reports. By default the launcher keeps
its data in `%LOCALAPPDATA%/OrbitalsLauncher` on Windows, and in `$XDG_DATA_HOME/orbitals-launcher` or `~/.local/share/orbitals-launcher`
on Linux.

To keep profiles, saves and the shader cache with the launcher, create an empty `portable.txt` alongside the launcher scripts or
the AppImage. Liftoff then uses `portable-data/` beside it. On first start it offers to copy your existing data. The original profiles
and saves stay in their previous folder. Paths inside the kit stay relative to it. `--data-dir`, RecompLauncher and Quiver retain
their own data folders.

## Install and play

1. **GAME FILES** (Windows and Linux x86-64). Choose a `.nup` v1 archive containing the base game with the 1.0.5 update, or choose the
   folder extracted from your copy with `exefs/` and `romfs/` with 1.0.5 applied. From v0.1.7 only game update 1.0.5 is supported; the base
   game 1.0.0 is refused (stay on v0.1.6 for it), and saves are kept because they belong to the profile. Use `games/Orbitals` or choose an empty or new installation folder. An existing complete
   installation can be selected in place. Keep the ExeFS/RomFS source folder if you use the folder method. From a NUP with bundled
   updates or DLC, Liftoff verifies the base package and extracts its ExeFS and RomFS. Setup leaves the bundled updates and DLC out.
   To compare this with a folder install, use the base package's ExeFS and RomFS without applying an update.
   Keep enough free space for the base game and the build.
   **Stop** during NUP extraction removes the temporary extraction and lets you start the import again.
   Windows setup downloads and verifies the build tools. Linux setup uses the dependencies in
   [BUILDING.md](../BUILDING.md#linux--steam-deck). The page shows progress and offers **Try again** on failure. Build output goes to
   `games/setup.log`. Once recompilation starts, let it finish before closing the launcher.
2. Or **Select an existing installation folder** containing `Orbitals.exe` and `Orbitals_code.dll` on Windows, or `Orbitals` and
   `Orbitals_code.so` on Linux. If you moved the game and its ExeFS or RomFS link is broken, Liftoff asks for the original extracted
   game folder and reconnects the missing links. This reuses the already compiled game.
3. **Play**. *READY* means the expected layout is there; the rendering itself depends on the build, its dependencies and the
   GPU driver.

### Updating an installation

Open the new kit and select the existing installation in **Game Files** if Liftoff has not already found it. **Check installed
code** identifies a **Quick update** or **Recompilation required** before you start. With a matching build fingerprint, Liftoff
installs the bundled runtime and tools in the selected folder and reuses the compiled game module. A rebuild uses the same
installation folder and reuses compatible objects from its local build cache.

The update is staged and checked before it is applied. **Game Files → Restore previous version** restores the last runtime
and code pair after a successful update, and an interrupted publication is recovered automatically. The game data, saves,
profiles, settings and shader cache stay in their existing locations.

An installation from a release before fingerprints were introduced needs one rebuild. In particular, 0.1.6 also changes
generated calls to the TV resolution parser so the runtime hook can intercept them. That hook requires the regenerated code.

RecompLauncher can run the same check through the manifest's `--prepare` command, which reports the chosen path in its progress
output. Quiver's manifest-based `--play` opens Liftoff when it needs to offer an update. A compiler is unnecessary for a quick
update on Steam Deck. Rebuilding on the Deck requires the Linux build tools described in BUILDING.md.

The title screen's menu holds the pages. A card on its left says what needs you, one thing at a time: a failure with what can be done
about it, a new version, a game compiled by an older one, shaders not prepared. The chips under it (game, shaders) and the
controllers' line lead to their pages. The arrow keys reach all of it, and F11 makes the window full screen.

The first session translates the game's shaders while it runs: the picture can pause for a few seconds, mostly behind loading screens
(KNOWN_ISSUES.md). Later sessions use the cache, which the launcher keeps per game build (seeded once from the game folder's own cache).
If `control.nacp` is available, the launcher shows the game's version; otherwise the ExeFS build id. The release and commit of the
runtime come from the first lines of its log, once a session has run.

## External launchers

**Testing a runtime.** Run `python -m launcher --runtime-override /path/to/runtime` to use a compatible test build for that launcher session.
Liftoff checks it against the existing recompiled module and copies it into each game session. The installed runtime stays in place.

**RecompLauncher.** Easy Setup accepts a `.nup` containing the base game and the 1.0.5 update, or a folder with both applied from your own copy.
It builds the game locally and can prepare the shaders. Enable **Compile with Clang** to use it when the game code needs to be built.
Keep the source folder in place for folder-based setups. A NUP setup keeps its
extracted game data in the installation. Play uses Liftoff's profiles in the frontend's data directory. Button layout, TV resolution,
and ultrawide overrides apply to the current session. RecompLauncher handles updates. [RecompLauncher setup guide](https://github.com/elripalda/RecompLauncher/blob/main/docs/DEVELOPERS.md#prepare-your-own-setup-step)

**Quiver.** When Quiver applies the kit's play manifest, the first Play opens Liftoff. Set up game update 1.0.5 in Liftoff. Subsequent Play
starts the selected installation with the session settings from Quiver. If Quiver asks for the
executable, choose `Orbitals-Launcher.bat` on Windows, `Orbitals-Launcher.sh` in the Linux archive or the Linux AppImage. On versions
of Quiver that launch the entry point directly, such as Quiver 4.0 beta.9, add the launcher as a local program and press Play inside
Liftoff. [Quiver launch options](https://github.com/tgeorgiadis/quiver-launcher/releases)

In Liftoff, choose **GCC** or **Clang** under **Game-code compiler** before pressing **Install**. GCC is the default. Liftoff downloads
Zig for Clang on first use. A Linux source build still needs GCC to build the runtime itself when the kit has no compatible prebuilt runtime.

## Saves and settings

The runtime finds `Orbitals_data/save` from its executable's path, so each session runs from a launch folder where that path points to
the launcher's saves. ExeFS and RomFS are linked read-only; the original installation is never written.

**SAVES** backs them up, imports and exports them. To continue a game played from another build, use **Import or restore** with its
`Orbitals_data/save`; a restore keeps the previous save in `backups/`. Earlier versions of the launcher kept profiles, each with its own
saves and settings: if you made several, **Saves in use** chooses which one plays.

A setting is saved as soon as it is changed and applies at the next launch; what the selected one does stands beside the rows.
The arrow keys go through the rows and change their values, Ctrl+Tab goes through the tabs, and clicking a value lists all of them.
A dot marks a value that is not the default. While the game runs the rows are read-only: its own PC settings apply, and are read
when it closes.

In **Graphics**, choose **High** for the game's TV profile, **Low** for its handheld profile, or **Custom** to choose an internal 3D
resolution from 960×540 to 1920×1080. The game draws the HUD at 1080p. Set the physical output size in **Windowed** mode. **Borderless**
uses the monitor's desktop resolution. The same tab sets upscaling, VSync and frame rate. **30 (async replay)** keeps the 30 FPS cap
with replay on a separate thread. It reduced cinematic slowdown under CPU contention in the Windows test. Settings
apply at the next launch. See GRAPHICS_SETTINGS.md for the measurements. **General** contains the volume, the title
screen's animation, the issues URL and the check for updates at start. Under **Diagnostics**, turn off **GPU write-back comparison**
to compare write-backs on the CPU at the next launch.
On Windows, **F1 → 3D resolution (this session)** changes the actual scene resolution while the game is running.

## Controls

The **Controls** tab scans connected controllers with the game's input backend. Use **Scan** after connecting or replacing a
controller. Orbitals also detects hot-plugged controllers during play.

The keyboard remains available with a controller connected. Choose **Player 2** for local co-op with a controller as Player 1
and keyboard and mouse as Player 2. If Player 1's controller is absent, the keyboard and mouse control Player 1.

Choose **Mouse + IJKL** to enable the mouse camera at launch. **F2** toggles the mouse during a session. Left and right click
control ZR and ZL. WASD moves the left stick, and IJKL can move the right stick. **Game default** and a blank speed use the runtime's
INI settings.

## Tools

**Desktop shortcut** (on Linux, **Application menu**) adds the launcher with its icon. On Windows the launcher has an identity of its own,
so the taskbar shows its icon, and a pin starts `Orbitals-Launcher.pyw`.

Exit Steam completely before using **Add to Steam**. The launcher is added as a non-Steam game for every Steam user of the PC, with
library images using the launcher's title card. Existing shortcuts and custom images are kept. Beside `shortcuts.vdf`,
`shortcuts.vdf.before-orbitals` keeps the original list and `shortcuts.vdf.previous-orbitals` keeps the list before the latest edit.
Part of it is from [mkw-recomp](https://github.com/adriadam10/mkw-recomp) (MIT, `LICENSE_mkw-recomp.txt`).

## Report a problem

1. **TOOLS → Report a problem**: choose the category, describe the steps to reproduce.
2. Choose what to include, then **Preview**. Logs go through a filter that masks recognised local paths, some secrets, e-mail addresses
   and public IP addresses. Check them before posting. Saves are off by default; each save file must be chosen explicitly and is
   included as a binary copy.
3. **Create the ZIP**. The output folder also holds `issue.md`; **Copy the text** is in the preview.
4. **GitHub issues** opens the configured issues page, where you can attach the ZIP you checked. Use **All releases** in Tools to
   browse private previews with your signed-in GitHub account. **Check now** there checks the latest public stable release through GitHub's API.

```text
Orbitals-BugReport-<timestamp>.zip
  README.txt
  issue.md
  manifest.json
  logs/
    Orbitals.log, console.log, threads.txt, crash.log, exit.json
    launcher.log, launcher.log.1
  system/
    system_info.json, gpu_info.json, build_info.json
  config/
    settings.json
  saves/
    <type>/<selected GVAS file>
```

The contents depend on the boxes ticked and the files available. The manifest lists every file with its size and SHA-256, and the
requested items that were missing. `gpu_info.json` comes from `vulkaninfo --summary` when that command exists; the release, commit and
Vulkan device also come from the game log. The 24 MB limit leaves a margin under
[GitHub's attachment limit](https://docs.github.com/en/get-started/writing-on-github/working-with-advanced-formatting/attaching-files).
Reports are never sent automatically.

## Drawings and typefaces

`tools/launcher_art/render.py` draws the icon, the logotype and the Steam images again (it needs Pillow and the Dela Gothic One font, SIL
Open Font License). `launcher/paint.py` draws the bars, the screentone and the small shapes while the launcher runs, at the screen's
scale. Barlow and Barlow Condensed (SIL Open Font License, `assets/fonts/OFL.txt`) are loaded for the launcher only: nothing is installed.

## Tests and distribution

```text
python -B -m unittest discover -s launcher/tests -v
python -B -m launcher.tests.shots OUT --size 880x650 --dpi 144
```

The second line writes a picture of every page (it needs Pillow).

The launcher runs from source with the standard library and Tk. The tests cover detection, preparation, the isolation of saves, restores,
launch errors, graphics settings (including values saved by the earlier French interface), the update check, the installer step
parsing, stopping a job, the Steam shortcut and the reports, and every page of the window at its minimum size. The launcher was checked with the Windows runtime. The Linux x86-64 package can be tested using the
[the README](../README.md#getting-started).

The audit also looked at the installation and save handling of [Hookshot-rs](https://github.com/dazemc/Hookshot-rs) and
[mkw-recomp](https://github.com/adriadam10/mkw-recomp/blob/main/tools/prepare/README.md).
