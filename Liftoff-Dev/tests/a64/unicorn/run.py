# SwitchRecomp - Copyright 2026 MZ Labs
# Licensed under the GNU Affero General Public License v3.0, see LICENSE.txt and NOTICE.txt.
# Forks and derived works have to keep the credit to SwitchRecomp by MZ Labs and the startup screen.
"""a64.py's C and the helpers of runtime/cpu_helpers.c against qemu's AArch64 (the Unicorn engine), random instructions, no ARM machine needed.
    pip install unicorn
    python tests/a64/unicorn/run.py [--cc gcc] [--seeds 10] [--count 3000] [--group simd|int] [--fpcr 0x01000000]
--fpcr: FZ is bit 24, DN bit 25, the rounding mode 23:22. A mismatch where every differing lane is a NaN on both sides is counted apart: the
sign and payload of a NaN that x86 makes (the default NaN of an invalid scalar FADD/FSUB/FMUL/FDIV is negative there) are known and left alone.
Exit code 1 for any other difference. Known, left alone: FRECPS computed in a double rounds twice now and then (1 ulp), and a result that
FZ flushes only because it is below the smallest normal *before* rounding stays the smallest normal on x86."""
import argparse, os, re, subprocess, sys, tempfile
here = os.path.dirname(os.path.abspath(__file__)); root = os.path.abspath(os.path.join(here, '..', '..', '..'))
ap = argparse.ArgumentParser(); ap.add_argument('--cc', default='gcc'); ap.add_argument('--seeds', type=int, default=10); ap.add_argument('--count', type=int, default=3000)
ap.add_argument('--group', default='simd'); ap.add_argument('--fpcr', default='0'); ap.add_argument('--seed0', type=int, default=1); a = ap.parse_args()
def isnan32(x): return (x >> 23) & 0xFF == 0xFF and x & 0x7FFFFF
def isnan64(x): return (x >> 52) & 0x7FF == 0x7FF and x & 0xFFFFFFFFFFFFF
def nan_only(line):
    m = re.match(r'\w{8} v\d+ got (\w{32}) want (\w{32})', line)
    if not m: return False
    g, w = int(m.group(1), 16), int(m.group(2), 16)
    return (all((g >> (32 * i)) & 0xFFFFFFFF == (w >> (32 * i)) & 0xFFFFFFFF or (isnan32((g >> (32 * i)) & 0xFFFFFFFF) and isnan32((w >> (32 * i)) & 0xFFFFFFFF)) for i in range(4))
            or all((g >> (64 * i)) & (2**64 - 1) == (w >> (64 * i)) & (2**64 - 1) or (isnan64((g >> (64 * i)) & (2**64 - 1)) and isnan64((w >> (64 * i)) & (2**64 - 1))) for i in range(2)))
cases = nans = 0; other = []
with tempfile.TemporaryDirectory() as d:
    exe = os.path.join(d, 'check' + ('.exe' if os.name == 'nt' else ''))
    for seed in range(a.seed0, a.seed0 + a.seeds):
        subprocess.run([sys.executable, '-B', '-I', os.path.join(here, 'gen_cases.py'), root, d, str(seed), str(a.count), a.group, a.fpcr], check=True, stdout=subprocess.DEVNULL)
        subprocess.run([a.cc, '-O1', '-w', '-mcx16', '-I', os.path.join(root, 'runtime'), '-I', d, os.path.join(here, 'main_check.c'), os.path.join(root, 'runtime', 'cpu_helpers.c'), '-o', exe, '-lm'], check=True)
        r = subprocess.run([exe], capture_output=True, text=True); cases += a.count
        for line in r.stdout.splitlines():
            if nan_only(line): nans += 1
            else: other.append('seed %d: %s' % (seed, line[:200]))
print('%d instructions (%s, FPCR %s): %d NaN-only differences, %d others' % (cases, a.group, a.fpcr, nans, len(other)))
for l in other[:30]: print(l)
sys.exit(1 if other else 0)
