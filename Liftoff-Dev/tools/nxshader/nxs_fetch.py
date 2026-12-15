# SwitchRecomp - Copyright 2026 MZ Labs
# Licensed under the GNU Affero General Public License v3.0, see LICENSE.txt and NOTICE.txt.
"""Verified downloads shared by the shader dependency installer and decoder builder."""

import hashlib
import http.client
import os
from pathlib import Path
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request


def verified_download(url, component, algorithm, expected, *, timeout, progress,
                      retry_message="Check your connection and choose Prepare shaders again."):
    attempts = 3
    for attempt in range(1, attempts + 1):
        progress("downloading" if attempt == 1 else f"retrying ({attempt}/{attempts})")
        try:
            with urllib.request.urlopen(url, timeout=timeout) as response:
                data = response.read()
        except urllib.error.HTTPError as error:
            detail = f"HTTP {error.code}"
            if error.code not in (408, 429) and not 500 <= error.code < 600:
                break
        except (OSError, http.client.HTTPException) as error:
            detail = str(error) or type(error).__name__
        else:
            if hashlib.new(algorithm, data).hexdigest() == expected:
                return data
            detail = f"the response did not match its pinned {algorithm.upper()}"
        if attempt < attempts:
            time.sleep(attempt)
    host = urllib.parse.urlsplit(url).hostname
    raise RuntimeError(f"{component}: download from {host} failed after {attempt} attempt(s): {detail}. "
                       + retry_message)


def publish_download(path, data):
    """Publish already verified bytes without exposing an incomplete cache file."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    staging = None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent, prefix=path.name + ".", suffix=".part", delete=False) as temp:
            staging = Path(temp.name)
            temp.write(data)
        os.replace(staging, path)
    finally:
        if staging is not None:
            staging.unlink(missing_ok=True)
