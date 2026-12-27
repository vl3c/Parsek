"""Shrink text files in place with Windows' own lossless compression (``compact /exe:LZX``).

Every program reads the files as before: name, date, length and content stay, only the space on
disk shrinks (saves, logs and dumps to about a seventh). A file rewritten later is simply stored
uncompressed again. Used on what a test flight leaves behind: ``collect-logs.py`` for its folder,
``harness/run.py`` for the results of its selection. Does nothing on other systems. Never raises:
a file that is in use or gone stays as it is.
"""

from __future__ import annotations

import os
import subprocess
from typing import Iterable, List, Tuple

SUFFIXES = (".txt", ".sfs", ".log", ".json", ".html", ".cfg", ".csv", ".loadmeta")
MIN_BYTES = 8192
# CreateProcess takes 32767 characters; compact.exe takes no longer path than this one.
_BATCH_CHARS = 26000
_MAX_PATH = 259
_BATCH_TIMEOUT_SECONDS = 120
# BELOW_NORMAL_PRIORITY_CLASS | CREATE_NO_WINDOW: a test flight may be running beside it.
_CREATION_FLAGS = 0x00004000 | 0x08000000


def text_files(roots: Iterable[str]) -> List[Tuple[str, int]]:
    """``(path, bytes)`` of the text files below ``roots`` (files or folders). Follows no link."""
    out: List[Tuple[str, int]] = []
    stack = [os.path.abspath(r) for r in roots]
    while stack:
        path = stack.pop()
        try:
            if os.path.islink(path) or getattr(os.path, "isjunction", lambda _p: False)(path):
                continue
            if os.path.isdir(path):
                stack.extend(os.path.join(path, n) for n in os.listdir(path))
                continue
            size = os.path.getsize(path)
        except OSError:
            continue
        if size >= MIN_BYTES and len(path) <= _MAX_PATH and path.lower().endswith(SUFFIXES):
            out.append((path, size))
    return out


def batches(paths: Iterable[str], limit: int = _BATCH_CHARS) -> List[List[str]]:
    out: List[List[str]] = []
    room = 0
    for p in paths:
        if not out or room < len(p) + 3:
            out.append([])
            room = limit
        out[-1].append(p)
        room -= len(p) + 3
    return out


def compress(roots: Iterable[str], run=subprocess.run, windows: bool = os.name == "nt") -> Tuple[int, int]:
    """``(files, bytes before)`` handed to compact.exe; ``(0, 0)`` off Windows or on a failure."""
    if not windows:
        return 0, 0
    try:
        files = text_files(roots)
        for batch in batches(p for p, _ in files):
            run(["compact.exe", "/c", "/a", "/i", "/q", "/exe:LZX"] + batch,
                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                creationflags=_CREATION_FLAGS, timeout=_BATCH_TIMEOUT_SECONDS)
    except (OSError, ValueError, subprocess.SubprocessError):
        return 0, 0
    return len(files), sum(size for _, size in files)
