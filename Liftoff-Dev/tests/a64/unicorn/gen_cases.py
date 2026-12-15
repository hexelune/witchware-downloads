# SwitchRecomp - Copyright 2026 MZ Labs
# Licensed under the GNU Affero General Public License v3.0, see LICENSE.txt and NOTICE.txt.
# Forks and derived works have to keep the credit to SwitchRecomp by MZ Labs and the startup screen.
"""Random AArch64 words run on Unicorn (qemu's CPU), and through a64.py's C: python gen_cases.py ROOT OUTDIR SEED COUNT [simd|int] [FPCR]
simd: op0 x111 (scalar FP and AdvSIMD), int: op0 x101 (data processing, register). Writes OUTDIR/gen.c: the C of every case, the inputs and what the CPU left."""
import sys, random, struct, importlib.util
from unicorn import Uc, UcError, UC_ARCH_ARM64, UC_MODE_ARM
from unicorn.arm64_const import *
root, out, seed, count = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4]); group = sys.argv[5] if len(sys.argv) > 5 else 'simd'
fpcr = int(sys.argv[6], 0) if len(sys.argv) > 6 else 0
sp = importlib.util.spec_from_file_location('a64', root + '/a64.py'); a = importlib.util.module_from_spec(sp); sp.loader.exec_module(a)
rng = random.Random(seed)
F32 = [0, 0x80000000, 0x3F800000, 0xBF800000, 0x7F800000, 0xFF800000, 0x7FC00000, 0xFFC00000, 0x7F800001, 0x7FA00000, 1, 0x80000001,
       0x7F7FFFFF, 0x00800000, 0x007FFFFF, 0x3F000000, 0x40490FDB, 0x4B000000, 0x4F000000, 0xCF000000, 0x4F800000, 0x3EFFFFFF, 0x3FC00000]
F64 = [0, 1 << 63, 0x3FF0000000000000, 0xBFF0000000000000, 0x7FF0000000000000, 0xFFF0000000000000, 0x7FF8000000000000, 0x7FF0000000000001,
       1, 0x7FEFFFFFFFFFFFFF, 0x0010000000000000, 0x41E0000000000000, 0xC1E0000000000000, 0x43E0000000000000, 0x3FE0000000000000]
def lane32():
    k = rng.random()
    if k < .25: return rng.choice(F32) ^ (rng.getrandbits(1) << 31 if rng.random() < .3 else 0)
    if k < .55: return struct.unpack('<I', struct.pack('<f', rng.choice([1, -1]) * rng.randrange(0, 2000) / rng.choice([1, 2, 4, 8, 16, 3, 10])))[0]
    if k < .7: return rng.choice([0, 1, 2, 0xFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0x8000, 0x7FFF, 0x80, 0x7F, rng.randrange(256)])
    return rng.getrandbits(32)
def vreg():
    if rng.random() < .3:
        def l64():
            k = rng.random()
            if k < .3: return rng.choice(F64)
            if k < .7: return struct.unpack('<Q', struct.pack('<d', rng.choice([1, -1]) * rng.randrange(0, 100000) / rng.choice([1, 2, 4, 3, 7])))[0]
            return rng.getrandbits(64)
        return l64() | (l64() << 64)
    v = 0
    for i in range(4): v |= lane32() << (32 * i)
    return v
def xreg():
    k = rng.random()
    if k < .3: return rng.choice([0, 1, 2, 63, 64, 0xFFFFFFFF, 0x80000000, 0x7FFFFFFF, (1 << 64) - 1, 1 << 63, (1 << 63) - 1, rng.randrange(256)])
    return rng.getrandbits(64)
def rand_word():
    while True:
        w = rng.getrandbits(32)
        if group == 'simd':
            if (w >> 25) & 7 == 7: return w
        elif group == 'mem':
            if (w >> 25) & 5 == 4 and not ((w >> 27) & 7 == 3 and (w >> 24) & 3 == 0):   # loads and stores, no literal loads
                w = (w & ~(0x1F << 5)) | (rng.randrange(16) << 5)                       # base register x0..x15
                rt, rn_, rt2 = w & 31, (w >> 5) & 31, (w >> 10) & 31
                if (w >> 27) & 7 == 5:   # pairs: Rt == Rt2 for a load, and a written-back base equal to a register, are CONSTRAINED UNPREDICTABLE
                    if (w >> 22) & 1 and rt == rt2: continue
                    if (w >> 23) & 3 in (1, 3) and rn_ != 31 and rn_ in (rt, rt2): continue
                if (w >> 27) & 7 == 7 and (w >> 24) & 3 == 0 and (w >> 21) & 1 == 0 and (w >> 10) & 3 in (1, 3) and rn_ != 31 and rn_ == rt: continue
                if (w >> 27) & 7 == 7 and (w >> 24) & 3 == 1: w = (w & ~(0xFFF << 10)) | (rng.randrange(0, 24) << 10)   # unsigned offset: stay in the window
                return w
        else:
            if (w >> 25) & 7 == 5: return w   # data processing (register)
mu = Uc(UC_ARCH_ARM64, UC_MODE_ARM); BASE = 0x10000
mu.mem_map(BASE, 0x1000); DATA = 0x100000; mu.mem_map(DATA, 0x1000); WIN = (0x300, 0xD00)
mu.reg_write(UC_ARM64_REG_CPACR_EL1, 0x300000)
XR = [UC_ARM64_REG_X0 + i for i in range(29)] + [UC_ARM64_REG_X29, UC_ARM64_REG_X30, UC_ARM64_REG_SP]
QR = [UC_ARM64_REG_Q0 + i for i in range(32)]
cases = []; tried = 0
while len(cases) < count and tried < count * 400:
    tried += 1
    w = rand_word()
    try: c = a.emit_static(w, 0x1000)
    except Exception: continue
    if not isinstance(c, str) or 'UNDEF' in c and 'swr_simd' not in c: continue
    if group != 'mem' and ('M[' in c or 'mem' in c or 'c->pc' in c): continue
    if 'c->pc' in c: continue
    xs = [xreg() for _ in range(31)] + [rng.getrandbits(60) << 4]; vs = [vreg() for _ in range(32)]; nzcv = rng.getrandbits(4) << 28
    mu.mem_write(BASE, struct.pack('<I', w))
    mem_in = bytes(rng.getrandbits(8) for _ in range(WIN[1] - WIN[0])) if group == 'mem' else b''
    if group == 'mem':
        rn = (w >> 5) & 31
        if rn < 31: xs[rn] = DATA + 0x800
        else: xs[31] = DATA + 0x800
        xs = [x if (i == rn or x > 0xFFFF or True) else x for i, x in enumerate(xs)]
        mu.mem_write(DATA, bytes(0x1000)); mu.mem_write(DATA + WIN[0], mem_in)
    if group == 'mem':
        rn = (w >> 5) & 31
        xs = [(x & 0x3F) if i != rn and i != 31 and rng.random() < .8 else x for i, x in enumerate(xs)]
        if rn < 31: xs[rn] = DATA + 0x800
        else: xs[31] = DATA + 0x800
    for r, v in zip(XR, xs): mu.reg_write(r, v)
    for r, v in zip(QR, vs): mu.reg_write(r, v)
    mu.reg_write(UC_ARM64_REG_NZCV, nzcv); mu.reg_write(UC_ARM64_REG_FPCR, fpcr); mu.reg_write(UC_ARM64_REG_FPSR, 0)
    try: mu.emu_start(BASE, BASE + 4, count=1)
    except UcError: continue
    if mu.reg_read(UC_ARM64_REG_PC) != BASE + 4: continue
    xo = [mu.reg_read(r) for r in XR]; vo = [mu.reg_read(r) for r in QR]; no = mu.reg_read(UC_ARM64_REG_NZCV); qc = (mu.reg_read(UC_ARM64_REG_FPSR) >> 27) & 1
    mem_out = bytes(mu.mem_read(DATA + WIN[0], WIN[1] - WIN[0])) if group == 'mem' else b''
    cases.append((w, c, xs, vs, nzcv, xo, vo, no, qc, mem_in, mem_out))
g = open(out + '/gen.c', 'w')
g.write('#include "cpu.h"\nstatic int undef_hit;\n#define UNDEF() (undef_hit=1)\n')
for i, cs in enumerate(cases): g.write('static void g%d(CPU* c, u8* M){ (void)M; %s }\n' % (i, cs[1]))
g.write('typedef void (*G)(CPU*,u8*); static G GF[] = {' + ','.join('g%d' % i for i in range(len(cases))) + '};\n')
def q(v): return '{0x%xULL,0x%xULL}' % (v & ((1 << 64) - 1), v >> 64)
MW = WIN[1] - WIN[0] if group == 'mem' else 1
g.write('typedef struct { u32 w; u64 x[32]; u64 v[32][2]; u32 nzcv; u64 xo[32]; u64 vo[32][2]; u32 no, qc; u8 mi[%d], mo[%d]; } Case;' % (MW, MW) + chr(10))
g.write('#define WIN_LO %d' % WIN[0] + chr(10) + '#define WIN_N %d' % MW + chr(10) + '#define DATA_BASE 0x%x' % DATA + chr(10) + '#define HAVE_MEM %d' % (group == 'mem') + chr(10) + 'static const Case K[] = {' + chr(10))
def hexb(b): return ','.join('%d' % x for x in b) if b else '0'
for w, c, xs, vs, nzcv, xo, vo, no, qc, mi, mo in cases:
    g.write('{0x%08x,{%s},{%s},0x%x,{%s},{%s},0x%x,%d,{%s},{%s}},' % (w, ','.join('0x%xULL' % x for x in xs), ','.join(q(v) for v in vs), nzcv,
            ','.join('0x%xULL' % x for x in xo), ','.join(q(v) for v in vo), no, qc, hexb(mi), hexb(mo)) + chr(10))
g.write('};' + chr(10) + 'static const int NK=%d; static const u32 FPCR=0x%x;' % (len(cases), fpcr) + chr(10))
print(len(cases), 'cases from', tried, 'words')
