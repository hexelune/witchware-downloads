"""Decode original lobby controller flipbooks and join icons from a local Orbitals 1.0.5.

Cache format is tightly packed BGRA8, mip 0, no header. The two DualSense
flipbooks are 2048 x 1024. The three right-face-button icons are 128 x 128.
No colour conversion, resampling, or game archive changes. Keep this cache local.
Uses the Liftoff IoStore reader and the same open-source ooz decoder as nxshader.
AGPL-3.0, see Liftoff-Dev/LICENSE.txt and NOTICE.txt (SwitchRecomp by MZ Labs).
"""
import argparse
import ctypes
import hashlib
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from typing import NamedTuple

HERE = Path(__file__).resolve().parent
KIT = HERE.parent / "Liftoff-Dev"
GAME = KIT / "games/Orbitals"
TOC_HASH = "1c7c74a31058eee1bf94bce15f0b5ffc8e7d1c38ca91d6f66469a26e685c35f3"


class Texture(NamedTuple):
    name: str
    width: int
    height: int
    package_overhead: int
    packed_sha256: str
    linear_sha256: str

    @property
    def size(self):
        return self.width * self.height * 4


TEXTURES = {
    "playstation_l": Texture("T_UI_LobbyScreen_ControllerPS5_L_Flipbook", 2048, 1024, 576,
        "fa65c0cda84aeeb8319110f3893214833d1d2bb916328d195d588c6d4126b900",
        "ec52ef31767d87f3dc12bc39840f5400e801d00de383df7e85e26b63068d9540"),
    "playstation_r": Texture("T_UI_LobbyScreen_ControllerPS5_R_Flipbook", 2048, 1024, 576,
        "e15e091352a2c4baa3c2b77f5724b4aea89f88f885286a14725bd220eed0685d",
        "b993f007210f554b879d8a6de967412f44ee272197123da236f0d78acf96db49"),
    # DA_PlatformInputIcons maps Gamepad_FaceButton_Right to these textures.
    # Nintendo reuses Xbox's white A glyph for the right face button.
    "nintendo_join": Texture("T_X_A_White", 128, 128, 554,
        "9659ceaffeb2dee60d75439e3bac3533dc9a14f61b2cb9252ab783870ef3bcf0",
        "4a5800648c76589b7823e33852b4826b0a586500515875faea9b6eb44f8f6b64"),
    "playstation_join": Texture("T_P5_Circle", 128, 128, 554,
        "b4a3961eea8353b6effb032a0aeabf5286b5bd3d009cd8ffdb72143040f857c8",
        "e0976a6ccfe684d8b5d58edc582209bd3a7e3e61ca6651d4cc56dc583633f776"),
    "xbox_join": Texture("T_X_B_White", 128, 128, 554,
        "5b6b1d946b3d2874afeec6971336fb651a9e823fd8c85482b86cb4cd38a9d7b5",
        "edec8bb72b581abe2db5f03fbfbaaecd369f549e47f1b0a702d35a72edbd09a3"),
}


def _decoder(game, out):
    folder = game / "Orbitals_lan_cache/prepare/decoder"
    dll = folder / "ooz_kraken.dll"
    if not dll.is_file() and out != game / "pad_art":
        folder = out / ".decoder"
        dll = folder / dll.name
    if not dll.is_file():
        # A warm shader cache can skip decoder setup. Rebuild offline from the
        # bundled source. nxs_kraken checks the pinned SHA-256 before compiling.
        gcc = KIT / "gcc/Library/bin"
        cmd = [sys.executable, "-B", KIT / "tools/nxshader/nxs_kraken.py",
               "--out", folder, "--source", HERE / "redist/kraken.cpp",
               "--offline", "--cxx", gcc / "x86_64-w64-mingw32-g++.exe"]
        env = dict(os.environ, PATH=str(gcc) + os.pathsep + os.environ.get("PATH", ""))
        try:
            # Only the installer reads the launcher's pause pipe. A child
            # inheriting that handle can block until a button is pressed.
            result = subprocess.run(cmd, env=env, stdin=subprocess.DEVNULL, capture_output=True, timeout=120,
                                    creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        except subprocess.TimeoutExpired:
            raise RuntimeError("Сборка декодера изображений не завершилась за 2 минуты.") from None
        if result.returncode or not dll.is_file():
            raise RuntimeError("Не удалось собрать декодер текстур. Повторите подготовку шейдеров.")
    try:
        fn = ctypes.CDLL(str(dll.resolve())).OodleLZ_Decompress
    except (OSError, AttributeError) as error:
        raise RuntimeError("Не удалось загрузить локальный декодер текстур.") from error
    ptr, size, num = ctypes.c_void_p, ctypes.c_ssize_t, ctypes.c_int
    fn.argtypes = (ptr, size, ptr, size, num, num, num, ptr, size, ptr, ptr, ptr, size, num)
    fn.restype = size

    def decode(payload, length):
        # ooz requires SAFE_SPACE (64 bytes) after the output buffer.
        dst = ctypes.create_string_buffer(length + 64)
        n = fn(payload + bytes(64), len(payload), dst, length, 1, 0, 0, None, 0, None, None, None, 0, 3)
        if n != length:
            raise ValueError("Не удалось распаковать блок текстуры контроллера.")
        return dst.raw[:length]

    return decode


def _texture(toc, stream, texture, decode):
    name = texture.name
    index = next((i for i, path in toc.names.items() if path.endswith("/" + name + ".uasset")), None)
    if index is None:
        raise ValueError(f"В таблице ресурсов нет текстуры {name}.")
    first, skip = divmod(toc.offs[index], toc.cblock)
    length = toc.lens[index]
    if skip or length != texture.size + texture.package_overhead or toc.cblock != 65536 or toc.methods != ["Oodle"]:
        raise ValueError(f"Неизвестная структура текстуры {name}.")
    blocks = []
    digest = hashlib.sha256()
    for offset, stored, raw, codec in toc.blocks[first:first + (length + 65535) // 65536]:
        stream.seek(offset)
        payload = stream.read(stored)
        digest.update(payload)
        blocks.append((payload, raw, codec))
    if digest.hexdigest() != texture.packed_sha256:
        raise ValueError(f"Исходные данные {name} не прошли проверку.")
    package = b"".join(decode(data, raw) if codec else data for data, raw, codec in blocks)
    if (len(package) != length or b"PF_B8G8R8A8\x00" not in package[:texture.package_overhead - 24]
            or struct.unpack_from("<III", package, -24) != (texture.width, texture.height, 1)):
        raise ValueError(f"Неизвестный формат {name}.")
    return package[-24 - texture.size:-24]


def _linearize(data, texture):
    """NVN block-linear, block height log2 = 4, 16-byte segments."""
    pitch = texture.width * 4
    columns = [x // 64 * 8192 + (0, 64, 256, 320)[x // 16 % 4] for x in range(0, pitch, 16)]
    result = bytearray(texture.size)
    offset = 0
    for y in range(texture.height):
        base = y // 128 * 128 * pitch + (y // 8 % 16) * 512 + (y % 4) * 16 + (y // 4 % 2) * 128
        for column in columns:
            source = base + column
            result[offset:offset+16] = data[source:source+16]
            offset += 16
    return result


def ensure(game=GAME, out=None):
    """Validate or prepare local flipbooks and join icons. Return the cache directory."""
    game = Path(game).resolve()
    out = Path(out).resolve() if out is not None else game / "pad_art"
    files = {key: out / f"{key}.bgra" for key in TEXTURES}
    missing = [key for key, path in files.items() if not path.is_file()
               or path.stat().st_size != TEXTURES[key].size
               or hashlib.sha256(path.read_bytes()).hexdigest() != TEXTURES[key].linear_sha256]
    if not missing:
        return out
    toc_path = game / "Orbitals_data/romfs/Orbitals/Content/Paks/Orbitals-Switch2.utoc"
    if toc_path.stat().st_size != 7030463 or hashlib.sha256(toc_path.read_bytes()).hexdigest() != TOC_HASH:
        raise ValueError("Для изображений контроллеров нужна исходная таблица ресурсов Orbitals 1.0.5.")
    sys.path.insert(0, str(KIT / "tools/claude_laptop"))
    try:
        from ucas_map import Toc
    finally:
        sys.path.pop(0)
    toc = Toc(toc_path)
    out.mkdir(parents=True, exist_ok=True)
    decode = _decoder(game, out)
    with toc_path.with_suffix(".ucas").open("rb") as stream, tempfile.TemporaryDirectory(dir=out) as temp:
        for key in missing:
            texture = TEXTURES[key]
            pixels = _linearize(_texture(toc, stream, texture, decode), texture)
            if hashlib.sha256(pixels).hexdigest() != texture.linear_sha256:
                raise ValueError(f"Не удалось проверить пиксели {texture.name}.")
            (Path(temp) / files[key].name).write_bytes(pixels)
        for key in missing:
            (Path(temp) / files[key].name).replace(files[key])
    return out


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, default=GAME)
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    try:
        print(ensure(args.game, args.out))
    except (OSError, RuntimeError, ValueError) as error:
        parser.exit(1, f"{error}\n")
