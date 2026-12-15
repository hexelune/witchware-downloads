# Orbitals PC Recomp, based on SwitchRecomp by MZ Labs (AGPL v3, see NOTICE.txt).
"""Synthetic NUP archives built in temporary folders. Fixtures contain only test bytes."""

import hashlib
import io
import os
import struct
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

from launcher import core, nup, nup_codec
from launcher.tests.test_launcher import build_fixture

try:
    from compression import zstd
except ImportError:
    try:
        from backports import zstd
    except ImportError:
        zstd = None


def archive_bytes(files, *, package_kind=0, compressed=None):
    return package_archive([(package_kind, files, compressed or {})])


def package_archive(packages, *, metadata_gap=False, title_ids=None):
    """Encode a small archive using the layouts in the NUP v1 specification.

    metadata_gap: place a per-package TLV metadata block for the base package in the
    gap between the end of the TOC and blob_start, as real publishers may do."""
    dirs, files, compressed = set(), {}, {}
    for package_index, (_, package_files, frames) in enumerate(packages):
        root = (package_index,)
        dirs.add(root)
        files.update((root + parts, payload) for parts, payload in package_files.items())
        compressed.update((root + parts, frame) for parts, frame in frames.items())
    for parts in files:
        dirs.update(parts[:length] for length in range(2, len(parts)))
    dirs = sorted(dirs)
    pool, slots, dir_records, file_records = (bytearray() for _ in range(4))

    def name(parts):
        raw = parts[-1].encode() if len(parts) > 1 else b""
        offset = len(pool)
        pool.extend(raw)
        return offset, len(raw)

    for parts in dirs:
        children = [index for index, path in enumerate([*dirs, *files]) if path[:-1] == parts]
        dir_records.extend(struct.pack("<IIIIQ", *name(parts), len(slots) // 4, len(children), 0))
        for index in children:
            slots.extend(struct.pack("<I", index))
    dir_ids = {parts: index for index, parts in enumerate(dirs)}
    package_records = bytearray()
    identity = bytearray()
    has_base = any(kind == 0 for kind, _, _ in packages)
    for index, (kind, _, _) in enumerate(packages):
        root = (index,)
        version = index << 16
        flags = int(kind == 1 and not has_base)
        title_id = title_ids[index] if title_ids is not None else 0
        package_records.extend(struct.pack("<QIIIIBBHIQI20x", title_id, dir_ids[root],
                                           dir_ids.get(root + ("exefs",), 0xFFFFFFFF),
                                           dir_ids.get(root + ("romfs",), 0xFFFFFFFF),
                                           version, kind, flags, 0, 0, 0, 0))
        identity.extend(struct.pack("<QIB", title_id, version, kind))
    file_names = {parts: name(parts) for parts in files}
    pool_offset = 48 + len(package_records) + len(dir_records) + 80 * len(files) + len(slots)
    toc_size = pool_offset + len(pool)
    meta_block = b""
    meta_at = meta_size = 0
    if metadata_gap:
        package_struct = struct.Struct("<QIIIIBBHIQI20x")
        meta_block = struct.pack("<HHI", 1, 0, 8) + b"metadata" + b"\0" * 4
        meta_at = 128 + toc_size
        meta_size = len(meta_block)
        package_records[:package_struct.size] = package_struct.pack(
            *struct.Struct("<QIIIIBBHIQI20s").unpack_from(package_records)[:9], meta_at, meta_size)
    blobs_at = (128 + toc_size + meta_size + 15) & ~15
    blobs = bytearray()
    dedup = {}
    for parts, payload in files.items():
        packed = compressed.get(parts, payload)
        if packed and packed not in dedup:
            blobs.extend(b"\0" * (-len(blobs) % 16))
            dedup[packed] = blobs_at + len(blobs)
            blobs.extend(packed)
        file_records.extend(struct.pack("<IIQQQ32sB15x", *file_names[parts], len(payload), dedup.get(packed, 0),
                                        len(packed), hashlib.sha256(payload).digest(), int(parts in compressed)))
    toc = (struct.pack("<4sIQQQQQ", b"TOC\x01", len(packages), len(dirs), len(files), pool_offset, len(pool), 0)
           + package_records + dir_records + file_records + slots + pool)
    uuid = hashlib.sha256(identity).digest()[:16]
    header = struct.pack("<4sHHQQ32sQQII16s32x", b"NUP\x01", 128, 1, 128, len(toc), hashlib.sha256(toc).digest(),
                         blobs_at, blobs_at + len(blobs), len(packages), 0, uuid)
    gap = bytes(blobs_at - 128 - len(toc))
    if metadata_gap:
        gap = gap[:meta_at - 128 - len(toc)] + meta_block + gap[meta_at - 128 - len(toc) + meta_size:]
    return bytearray(header + toc + gap + blobs)


class NupTest(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name).resolve()
        self.archive = self.root / "local.nup"
        self.output = self.root / "output"
        self.files = {("exefs", "main"): b"program", ("romfs", "hello.txt"): b"hello"}

    def extract(self, blob, progress=lambda *_: None):
        self.archive.write_bytes(blob)
        nup.extract_base(self.archive, self.output, lambda: zstd, progress)

    def test_extracts_only_game_trees_and_verifies_optional_data(self):
        files = self.files | {("data", "optional.txt"): b"optional", ("romfs", "empty.txt"): b"",
                              ("romfs", "nested", "duplicate.txt"): b"hello"}
        progress = []
        self.extract(archive_bytes(files), lambda done, total: progress.append((done, total)))
        self.assertEqual((self.output / "exefs/main").read_bytes(), b"program")
        self.assertEqual((self.output / "romfs/nested/duplicate.txt").read_bytes(), b"hello")
        self.assertEqual((self.output / "romfs/empty.txt").read_bytes(), b"")
        self.assertFalse((self.output / "data").exists())
        total = sum(map(len, files.values()))
        self.assertEqual(progress[0], (0, total))
        self.assertEqual(progress[-1], (total, total))

    def test_parallel_extraction_writes_the_same_files_as_one_worker(self):
        files = self.files | {("romfs", "dir%d" % (i % 3), "f%02d.bin" % i): bytes([i]) * (1000 * i + 1) for i in range(24)}
        blob = archive_bytes(files)
        trees = []
        for workers in (1, 4):
            output = self.root / ("out%d" % workers)
            self.archive.write_bytes(blob)
            progress = []
            nup.extract_game(self.archive, output, lambda: zstd, lambda done, total: progress.append((done, total)),
                             with_update=False, check_exefs=lambda exefs: None, workers=workers)
            self.assertEqual(progress[-1][0], progress[-1][1])
            trees.append({p.relative_to(output).as_posix(): p.read_bytes() for p in output.rglob("*") if p.is_file()})
        self.assertEqual(trees[0], trees[1])
        self.assertEqual(trees[1]["romfs/dir2/f23.bin"], bytes([23]) * 23001)

    def test_resume_rechecks_finished_files_and_seeks_past_a_verified_prefix(self):
        self.extract(archive_bytes(self.files))
        target = self.output / "romfs/hello.txt"
        target.write_bytes(b"hel")
        events = []
        with (patch.object(nup, "file_blocks", wraps=nup.file_blocks) as reads,
              patch.object(nup.shutil, "disk_usage", return_value=SimpleNamespace(free=2))):
            nup.extract_game(self.archive, self.output, lambda: zstd, lambda n, total: events.append(n),
                             resume=True, workers=1)
        reads.assert_called_once()
        self.assertEqual(reads.call_args.args[1].stored, 2)
        self.assertEqual(target.read_bytes(), b"hello")
        self.assertEqual(events, sorted(events))
        self.assertEqual(events[-1], 12)
        for damaged in (b"BAD!!", b"xx"):
            target.write_bytes(damaged)
            with patch.object(nup, "file_blocks", wraps=nup.file_blocks) as reads:
                nup.extract_game(self.archive, self.output, lambda: zstd, lambda *_: None, resume=True)
            reads.assert_called_once()
            self.assertEqual(target.read_bytes(), b"hello")
            self.assertIn(damaged, [f.read_bytes() for f in self.root.glob(".recovered-*/hello.txt")])

    @unittest.skipIf(zstd is None, "needs fixture compression")
    def test_resume_checks_zstd_prefix_and_reuses_finished_frames_without_decoder(self):
        part = ("romfs", "hello.txt")
        payload = b"abc" * nup.CHUNK
        self.extract(archive_bytes(self.files | {part: payload}, compressed={part: zstd.compress(payload)}))
        target = self.output / "romfs/hello.txt"
        for tail in (payload[nup.CHUNK:nup.CHUNK + 5], b"wrong"):
            target.write_bytes(payload[:nup.CHUNK] + tail)
            events = []
            nup.extract_game(self.archive, self.output, lambda: zstd, lambda n, total: events.append(n),
                             resume=True, workers=1)
            self.assertEqual(events, sorted(events))
            self.assertEqual(events[-1], len(payload) + 7)
            self.assertEqual(target.read_bytes(), payload)
        self.assertEqual(len(list(self.root.glob(".recovered-*/hello.txt"))), 1)
        nup.extract_game(self.archive, self.output, lambda: self.fail("decoder not needed"), lambda *_: None,
                         resume=True)

    def test_resume_rejects_unexpected_files_and_hard_links_without_touching_them(self):
        self.extract(archive_bytes(self.files))
        user = self.output / "save.dat"
        user.write_bytes(b"personal")
        with self.assertRaisesRegex(nup.NupError, "Unexpected file"):
            nup.extract_game(self.archive, self.output, lambda: zstd, lambda *_: None, resume=True)
        moved = user.rename(self.root / "save.dat")
        target = self.output / "romfs/hello.txt"
        target.unlink()
        target.hardlink_to(moved)
        with self.assertRaisesRegex(nup.NupError, "Unexpected file"):
            nup.extract_game(self.archive, self.output, lambda: zstd, lambda *_: None, resume=True)
        self.assertEqual(moved.read_bytes(), b"personal")

    def test_parallel_extraction_stops_at_a_corrupt_file_and_at_a_stop_request(self):
        files = self.files | {("romfs", "f%02d.bin" % i): bytes([i]) * 50000 for i in range(16)}
        blob = archive_bytes(files)
        at = blob.find(bytes([7]) * 50000)
        blob[at + 100] ^= 1
        self.archive.write_bytes(blob)
        with self.assertRaisesRegex(nup.NupError, "SHA-256"):
            nup.extract_game(self.archive, self.root / "bad", lambda: zstd, lambda *_: None, with_update=False, workers=4)

        class Stop(Exception):
            pass

        def stop(done, total):
            if done:
                raise Stop
        self.archive.write_bytes(archive_bytes(files))
        with self.assertRaises(Stop):
            nup.extract_game(self.archive, self.root / "stopped", lambda: zstd, stop, with_update=False, workers=4)

    def test_extracts_when_metadata_sits_between_the_toc_and_the_blob(self):
        self.extract(package_archive([(0, self.files, {})], metadata_gap=True))
        self.assertEqual((self.output / "exefs/main").read_bytes(), b"program")
        self.assertEqual((self.output / "romfs/hello.txt").read_bytes(), b"hello")

    def test_previews_and_extracts_packages_with_metadata_in_both_regions(self):
        title = nup.ORBITALS_TITLE_IDS[0]
        blob = package_archive([(0, self.files, {}), (1, self.files, {}), (2, self.files, {})],
                               metadata_gap=True, title_ids=(title, title + 0x800, title + 0x1001))
        toc_end = nup.HEADER.size + struct.unpack_from("<Q", blob, 16)[0]
        blob[toc_end:toc_end + 16] = struct.pack("<HHI", 5, 0, 8) + b"Orbitals"
        self.extract(with_metadata(blob, 1, [(4, b"1.0.5")]))
        info = nup.describe(self.archive)
        self.assertEqual(info.title, "Orbitals")
        self.assertEqual([package.kind_name for package in info.packages], ["Base game", "Update", "DLC"])
        self.assertEqual(info.packages[1].version_text, "1.0.5")
        self.assertEqual(info.problem(), "")
        self.assertEqual((self.output / "exefs/main").read_bytes(), b"program")

    def test_rejects_invalid_metadata_extents_in_preview_and_extraction(self):
        blob = archive_bytes(self.files)
        toc_end = nup.HEADER.size + struct.unpack_from("<Q", blob, 16)[0]
        for offset, size in ((0, 8), (nup.HEADER.size, 8), (toc_end - 1, 8), (toc_end, 0),
                             (len(blob) - 1, 8), (2**64 - 1, 8), (toc_end, 2**32 - 1)):
            with self.subTest(offset=offset, size=size):
                with self.assertRaisesRegex(nup.NupError, "Invalid NUP metadata extent"):
                    self.extract(with_metadata_extent(blob, 0, offset, size))
                with self.assertRaisesRegex(nup.NupError, "Invalid NUP metadata extent"):
                    nup.describe(self.archive)
                self.assertFalse(self.output.exists())

    def test_extraction_rejects_metadata_overlapping_a_file_or_other_metadata(self):
        blob = package_archive([(0, self.files, {}), (1, self.files, {})], metadata_gap=True)
        toc_end = nup.HEADER.size + struct.unpack_from("<Q", blob, 16)[0]
        blob_start, = struct.unpack_from("<Q", blob, 56)
        for offset in (toc_end, blob_start):
            with self.subTest(offset=offset):
                with self.assertRaisesRegex(nup.NupError, "extents overlap"):
                    self.extract(with_metadata_extent(blob, 1, offset, 8))
                self.assertFalse(self.output.exists())

    def test_rejects_malformed_metadata_records_in_preview_and_extraction(self):
        blob = with_metadata(archive_bytes(self.files), 0, [(5, b"Orbitals")])
        meta_at = len(blob) - 16
        for reserved, payload_size in ((1, 8), (0, 9)):
            with self.subTest(reserved=reserved, payload_size=payload_size):
                struct.pack_into("<HHI", blob, meta_at, 5, reserved, payload_size)
                with self.assertRaisesRegex(nup.NupError, "Invalid NUP metadata record"):
                    self.extract(blob)
                with self.assertRaisesRegex(nup.NupError, "Invalid NUP metadata record"):
                    nup.describe(self.archive)
                self.assertFalse(self.output.exists())

    def test_rejects_bad_toc_payload_and_truncation(self):
        for where, message in ((129, "table of contents"), (-1, "SHA-256")):
            with self.subTest(where=where):
                blob = archive_bytes(self.files)
                blob[where] ^= 1
                self.output = self.root / str(where)
                with self.assertRaisesRegex(nup.NupError, message):
                    self.extract(blob)
        with self.assertRaisesRegex(nup.NupError, "archive size"):
            self.extract(archive_bytes(self.files)[:-1])

    def test_extracts_the_base_when_update_precedes_it(self):
        update = {("exefs", "main"): b"patched program", ("romfs", "hello.txt"): b"patched data"}
        addon = {("romfs", "dlc.txt"): b"hello"}  # shared extent with the base
        self.archive.write_bytes(package_archive([
            (1, update, {("exefs", "main"): b"ignored compressed bytes"}),
            (0, self.files, {}),
            (2, addon, {}),
        ]))
        progress = []
        nup.extract_base(self.archive, self.output, lambda: self.fail("Update payload should be skipped"),
                         lambda done, total: progress.append((done, total)))
        for parts, payload in self.files.items():
            self.assertEqual(self.output.joinpath(*parts).read_bytes(), payload)
        self.assertFalse((self.output / "romfs/dlc.txt").exists())
        total = sum(map(len, self.files.values()))
        self.assertEqual(progress[0], (0, total))
        self.assertEqual(progress[-1], (total, total))

    def test_installs_matching_update_before_base_in_archive_order(self):
        title = nup.ORBITALS_TITLE_IDS[0]
        base = self.files | {("exefs", "sdk"): b"shared", ("romfs", "still.txt"): b"retained"}
        update = {("exefs", "main"): b"updated", ("romfs", "hello.txt"): b"patched",
                  ("romfs", "nested", "new.txt"): b"new"}
        addon = {("romfs", "dlc.txt"): b"add-on"}
        blob = package_archive([(1, update, {}), (0, base, {}), (2, addon, {})],
                               title_ids=(title + 0x800, title, title + 0x1001))
        self.archive.write_bytes(with_metadata(blob, 0, [(4, b"1.0.5")]))
        version = nup.extract_game(self.archive, self.output, lambda: zstd, lambda *_: None)
        self.assertEqual(version, "1.0.5")
        for path, expected in (base | update).items():
            self.assertEqual(self.output.joinpath(*path).read_bytes(), expected)
        self.assertFalse((self.output / "romfs/dlc.txt").exists())

    def test_install_rejects_wrong_title_multiple_updates_and_case_collision(self):
        title = nup.ORBITALS_TITLE_IDS[0]
        base, patch = (0, self.files, {}), (1, {("romfs", "new.txt"): b"new"}, {})
        case = (1, {("romfs", "HELLO.TXT"): b"new"}, {})
        for packages, ids, error in (
            ([base, patch], [title, nup.ORBITALS_TITLE_IDS[1] + 0x800], "does not match"),
            ([base, patch, patch], [title, title + 0x800, title + 0x800], "several game updates"),
            ([base, case], [title, title + 0x800], "conflicts with the base"),
        ):
            with self.subTest(error=error):
                self.archive.write_bytes(package_archive(packages, title_ids=ids))
                with self.assertRaisesRegex(nup.NupError, error):
                    nup.extract_game(self.archive, self.output, lambda: zstd, lambda *_: None)
                self.assertFalse(self.output.exists())

    def test_rejects_archives_without_exactly_one_base(self):
        for kind in (1, 2):
            with self.assertRaisesRegex(nup.NupError, "no base game package"):
                self.extract(archive_bytes(self.files, package_kind=kind))
        with self.assertRaisesRegex(nup.NupError, "more than one base game package"):
            self.extract(package_archive([(0, self.files, {}), (0, self.files, {})]))
        self.assertFalse(self.output.exists())

    def test_checks_multi_package_count_and_identity(self):
        for offset, message in ((0x48, "table of contents"), (0x50, "package identity")):
            blob = package_archive([(0, self.files, {}), (1, self.files, {})])
            blob[offset] ^= 1
            with self.assertRaisesRegex(nup.NupError, message):
                self.extract(blob)
        self.assertFalse(self.output.exists())

    def test_base_cannot_use_another_packages_exefs(self):
        blob = package_archive([(0, self.files, {}), (1, self.files, {})])
        update_exefs, = struct.unpack_from("<I", blob, 128 + 48 + 64 + 12)
        struct.pack_into("<I", blob, 128 + 48 + 12, update_exefs)
        toc_size, = struct.unpack_from("<Q", blob, 16)
        blob[24:56] = hashlib.sha256(blob[128:128 + toc_size]).digest()
        with self.assertRaisesRegex(nup.NupError, "directory reference"):
            self.extract(blob)
        self.assertFalse(self.output.exists())

    def test_rejects_unsafe_and_conflicting_names_before_writing(self):
        for name in ("..", "a/b", "a\\b", "C:asset", "NUL.txt", "bad.", "new\x00name", "HELLO.TXT"):
            with self.subTest(name=name):
                with self.assertRaisesRegex(nup.NupError, "unsafe path|conflicting paths"):
                    self.extract(archive_bytes(self.files | {("romfs", name): b"test"}))
                self.assertFalse(self.output.exists())

    def test_rejects_repeated_tree_nodes(self):
        blob = archive_bytes(self.files)
        toc_size, = struct.unpack_from("<Q", blob, 16)
        slot = 128 + 48 + 64 + 3 * 24 + 2 * 80
        struct.pack_into("<I", blob, slot, 0)
        blob[24:56] = hashlib.sha256(blob[128:128 + toc_size]).digest()
        with self.assertRaisesRegex(nup.NupError, "repeated or out-of-range child"):
            self.extract(blob)
        self.assertFalse(self.output.exists())

    def test_checks_disk_space_before_creating_output(self):
        with patch.object(nup.shutil, "disk_usage", return_value=SimpleNamespace(free=0)):
            with self.assertRaisesRegex(nup.NupError, "disk space"):
                self.extract(archive_bytes(self.files))
        self.assertFalse(self.output.exists())

    @unittest.skipIf(zstd is None, "needs Python 3.14 or backports.zstd for fixture compression")
    def test_streams_single_zstandard_frames_and_rejects_trailing_data(self):
        member = ("romfs", "hello.txt")
        payload = b"hello" * (1 << 20)
        files = self.files | {member: payload}
        frame = zstd.compress(payload)
        self.extract(archive_bytes(files, compressed={member: frame}))
        self.assertEqual((self.output / "romfs/hello.txt").read_bytes(), payload)
        for suffix, bad in (("trailing", frame + frame), ("truncated", frame[:-1]), ("wrong-size", zstd.compress(b"no"))):
            with self.subTest(suffix=suffix):
                self.output = self.root / suffix
                with self.assertRaisesRegex(nup.NupError, "Zstandard"):
                    self.extract(archive_bytes(files, compressed={member: bad}))


def with_metadata_extent(blob, package_index, offset, size):
    blob = bytearray(blob)
    record = nup.HEADER.size + nup.TOC.size + package_index * nup.PACKAGE.size
    struct.pack_into("<QI", blob, record + 0x20, offset, size)
    toc_size, = struct.unpack_from("<Q", blob, 16)
    blob[24:56] = hashlib.sha256(blob[nup.HEADER.size:nup.HEADER.size + toc_size]).digest()
    return blob


def with_metadata(blob, package_index, records, title_id=None):
    """Append a TLV meta block for one package (and optionally set its title ID), keeping the header and TOC hash valid."""
    blob = bytearray(blob)
    meta = b"".join(struct.pack("<HHI", kind, 0, len(payload)) + payload for kind, payload in records)
    meta_at = len(blob) if meta else 0
    blob += meta
    record = 128 + 48 + package_index * 64
    if title_id is not None:
        struct.pack_into("<Q", blob, record, title_id)
    struct.pack_into("<Q", blob, 64, len(blob))
    return with_metadata_extent(blob, package_index, meta_at, len(meta))


class DescribeTest(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.archive = Path(workspace.name) / "local.nup"
        self.files = {("exefs", "main"): b"program", ("romfs", "hello.txt"): b"hello"}

    def describe(self, blob):
        self.archive.write_bytes(blob)
        return nup.describe(self.archive)

    def test_update_only_archive_explains_what_is_missing(self):
        info = self.describe(archive_bytes(self.files, package_kind=1))
        self.assertIsNone(info.base)
        update, = info.packages
        self.assertEqual((update.kind_name, update.standalone, update.version_text), ("Update", True, "v0"))
        self.assertIn("no base game, only: update v0", info.problem())

    def test_complete_standalone_orbitals_is_a_base_but_a_patch_is_not(self):
        title = nup.ORBITALS_TITLE_IDS[1]
        for title_id, files, accepted in (
            (title, self.files, True),
            (title + nup.UPDATE_TITLE_OFFSET, self.files, False),
            (title, {("exefs", "main"): b"program"}, False),
        ):
            with self.subTest(title_id=title_id, accepted=accepted):
                info = self.describe(package_archive([(1, files, {})], title_ids=(title_id,)))
                self.assertEqual(info.base is not None, accepted)
                self.assertEqual(not info.problem(), accepted)
                if accepted:
                    self.assertIsNone(info.update())

    def test_base_with_update_and_dlc_is_usable(self):
        title = nup.ORBITALS_TITLE_IDS[0]
        info = self.describe(package_archive([(1, self.files, {}), (0, self.files, {}), (2, self.files, {})],
                                             title_ids=(title + 0x800, title, title + 0x1001)))
        self.assertEqual([package.kind_name for package in info.packages], ["Update", "Base game", "DLC"])
        self.assertFalse(any(package.standalone for package in info.packages))
        self.assertEqual(info.problem(), "")
        self.assertFalse(info.other_game())

    def test_more_than_one_base_is_a_problem(self):
        info = self.describe(package_archive([(0, self.files, {}), (0, self.files, {})]))
        self.assertIn("more than one base game", info.problem())

    def test_reads_title_publisher_display_version_and_build_id(self):
        blob = with_metadata(archive_bytes(self.files), 0, [
            (0x8001, b"private, skipped"), (5, "Orbitals".encode()), (6, b"Kepler Interactive"),
            (4, b"1.0.5"), (7, bytes(range(32))), (2, bytes(64))], title_id=nup.ORBITALS_TITLE_IDS[1])
        info = self.describe(blob)
        base = info.base
        self.assertEqual((info.title, info.publisher, base.version_text), ("Orbitals", "Kepler Interactive", "1.0.5"))
        self.assertEqual(base.build_id, bytes(range(32)).hex().upper())
        self.assertFalse(info.other_game())

    def test_rejects_another_games_archive_even_with_a_base(self):
        info = self.describe(with_metadata(archive_bytes(self.files), 0, [(5, b"Other")], title_id=0x0400C3F00006E000))
        self.assertIsNotNone(info.base)
        self.assertTrue(info.other_game())
        self.assertEqual(info.problem(), "This NUP is for another game (Other), not Orbitals. Choose a NUP of Orbitals.")

    def test_reads_metadata_stored_between_the_toc_and_the_blob(self):
        blob = package_archive([(0, self.files, {})], metadata_gap=True)
        toc_size, = struct.unpack_from("<Q", blob, 16)
        at = nup.HEADER.size + toc_size
        blob[at:at + 16] = struct.pack("<HHI", 5, 0, 8) + b"Orbitals"
        self.assertEqual(self.describe(blob).title, "Orbitals")

    def test_known_families_unknown_ids_and_names(self):
        def info(title_id, name=None, kind=0):
            records = [(5, name.encode())] if name else []
            return self.describe(with_metadata(archive_bytes(self.files, package_kind=kind), 0, records, title_id=title_id))
        # Deluxe Edition dump: base ...4000, its update ...4800 and add-on ...5001, without a title name.
        for title_id, kind in ((0x040032B023CA4000, 0), (0x040032B023CA4800, 1), (0x040032B023CA5001, 2),
                               (0x040004F027560000, 1)):
            with self.subTest(title_id=f"{title_id:016X}"):
                self.assertFalse(info(title_id, kind=kind).other_game())
        self.assertFalse(info(0x0400AAAA00000000, "Orbitals Deluxe Edition").other_game())  # unknown ID, Orbitals by name
        self.assertFalse(info(0x0400AAAA00000000).other_game())                             # unknown ID, no name: not judged
        self.assertTrue(info(0x0400AAAA00000000, "Mario Kart World").other_game())

    def test_rejects_unwritten_header_and_bad_toc(self):
        blob = archive_bytes(self.files)
        with self.assertRaisesRegex(nup.NupError, "not a NUP archive"):
            self.describe(bytes(len(blob)))
        with self.assertRaisesRegex(nup.NupError, "archive size"):
            self.describe(blob[:-1])
        blob[129] ^= 1
        with self.assertRaisesRegex(nup.NupError, "SHA-256"):
            self.describe(blob)

    def test_page_summary_reports_unreadable_files(self):
        from launcher import page_files
        self.archive.write_bytes(b"not a nup at all" * 16)
        info, problem = page_files.nup_summary(self.archive)
        self.assertIsNone(info)
        self.assertIn("Cannot read this NUP", problem)


class CodecTest(unittest.TestCase):
    def test_only_verified_wheel_is_cached_and_reused(self):
        with tempfile.TemporaryDirectory() as work:
            cache = Path(work) / "cache"
            target = io.BytesIO()
            with zipfile.ZipFile(target, "w") as archive:
                archive.writestr("test.txt", "fixture")
            body = target.getvalue()
            digest = hashlib.sha256(body).hexdigest()
            wheels = {("cp312", "win-amd64"): ("win_amd64", "test", digest)}
            with patch.object(nup_codec, "WHEELS", wheels), patch.object(nup_codec.urllib.request, "urlopen") as fetch:
                fetch.return_value = io.BytesIO(body + b"changed")
                with self.assertRaisesRegex(nup_codec.CodecError, "SHA-256"):
                    nup_codec.install_wheel(cache, "cp312", "win-amd64")
                self.assertFalse(cache.exists())
                fetch.return_value = io.BytesIO(body)
                installed = nup_codec.install_wheel(cache, "cp312", "win-amd64")
                self.assertEqual((installed / "test.txt").read_text(), "fixture")
                self.assertEqual(nup_codec.install_wheel(cache, "cp312", "win-amd64"), installed)
                self.assertEqual(fetch.call_count, 2)


class ResumeCompilerTest(unittest.TestCase):
    def test_interrupted_discovery_index_and_foreign_build_inputs_are_not_reused(self):
        import switchrecomp as sw
        with tempfile.TemporaryDirectory() as work, patch.dict(os.environ, ORBITALS_RESUME_SETUP="1"):
            stage = Path(work)
            path = stage / "Orbitals.discovered"
            sw.write_discovered(path, "key", [1, 2, 3])
            self.assertEqual(sw.read_discovered(path, "key"), [1, 2, 3])
            path.write_bytes(b"# key\n1\n")
            self.assertIsNone(sw.read_discovered(path, "key"))
            (stage / "Orbitals_build").mkdir()
            core.check_resume_stage(stage, stage.parent, False)
            for name in ("extra.dll", "Orbitals_build/cpu.h"):
                unexpected = stage / name
                unexpected.write_bytes(b"keep")
                with self.assertRaises(core.LauncherError):
                    core.check_resume_stage(stage, stage.parent, False)
                self.assertEqual(unexpected.read_bytes(), b"keep")
                unexpected.unlink()

    def test_resume_requires_identical_inputs_and_intact_generated_units(self):
        import switchrecomp as sw
        with tempfile.TemporaryDirectory() as work:
            root = Path(work)
            inputs = {"contract": "test", "game": "A", "hints": [1]}
            files = [root / "module.c", root / "code_000.c"]
            for path in files:
                path.write_bytes(b"int abc;")
            sw.save_generation(root, inputs, files)
            self.assertEqual(sw.verified_generation(root, inputs), list(map(str, files)))
            self.assertIsNone(sw.verified_generation(root, inputs | {"game": "B"}))
            files[1].write_bytes(b"int xyz;")
            self.assertIsNone(sw.verified_generation(root, inputs))
            (root / "generation.resume.json").write_bytes(b'{"sha256":')
            self.assertIsNone(sw.verified_generation(root, inputs))

    def test_partial_compile_reuses_only_verified_objects(self):
        import switchrecomp as sw
        with tempfile.TemporaryDirectory() as work:
            root = Path(work)
            files = [root / "module.c", root / "code_000.c", root / "code_001.c"]
            for i, path in enumerate(files):
                path.write_bytes(b"int data%d;" % i)

            def fake_cc(argv, cc):
                Path(argv[-1]).write_bytes(b"compiled")

            def build(units):
                sw.verify_cached_objects(root, lambda _: None)
                return sw.compile_all(units, "gcc", "2", root, core.WINDOWS, 1, lambda _: None,
                                      compiler={"version": "gcc test"})

            with (patch.dict(os.environ, ORBITALS_RESUME_SETUP="1"),
                  patch.object(sw, "object_cache_context", return_value="context"),
                  patch.object(sw, "run_cc", side_effect=fake_cc) as cc):
                partial = build(files[:2])
                self.assertEqual(cc.call_count, 2)
                complete = build(files)
                self.assertEqual(partial, complete[:2])
                self.assertEqual(cc.call_count, 3)
                partial[0].write_bytes(b"modified")
                partial[1].with_suffix(".sha256").write_bytes(b"torn")
                self.assertEqual(build(files), complete)
                self.assertEqual(cc.call_count, 5)
                self.assertEqual(partial[0].read_bytes(), b"compiled")
                self.assertEqual(build(files), complete)
                self.assertEqual(cc.call_count, 5)


class StagedInstallTest(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name).resolve()
        self.shared = self.root / "kit" / "games"
        self.external = self.root / "Jeux [locaux]"
        self.external.mkdir()
        self.destination = self.external / "Orbitals été"
        self.source = build_fixture(self.root / "dump")
        self.archive = self.root / "local.nup"
        self.files = {path.relative_to(self.source).parts: path.read_bytes() for path in self.source.rglob("*") if path.is_file()}
        self.archive.write_bytes(archive_bytes(self.files))

    def fake_setup(self, data, install_dir, on_progress, *, game_dir, clang, local=None):
        self.assertEqual(install_dir, self.shared)
        if data != game_dir / core.DATA:
            (game_dir / core.DATA).mkdir(parents=True)
            for name in nup.GAME_TREES:
                core.link_directory(game_dir / core.DATA / name, data / name)
        (game_dir / core.EXE).write_bytes(b"MZfixture" if core.WINDOWS else b"\x7fELFfixture")
        (game_dir / core.EXE).chmod(0o755)
        (game_dir / core.MODULE).write_bytes(b"code")
        on_progress(5, 5, "Ready")
        return core.installation(game_dir)

    def test_installs_a_complete_standalone_nup_for_a_supported_build(self):
        title = nup.ORBITALS_TITLE_IDS[1]
        blob = package_archive([(1, self.files, {})], title_ids=(title,))
        self.archive.write_bytes(with_metadata(blob, 0, [(4, b"1.0.5")]))
        self.assertTrue(nup.game_fingerprint(self.archive))
        with patch.object(core, "install_from_files", side_effect=self.fake_setup):
            game = core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared)
        self.assertEqual(game.version, "1.0.5")
        self.assertEqual((game.exefs / "main").read_bytes(), self.files["exefs", "main"])
        self.assertTrue((game.romfs / core.PAK_DIR / core.PAKS[0]).is_file())

    def test_standalone_with_an_unsupported_build_stops_before_romfs(self):
        title = nup.ORBITALS_TITLE_IDS[1]
        build = "84dc546cd0896d09582f02293c4edbce"
        main = self.files["exefs", "main"]
        files = self.files | {("exefs", "main"): main[:0x40] + bytes.fromhex(build) + main[0x50:]}
        blob = package_archive([(1, files, {})], title_ids=(title,))
        self.archive.write_bytes(with_metadata(blob, 0, [(4, b"1.0.5")]))
        with (patch.object(nup, "file_blocks", wraps=nup.file_blocks) as read,
              patch.object(core, "install_from_files") as setup):
            with self.assertRaisesRegex(core.LauncherError, f"Found main build {build.upper()}"):
                core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared)
        read.assert_called_once()
        setup.assert_not_called()
        self.assertEqual(list(self.external.iterdir()), [])

    def test_nup_custom_folder_is_published_without_data_links_and_remembered(self):
        self.destination.mkdir()
        title = nup.ORBITALS_TITLE_IDS[0]
        main = self.files["exefs", "main"][:0x40] + bytes.fromhex(core.SUPPORTED_MAIN_BUILD) + bytes(range(16))
        update = {("exefs", "main"): main, ("romfs", "patch.txt"): b"patched data"}
        package = package_archive([(0, self.files, {}), (1, update, {})], title_ids=(title, title + 0x800))
        self.archive.write_bytes(with_metadata(package, 1, [(4, b"1.0.5")]))
        progress = []
        compilation = []
        with (patch.object(core, "install_from_files", side_effect=self.fake_setup) as installer,
              self.assertLogs(core.LOG) as logged):
            game = core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared, clang=True,
                                      on_extract=progress.append, on_progress=lambda *event: compilation.append(event))
        self.assertIn(f"event=install_published source_kind=nup exefs_main_build_id={game.ids['main']}", logged.output[-1])
        self.assertEqual(game.root, self.destination)
        self.assertEqual(game.exefs, self.destination / core.DATA / "exefs")
        self.assertEqual(game.version, "1.0.5")
        self.assertEqual((game.exefs / "main").read_bytes(), main)
        self.assertEqual((game.romfs / "patch.txt").read_bytes(), b"patched data")
        self.assertEqual({p.relative_to(game.root / core.DATA).parts: p.read_bytes()
                          for tree in (game.exefs, game.romfs) for p in tree.rglob("*") if p.is_file()},
                         self.files | update)
        self.assertEqual(core.game_source(game), self.destination / core.DATA)
        self.assertEqual(installer.call_args.args[0], installer.call_args.kwargs["game_dir"] / core.DATA)
        self.assertTrue(installer.call_args.kwargs["clang"])
        self.assertEqual(list(self.external.glob(".orbitals-stage-*")), [])
        self.assertEqual(progress[-1].done, progress[-1].total)
        self.assertEqual(compilation[-1], (5, 5, "Ready"))
        self.assertEqual(core.inspect_install_destination(self.destination)[1], game)
        self.assertIn(f"Published installation: {self.destination}", (self.shared / "setup.log").read_text(encoding="utf-8"))

    def test_folder_method_keeps_default_path_and_links(self):
        with patch.object(core, "install_from_files", side_effect=self.fake_setup):
            game = core.stage_install(self.source, install_dir=self.shared)
        self.assertEqual(game.root, self.shared / "Orbitals")
        self.assertEqual(game.exefs, self.source / "exefs")
        self.assertEqual(game.romfs, self.source / "romfs")

    def test_extraction_error_cleans_staging_and_keeps_existing_empty_folder(self):
        self.destination.mkdir()
        blob = bytearray(self.archive.read_bytes())
        blob[-1] ^= 1
        self.archive.write_bytes(blob)
        with patch.object(core, "install_from_files") as setup:
            with self.assertRaisesRegex(core.LauncherError, "SHA-256"):
                core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared)
        setup.assert_not_called()
        self.assertEqual(list(self.external.iterdir()), [self.destination])
        self.assertEqual(list(self.destination.iterdir()), [])

    def test_stop_after_extraction_cleans_temporary_data_and_allows_retry(self):
        from launcher.tasks import Stopped, Task

        self.destination.mkdir()
        task = Task()

        def stop_when_written(progress):
            if progress.total and progress.done == progress.total:
                task.stop()

        with patch.object(core, "install_from_files", side_effect=self.fake_setup) as setup:
            with self.assertRaisesRegex(Stopped, "temporary data was removed"):
                core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared,
                                   task=task, on_extract=stop_when_written)
            setup.assert_not_called()
            self.assertEqual(list(self.external.iterdir()), [self.destination])
            self.assertEqual(list(self.destination.iterdir()), [])
            game = core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared, task=Task())
        self.assertEqual(game.root, self.destination)

    @unittest.skipUnless(core.WINDOWS, "Windows installation recovery")
    def test_resume_after_extraction_and_compile_stop_preserves_data_and_checks_again(self):
        from launcher.tasks import Stopped, Task

        self.destination.mkdir()
        opts = dict(from_nup=True, install_dir=self.shared, resume=True)
        first = Task()

        def stop_after_main(event):
            if event.done:
                first.stop()

        with patch.object(core, "install_from_files") as setup:
            with self.assertRaisesRegex(Stopped, "continue"):
                core.stage_install(self.archive, self.destination, **opts, task=first, on_extract=stop_after_main)
            setup.assert_not_called()
        work, = self.external.glob(".orbitals-stage-*")
        stage = work / "Orbitals"
        main = stage / core.DATA / "exefs/main"
        self.assertEqual(main.read_bytes(), self.files["exefs", "main"])
        self.assertEqual(list(self.destination.iterdir()), [])
        second = Task()

        def stop_build(*args, task, resume, game_dir, **kwargs):
            self.assertTrue(resume)
            self.assertIs(task, second)
            self.assertEqual(game_dir, stage)
            (game_dir / "Orbitals_build").mkdir()
            (game_dir / "Orbitals_build/code_000.c").write_bytes(b"generated")
            raise Stopped("stop compile")

        with (patch.object(core, "install_from_files", side_effect=stop_build),
              patch.object(nup, "extract_file", wraps=nup.extract_file) as decoded):
            with self.assertRaisesRegex(Stopped, "stop compile"):
                core.stage_install(self.archive, self.destination, **opts, task=second)
            self.assertNotIn(Path("exefs/main"), [call.args[2] for call in decoded.call_args_list])
        self.assertEqual((stage / "Orbitals_build/code_000.c").read_bytes(), b"generated")
        damaged = b"x" * main.stat().st_size
        main.write_bytes(damaged)
        (work / "extracted").touch()  # a stale marker must not bypass verification
        (work / "notes.txt").write_bytes(b"personal")

        def finish(*args, task, resume, **kwargs):
            self.assertTrue(resume)
            return self.fake_setup(*args, **kwargs)

        with (patch.object(core, "install_from_files", side_effect=finish),
              patch.object(nup, "extract_file", wraps=nup.extract_file) as decoded):
            game = core.stage_install(self.archive, self.destination, **opts, task=Task())
            self.assertEqual([call.args[2] for call in decoded.call_args_list], [Path("exefs/main")])
        self.assertEqual((game.exefs / "main").read_bytes(), self.files["exefs", "main"])
        recovered, = self.external.glob(".orbitals-recovered-*")
        self.assertEqual((recovered / "notes.txt").read_bytes(), b"personal")
        self.assertEqual(next(recovered.glob(".recovered-*/main")).read_bytes(), damaged)
        self.assertFalse(work.exists())

    @unittest.skipUnless(core.WINDOWS, "Windows installation recovery")
    def test_resume_identity_includes_toc_even_when_file_size_and_timestamp_are_unchanged(self):
        from launcher.tasks import Stopped

        opts = dict(from_nup=True, install_dir=self.shared, resume=True)
        info = self.archive.stat()
        with patch.object(core, "install_from_files", side_effect=Stopped("stop")):
            with self.assertRaises(Stopped):
                core.stage_install(self.archive, self.destination, **opts)
            first, = self.external.glob(".orbitals-stage-*")
            part = next(path for path, data in self.files.items() if path[0] == "romfs" and data)
            changed = {path: b"Q" * len(data) if path[0] == "romfs" else data for path, data in self.files.items()}
            self.archive.write_bytes(archive_bytes(changed))
            os.utime(self.archive, ns=(info.st_atime_ns, info.st_mtime_ns))
            self.assertEqual(info.st_size, self.archive.stat().st_size)
            with self.assertRaises(Stopped):
                core.stage_install(self.archive, self.destination, **opts)
        self.assertEqual(len(list(self.external.glob(".orbitals-stage-*"))), 2)
        self.assertEqual((first / "Orbitals" / core.DATA / Path(*part)).read_bytes(), self.files[part])

    def test_failed_compilation_cleans_links_leaves_source_and_allows_retry(self):
        def fail(*args, **kwargs):
            self.fake_setup(*args, **kwargs)
            raise core.LauncherError("AOT failed")

        with patch.object(core, "install_from_files", side_effect=fail):
            with self.assertRaisesRegex(core.LauncherError, "AOT failed"):
                core.stage_install(self.source, self.destination, install_dir=self.shared)
        self.assertTrue((self.source / "exefs/main").is_file())
        self.assertEqual(list(self.external.iterdir()), [])
        with patch.object(core, "install_from_files", side_effect=self.fake_setup):
            game = core.stage_install(self.source, self.destination, install_dir=self.shared)
        self.assertEqual(game.root, self.destination)
        self.assertEqual(game.romfs, self.source / "romfs")

    def test_existing_files_and_an_unwritable_parent_are_reported(self):
        self.destination.mkdir()
        marker = self.destination / "keep.txt"
        marker.write_text("user files")
        with patch.object(core, "install_from_files") as setup:
            with self.assertRaisesRegex(core.LauncherError, "contains files"):
                core.stage_install(self.source, self.destination, install_dir=self.shared)
            with patch.object(core, "install_workspace", side_effect=PermissionError("denied")):
                with self.assertRaisesRegex(core.LauncherError, "writable folder"):
                    core.stage_install(self.source, self.external / "Unavailable", install_dir=self.shared)
        setup.assert_not_called()
        self.assertEqual(marker.read_text(), "user files")

    def test_preserves_files_created_in_the_destination_during_the_build(self):
        self.destination.mkdir()
        marker = self.destination / "created-during-build.txt"

        def finish(*args, **kwargs):
            game = self.fake_setup(*args, **kwargs)
            marker.write_text("user files")
            return game

        with patch.object(core, "install_from_files", side_effect=finish):
            with self.assertRaisesRegex(core.LauncherError, "contains files"):
                core.stage_install(self.source, self.destination, install_dir=self.shared)
        retained = list(self.external.glob(".orbitals-stage-*")) if core.WINDOWS else []
        self.assertCountEqual(self.external.iterdir(), [self.destination, *retained])
        if core.WINDOWS:
            self.assertEqual(len(retained), 1)
            self.assertTrue((retained[0] / "Orbitals" / core.MODULE).is_file())
        self.assertEqual(list(self.destination.iterdir()), [marker])
        self.assertEqual(marker.read_text(), "user files")

    def test_selects_inside_a_mounted_volume_to_keep_staging_on_that_volume(self):
        self.destination.mkdir()
        with patch.object(Path, "is_mount", return_value=True):
            with self.assertRaisesRegex(core.LauncherError, "inside the mounted drive"):
                core.inspect_install_destination(self.destination)

    @unittest.skipUnless(core.WINDOWS, "Windows installation preflight")
    def test_locked_empty_destination_fails_before_extraction_or_compile(self):
        self.destination.mkdir()
        original = self.destination.stat()
        with (patch.object(core, "check_windows_delete_access", side_effect=PermissionError("Sharing violation")),
              patch.object(core, "extract_install_data") as extract,
              patch.object(core, "install_from_files") as setup):
            with self.assertRaisesRegex(core.LauncherError, "Close Orbitals.*local NTFS"):
                core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared)
        extract.assert_not_called()
        setup.assert_not_called()
        self.assertTrue(os.path.samestat(original, self.destination.stat()))

    @unittest.skipUnless(core.WINDOWS, "Windows installation preflight")
    def test_unsupported_junction_stops_liftoff_before_compilation(self):
        with (patch.object(core, "link_directory", side_effect=core.LauncherError("Incorrect function")),
              patch.object(core, "install_from_files") as setup):
            with self.assertRaisesRegex(core.LauncherError, "cannot create a junction.*local NTFS"):
                core.stage_install(self.source, self.destination, install_dir=self.shared)
        setup.assert_not_called()
        self.assertEqual(list(self.external.iterdir()), [])

    @unittest.skipUnless(core.WINDOWS, "Windows PowerShell installer")
    def test_setup_writes_actionable_junction_error_before_step_one(self):
        self.shared.mkdir(parents=True)
        collision = self.shared / "nxshader"
        collision.write_text("existing file")
        result = subprocess.run(
            ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
             str(core.REPO / "tools/release/setup-windows.ps1"), "-GameData", str(self.source),
             "-InstallDir", str(self.shared), "-GameDir", str(self.destination), "-CopyData"],
            capture_output=True, text=True, errors="replace", timeout=30)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("local NTFS", result.stderr)
        self.assertIn("nxshader", result.stderr)  # the bracketed game path passed its junction check
        self.assertNotIn("[1/5]", result.stdout)
        self.assertEqual(list(self.destination.iterdir()), [])
        self.assertEqual(collision.read_text(), "existing file")

    @unittest.skipUnless(core.WINDOWS, "Windows installation recovery")
    def test_retries_nup_publishing_with_the_same_extraction_module_and_objects(self):
        real_rename = Path.rename
        compiled = []
        blocked = True

        def lock(path, target):
            if blocked and target == self.destination:
                error = PermissionError("Sharing violation")
                error.winerror = 5
                raise error
            return real_rename(path, target)

        def setup(*args, game_dir, **kwargs):
            if (game_dir / core.MODULE).exists():
                return core.installation(game_dir)
            compiled.append(game_dir)
            obj = game_dir / "Orbitals_build/objects-v1/code.o"
            obj.parent.mkdir(parents=True)
            obj.write_bytes(b"object")
            return self.fake_setup(*args, game_dir=game_dir, **kwargs)

        with (patch.object(Path, "rename", lock), patch.object(core.time, "sleep") as wait,
              patch.object(core, "extract_install_data", wraps=core.extract_install_data) as extract,
              patch.object(core, "install_from_files", side_effect=setup)):
            with self.assertRaisesRegex(core.InstallFinalizationError, "Retry with the same game source"):
                core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared)
            self.assertEqual(wait.call_count, core.RENAME_ATTEMPTS - 1)
            self.assertEqual((compiled[0] / core.MODULE).read_bytes(), b"code")
            blocked = False
            game = core.stage_install(self.archive, self.destination, from_nup=True, install_dir=self.shared)
        extract.assert_called_once()
        self.assertEqual(len(compiled), 1)
        self.assertEqual((game.root / "Orbitals_build/objects-v1/code.o").read_bytes(), b"object")
        self.assertEqual(list(self.external.iterdir()), [self.destination])
