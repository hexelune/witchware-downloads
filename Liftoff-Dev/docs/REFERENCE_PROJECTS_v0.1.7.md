# Other Switch 2 recompilations: what they do, and what v0.1.7 took

Studied 2026-11-30 from each project's source, commit history and research notes (clones of the public repositories, not
their READMEs alone). All four are GPL-3.0-or-later (DKB also carries an MIT file for some parts); Orbitals PC Recomp is
AGPL-3.0. Nothing below was copied: the changes Orbitals made are its own code, written after reading how the others
approached the same problem, and each source is credited where an idea came from.

| Project | Game | History read | Shares code with Orbitals? |
|---|---|---|---|
| [DKB Recomp](https://github.com/Lucas-blip-png/dkb-pc-recomp) | Donkey Kong Bananza | 1,939 commits | Same family of design (replay of the game's GPU commands on Vulkan, guest-memory mirrors, write-backs, sliced-pass replay threads), from the TotK recomp lineage. No shared files with Orbitals' runtime. |
| [Longshot / Hookshot](https://github.com/wail-arch/Longshot) | Ocarina of Time (Switch 2) | 1,903 commits | Same design family (C++). Its `nx2` lifter and `gpu/vk` back end are separate code. |
| [HeyListen](https://github.com/Sacrappy/HeyListen) | Ocarina of Time (Switch 2) | 3,434 commits | A fork of Longshot (same first commits), performance-focused. |
| [Project ReLink](https://github.com/pixl27/ProjectReLink) | Ocarina of Time (Switch 2) | 365 commits | Same family as Longshot (shares `nx2`, `host`, `gpu` layout). |

Orbitals' runtime started from SwitchRecomp (MZ Labs) with its own NVN→Vulkan layer; the reference projects solve the same
problems (a static AArch64 → C lift, guest memory mirrored into Vulkan buffers, GPU results written back to guest memory) with
different code. Their measurements are on other games and other engines: they show where to look, not what Orbitals gains.

## By area

**Code generation (AArch64 → C).** Orbitals keeps the guest registers in the `CPU` struct (`c->x[n]`, `c->v[n]`) and calls
`RESTRICT` helpers; vector arithmetic is SSE (`v_fmla32` etc.) with NaN results fixed up as ARM does (`FNAN*`). HeyListen and
Longshot go further, each behind a lift-time switch: guest registers and flags as C locals (six registers, HeyListen
`A64_LOCAL_REGS`/`A64_LOCAL_FLAGS`, ported from Longshot), native floating point in hot functions (`A64_NATIVE_FP`),
a subtraction's V flag folded into one signed compare (`A64_SUB_V`), TBL/EXT as SSSE3. Longshot builds the game for the CPU it
is compiled on (`RX_MARCH`: x86-64-v3 with AVX2/FMA, else v2, else baseline) and fuses FMA/FRECPS/FRSQRTS on v3. These change the
generated module: for Orbitals they belong to an optional optimized recompilation, never to a quick update (the AOT contract and
the build recipe are hashed into each module's manifest). v0.1.7 measured the x86-64-v3 build of the 1.0.5 module (below).

**Guest threads and low-core CPUs.** Longshot makes the game's short sleeps really sleep on PCs with six logical processors or
fewer (`host/hos_thread.c`: a yield loop per sleeping job worker ate the frame threads' CPU). Orbitals already sleeps on a
high-resolution waitable timer (`plat_sleep_ns`), never in a yield loop: nothing to port. DKB records big render passes on four
threads from six logical processors (instead of eight) and caps NVIDIA's boot warm-up threads; Orbitals' replay is one thread
(parallel recording was measured slower on NVIDIA in v0.1.5: `DEVELOPMENT_NOTES.md`). ReLink keeps nn::os mutexes in the game's
own word and takes a host object only after a condition wait (`HOS_MUTEX_FAST`); Orbitals runs the SDK's own user-space mutex
fast path in guest code already.

**GPU → CPU write-backs (Longshot's readback work).** Longshot found that OoT writes tens of MB a frame through the GPU that the
CPU never reads and caps write-backs by size (`RX_VK_WB_MAX_KB`, 45 → 60 FPS in Hyrule Field); HeyListen puts write-backs off
to the frame's end on slow PCIe links (`RX_VK_WB_LAZY`) and copies culling results behind their last writer. Orbitals compares
each dispatch's written range with a snapshot on the GPU (`wb_gpu`) so only changed words come back (~6,000 blocks of 47 MB a
frame in co-op), but the snapshot itself was copied from guest memory by the CPU on the replay thread and crossed PCIe twice.
A contributor's device-memory snapshot (`NXRT_VK_WB_BASE_DEVICE`, already in the tree, off by default) removes that copy. v0.1.7
measured it on game 1.0.5 and turned it on by default on NVIDIA discrete GPUs: no write-back is skipped, so unlike a size cap it
cannot lose a result the CPU reads.

**Vulkan recording, submission and synchronization.** HeyListen's order thread (DECOUPLE) replays on its own thread so the game
thread never waits for recording (+4.7 to +6.2 % in their gate, with two remaining one-frame flashes); DKB's replay threads for
sliced passes help AMD (RX 9070 XT 30 → 39 FPS) and stay off on integrated GPUs. Orbitals already replays on its own thread
(`SWR_ASYNC_SUBMIT`, the 60 FPS mode) and hands long submissions to the GPU every 4 ms (`split_ms`). The AMD Windows command-pool
retention (PR #37) is Orbitals' own and matches DKB's AMD findings.

**Shaders and pipelines.** All four cache translated shaders and driver pipelines; Longshot sizes its preparation pools to the
usable CPUs and keeps translated programs across cache-code changes; ReLink keeps a compute-pipeline cache where the driver is not
NVIDIA's. Orbitals prepares the 23,134 shaders before the first session (v0.1.5) and seeds pipelines at start.

**Build pipeline.** ReLink gates compile jobs on measured memory peaks and compiles cold code with Clang's fast instruction selector;
Longshot builds the game for the local CPU level. Orbitals compiles 948 C files with GCC -O2, one job per ~0.5 GB of RAM, and caches
objects by flags and source hash; v0.1.7's measurements and job policy are in `PERFORMANCE_v0.1.7.md`.
