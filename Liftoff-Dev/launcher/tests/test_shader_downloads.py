# Orbitals PC Recomp, based on SwitchRecomp by MZ Labs. AGPL-3.0, see LICENSE.txt and NOTICE.txt.
import hashlib
import http.client
import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from urllib.error import URLError

from tools.nxshader import nxs_fetch


class ShaderDownloadTest(unittest.TestCase):
    def test_retries_a_reset_and_an_incomplete_response(self):
        content = b"verified shader dependency"
        progress = []
        with (patch.object(nxs_fetch.urllib.request, "urlopen", side_effect=[
                  URLError(ConnectionResetError(104, "connection reset")),
                  http.client.IncompleteRead(b"part", len(content)),
                  io.BytesIO(content),
              ]) as opener,
              patch.object(nxs_fetch.time, "sleep") as sleep):
            actual = nxs_fetch.verified_download(
                "https://example.org/resource", "test component", "sha256", hashlib.sha256(content).hexdigest(),
                timeout=30, progress=progress.append)
        self.assertEqual(actual, content)
        self.assertEqual(progress, ["downloading", "retrying (2/3)", "retrying (3/3)"])
        self.assertEqual(opener.call_count, 3)
        self.assertEqual([call.args[0] for call in sleep.call_args_list], [1, 2])

    def test_fails_with_specific_component_and_host_on_checksum_mismatch(self):
        with (patch.object(nxs_fetch.urllib.request, "urlopen", side_effect=lambda *a, **k: io.BytesIO(b"corrupt")),
              patch.object(nxs_fetch.time, "sleep")):
            with self.assertRaisesRegex(RuntimeError, r"decoder.*example\.org.*pinned SHA256"):
                nxs_fetch.verified_download("https://example.org/resource", "decoder", "sha256", "0" * 64,
                                            timeout=30, progress=lambda status: None)

    def test_failed_atomic_replace_keeps_the_previous_cache(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "artifact"
            nxs_fetch.publish_download(path, b"previous")
            with patch.object(nxs_fetch.os, "replace", side_effect=OSError("interrupted")):
                with self.assertRaisesRegex(OSError, "interrupted"):
                    nxs_fetch.publish_download(path, b"replacement")
            self.assertEqual(path.read_bytes(), b"previous")
            self.assertEqual(list(path.parent.iterdir()), [path])
