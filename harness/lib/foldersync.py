"""A small sync client between the two folders of a pair (`[fixture.race] sharedFolder =
"pair-synced"`, harness/README.md "A folder each, and a sync client between them").

Each half of the pair has a folder of its own and one `FolderPull`, which brings the partner's
files into it. It does what a real sync program does to a player's folder: a file arrives late,
the small file that names the others arrives before them, one is there under its own name with
half its bytes for a moment, and a file the partner deleted goes. It never touches a file this
half's own game wrote, so the partner's client, which has carried that file away, brings no echo
of it back.

Stdlib only; run.py owns the folders, the thread and every log line.
"""

import hashlib
import os
import random
import threading
import time
from typing import Callable, Dict, List, Optional, Set, Tuple

HOW_NAMES = "names"
HOW_HALF = "half"
HOW_WHOLE = "whole"
HOWS: Tuple[str, ...] = (HOW_NAMES, HOW_HALF, HOW_WHOLE)

# What the game names a file until it is whole (RaceFileNames), and what this client does.
# OneDrive leaves *.tmp alone too.
_TEMP_SUFFIXES = (".tmp", ".parsek-part")
PULL_SUFFIX = ".sync.tmp"
_PAYLOAD_PART = "/payload/"

TICK_SECONDS = 0.5
# A standing is small and overtakes the files it names.
NAMES_DELAY_SECONDS = (0.5, 1.5)
FILES_DELAY_SECONDS = (2.0, 9.0)
HALF_SHARE = 0.4
# Far below the 45 s after which the game counts a second look at wrong bytes.
HALF_SECONDS = 4.0
# The game can hold a file for a moment while it reads it (Windows).
WRITE_TRIES = 40
WRITE_RETRY_SECONDS = 0.05


def is_temp_name(rel: str) -> bool:
    return rel.lower().endswith(_TEMP_SUFFIXES) or ".bak." in rel.lower()


def is_payload(rel: str) -> bool:
    """A file that a standing names; the rest is standings, join records and race.cfg."""
    return _PAYLOAD_PART in "/" + rel


def _sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def hash_tree(root: str, cache: Dict[str, Tuple[Tuple[int, int], str]]) -> Dict[str, str]:
    """The hash of every whole file under ``root``, by its path with forward slashes. A file
    whose size and time are those of ``cache`` is not read again; one that goes while it is
    read is left out."""
    out: Dict[str, str] = {}
    for dirpath, _dirs, files in os.walk(root):
        for name in files:
            full = os.path.join(dirpath, name)
            rel = os.path.relpath(full, root).replace(os.sep, "/")
            if is_temp_name(rel):
                continue
            try:
                stat = os.stat(full)
                sign = (stat.st_size, stat.st_mtime_ns)
                if cache.get(rel, (None, ""))[0] != sign:
                    with open(full, "rb") as fh:
                        cache[rel] = (sign, _sha(fh.read()))
            except OSError:
                continue
            out[rel] = cache[rel][1]
    return out


class FolderPull:
    """One direction: ``source`` (the partner's folder) into ``target`` (this half's)."""

    def __init__(self, source: str, target: str, seed: int = 0,
                 now_fn: Callable[[], float] = time.monotonic,
                 sleep_fn: Callable[[float], None] = time.sleep):
        self.source, self.target = source, target
        self._now, self._sleep = now_fn, sleep_fn
        self._rng = random.Random(seed)
        # What this client left in the target, by hash. The start of both folders counts as brought.
        self._there: Dict[str, Tuple[Tuple[int, int], str]] = {}
        self._here: Dict[str, Tuple[Tuple[int, int], str]] = {}
        self._brought: Dict[str, str] = hash_tree(target, self._here)
        self._own: Set[str] = set()
        self._due: Dict[str, float] = {}
        self._half_done: Set[str] = set()
        self._lock = threading.RLock()
        self._stop = threading.Event()
        self._thread: Optional[threading.Thread] = None
        self.fault: Optional[str] = None
        self.files = 0
        self.halves = 0
        self.deleted = 0

    # ---- one look

    def _look(self) -> Tuple[Set[str], List[str]]:
        """(files to bring, files the partner deleted). The source is read first: whatever
        of this half's own is in it is then in the target too, and is known as own."""
        if not os.path.isdir(self.source):
            return set(), []
        there = hash_tree(self.source, self._there)
        here = hash_tree(self.target, self._here)
        for rel, sha in here.items():
            if self._brought.get(rel) != sha:
                self._own.add(rel)
        wanted = {rel for rel, sha in there.items()
                  if rel not in self._own and self._brought.get(rel) != sha}
        gone = [rel for rel in self._brought
                if rel not in there and rel in here and rel not in self._own
                and not os.path.exists(os.path.join(self.source, *rel.split("/")))]
        return wanted, sorted(gone)

    def _put(self, rel: str, half: bool) -> None:
        try:
            with open(os.path.join(self.source, *rel.split("/")), "rb") as fh:
                data = fh.read()
        except OSError:
            return  # gone or held for this moment; the next look sees it as it is then
        path = os.path.join(self.target, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        part = data[:len(data) // 2] if half else data

        def write():
            if half:
                with open(path, "wb") as fh:
                    fh.write(part)
                return
            with open(path + PULL_SUFFIX, "wb") as fh:
                fh.write(part)
            os.replace(path + PULL_SUFFIX, path)

        self._patiently(write)
        self._brought[rel] = _sha(part)
        self.files += 0 if half else 1
        self.halves += 1 if half else 0

    def _remove(self, rel: str) -> None:
        path = os.path.join(self.target, *rel.split("/"))
        self._patiently(lambda: os.path.exists(path) and os.remove(path))
        self._brought.pop(rel, None)
        self.deleted += 1

    def _patiently(self, act: Callable[[], object]) -> None:
        for left in range(WRITE_TRIES - 1, -1, -1):
            try:
                act()
                return
            except PermissionError:
                if left == 0:
                    raise
                self._sleep(WRITE_RETRY_SECONDS)

    # ---- by hand: one pass in a chosen state

    def pull(self, how: str) -> int:
        """Bring what is there now and leave the folder in one of the states a sync program
        passes through: ``names`` all but the files a standing names, ``half`` those with half
        their bytes under their own names, ``whole`` everything, the last name first. The
        number of files written."""
        with self._lock:
            wanted, gone = self._look()
            done = 0
            for rel in sorted(wanted, reverse=True):
                if how != HOW_WHOLE and is_payload(rel) != (how == HOW_HALF):
                    continue
                self._put(rel, half=how == HOW_HALF)
                done += 1
            if how == HOW_WHOLE:
                for rel in gone:
                    self._remove(rel)
            return done

    # ---- by itself: late, out of order, some half written for a while

    def tick(self) -> int:
        """One look, and whatever is due by now. The number of files still to come."""
        with self._lock:
            wanted, gone = self._look()
            now = self._now()
            for rel in sorted(wanted):
                if rel not in self._due:
                    low, high = FILES_DELAY_SECONDS if is_payload(rel) else NAMES_DELAY_SECONDS
                    self._due[rel] = now + self._rng.uniform(low, high)
            for rel in [r for r in self._due if r not in wanted]:
                del self._due[rel]
                self._half_done.discard(rel)
            left = len(wanted) + len(gone)
            for rel in sorted(self._due, key=lambda r: (self._due[r], r)):
                if self._due[rel] > now:
                    break
                if rel not in self._half_done and self._rng.random() < HALF_SHARE:
                    self._put(rel, half=True)
                    self._half_done.add(rel)
                    self._due[rel] = now + HALF_SECONDS
                    continue
                self._put(rel, half=False)
                del self._due[rel]
                self._half_done.discard(rel)
                left -= 1
            for rel in gone:
                self._remove(rel)
                left -= 1
            return left

    def start(self) -> None:
        if self._thread is not None:
            return
        self._thread = threading.Thread(target=self._run, name="folder-pull", daemon=True)
        self._thread.start()

    @property
    def running(self) -> bool:
        return self._thread is not None and self._thread.is_alive()

    def _run(self) -> None:
        while not self._stop.is_set():
            try:
                self.tick()
            except Exception as exc:  # noqa: BLE001 - told by the next step, never a dead lane
                self.fault = "%s: %s" % (type(exc).__name__, exc)
                return
            self._stop.wait(TICK_SECONDS)

    def stop(self) -> None:
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=10)

    def is_level(self) -> bool:
        """Whether nothing of the partner's is still to come, and nothing of his is left over."""
        with self._lock:
            wanted, gone = self._look()
            return os.path.isdir(self.source) and not wanted and not gone

    def wait(self, timeout: float) -> Tuple[bool, str]:
        begin = self._now()
        while True:
            if self.fault:
                return False, "the sync client stopped: %s" % self.fault
            if self.is_level():
                return True, "level"
            if not self.running:
                return False, "the sync client does not run"
            if self._now() - begin >= timeout:
                return False, "files still to come after %gs" % timeout
            self._sleep(TICK_SECONDS)
