"""Read the pinned components from the matching release without executing it."""
from hashlib import sha256
from io import BytesIO
from pathlib import Path
import struct
import sys
import zipfile

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / 'OrbTools'))
from build import COMPONENTS

EXPECTED = {f'OrbTools/{name}': digest for name, digest in COMPONENTS.items() if not name.endswith('.cpp')}
EXPECTED['Liftoff-Dev/bin/runtime_win64_win32.exe'] = '6770fc2d18e6c31d764eba68e8376ee7fe855d4df9d03c011ecda46a3897b381'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/Gommon.dll'] = '1648a882b8986d660e8e0063445c41abb0641fe57edc49143af165c3f00f2bd7'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/Humanizer.dll'] = '2769ed8265b691a5482c72506ed274dc52446fa1641997a8c12c66f5b9263d39'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/Microsoft.IO.RecyclableMemoryStream.dll'] = '631a5fc41df9498d032c0655ebd0e1209430ccffbec55667d89c2566b338ccc0'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/MsgPack.dll'] = 'c7fe37ad67035bffbb634a497847a94496b96de755d42bbce1a3518cac0dd889'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/Ryujinx.Common.dll'] = '387eb6599652dcb0ab4c21781883ba9260fafc9180f721a9de86ea7573ec8c43'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/Ryujinx.Graphics.Shader.dll'] = '8289f2a6757ed3bdd85b0a931499d81417bfd1e41d798de7626e66d495f56aa6'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/Spv.Generator.dll'] = '59895bc161224957f81dab418028ecf582cfce167756fc77d677a80d976c3de4'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/System.CodeDom.dll'] = '5aec78c69334fc1cd1c926f4a9c857260dd2e03ff1739e96def1d68296b86b8b'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/dmsh_xlate'] = '000ac0baf0e4aa352a19365bd2196bc58e1330114278bb2badeb2de6fa2019bd'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_bin/dmsh_xlate.dll'] = '5e66d6e283045e079b042d91368288344d1bcffcfee89d164ed25ff743c399db'
EXPECTED['Liftoff-Dev/tools/nxshader/xlate_host/dmsh_xlate_host.dll'] = 'aa9572758db3beb475603a8cf1f6426413438e883d604dd31289639d26e091b9'
EXPECTED['OrbTools/art/orbitals-cover.png'] = '722fac14e1c2da1d3c4fec1d2063ab07ac28582642ae4bc6746b49668e6f3f28'
EXPECTED['OrbTools/art/xbox_l.bgra'] = '4b0368d2a75fdc601bfef4ab774873091ff2c06190fa821f47768417d58d4368'
EXPECTED['OrbTools/art/xbox_r.bgra'] = '6fb0fc30821f9190d7bb35aa3f7163b62a787fb4515b3a5d94314849e832deb3'
EXPECTED['OrbTools/art/desktop.bgra'] = '60cba9fb79b5bf93f84dfe95b680e311c201fed8c3b08432d856660ad93e3829'
EXPECTED['OrbTools/art/guide.bgra'] = 'a49bb655e81d9591651bf2fd36f18700acf61fe04b321ea38b7894fb290698ba'
KIT_SIZE = 258868681
KIT_SHA = 'c1bfa5afca7b3fe926d5a273c401d52060605eef4c00045274f8fb98b03462b1'


def restore(executable):
    expected, name = (ROOT / 'SHA256SUMS.txt').read_text('ascii').strip().split()
    if name != 'Witchware.exe' or executable.stat().st_size != 316591104:
        raise SystemExit('Use Witchware.exe from the release matching this checkout.')
    data = executable.read_bytes()
    if sha256(data).hexdigest() != expected:
        raise SystemExit('Unexpected release SHA-256.')
    # The .NET resource Kit.zip is stored verbatim, preceded by its 32-bit length.
    offset = data.index(struct.pack('<I', KIT_SIZE) + bytes.fromhex('504b0304')) + 4
    kit = data[offset:offset+KIT_SIZE]
    if sha256(kit).hexdigest() != KIT_SHA:
        raise SystemExit('Unexpected embedded archive.')
    resources = {'Kit.zip': (721860, 258868681, 'c1bfa5afca7b3fe926d5a273c401d52060605eef4c00045274f8fb98b03462b1'), 'Activities.tsv': (262198036, 12029, '22b1067527c1eb9f8810710539051f80c61fb737c50479c66744f714298561e8'), 'ArmyRuntime.zip': (262466516, 49910283, 'f385b9db10404e6bf0cc9fa165ac6092a7f534edf883a2d49ee226b26802b240'), 'ArmyRuntime.files': (262461396, 5109, '441e1327cc40e89ded66c69e13adc90358c2a951554d7df125c92d942afaade8'), 'ArmyCover.jpg': (312376804, 745131, '9475fd00d4e702254fd099b063352e50eb3d1984a5727b11737e8da9f69df643'), 'ArmyLogo.png': (313121940, 513733, '0afab2da19bfb21dda2a0bb5c832c2fd210ae820e7c379b71d197d493f91d88a'), 'ArmyOfTwo.ico': (315827052, 229053, 'cb01f2a385ec96bac9b8241c87cea258361845108f5d52d2690a20ca79e5e6d7'), 'ArmyUpdate.bin': (313635684, 2191360, '2fa93113f524c975ec79d1674c4cdf34600bcaacf6f78b98cb7a290f42c727c9')}
    for name,(offset,length,digest) in resources.items():
        dst = ROOT/'components'/name
        payload = data[offset:offset+length]
        if sha256(payload).hexdigest()!=digest or dst.resolve()!=dst: raise ValueError(name)
        dst.parent.mkdir(exist_ok=True)
        if not dst.exists(): dst.write_bytes(payload)
        if sha256(dst.read_bytes()).hexdigest()!=digest: raise ValueError(name)
    del data
    with zipfile.ZipFile(BytesIO(kit)) as archive:
        EXPECTED['OrbTools/art/atelier.bgra'] = '175b7d66102c2960aaf2de6b1061e679b06718cb6b6140b63fa7f1de0daa06d5'
        for rel, digest in EXPECTED.items():
            dst = ROOT / rel
            payload = archive.read(rel)
            if sha256(payload).hexdigest() != digest or dst.resolve() != dst:
                raise SystemExit(f'Invalid component or destination: {rel}')
            if dst.exists():
                if sha256(dst.read_bytes()).hexdigest() != digest:
                    raise SystemExit(f'Existing local component differs: {rel}')
                continue
            dst.parent.mkdir(parents=True, exist_ok=True)
            with dst.open('xb') as f:
                f.write(payload)
            if sha256(dst.read_bytes()).hexdigest() != digest:
                raise SystemExit(f'Copy verification failed: {rel}')
    print(f'Verified {len(EXPECTED)} components. No game files required.')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        raise SystemExit('Usage: py -3.14 -B restore.py PATH_TO_WITCHWARE_EXE')
    restore(Path(sys.argv[1]).resolve(strict=True))
