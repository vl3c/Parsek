"""What a flight on an operator-local fixture keeps on the disk.

A lane whose ``fixture.saveTemplate`` is under ``fixtures/local-saves/`` stages the owner's
own career, hundreds of MB of which a flight changes a few percent. For those lanes only,
``run.py`` keeps after the verifier chain:

* the produced save once, without the files the template holds with the same content. The
  manifest ``slim-save.json`` beside the kept files names the template and lists every file
  left out with its size and hash, so ``rebuild_save`` can put the whole save together;
* ``KSP.log`` once and ``Player.log`` once, gzipped. A folder that would have held a KSP.log
  that is kept elsewhere holds ``KSP.log.where.txt``, whose first line is its path;
  ``resolve_log`` follows it.

``PARSEK_HARNESS_KEEP_FULL=1`` keeps everything as for any other lane. The template is only
ever read. Stdlib only; ``tools/rebuild_local_save.py`` is the command line of the rebuild.
"""

from __future__ import annotations

import gzip
import hashlib
import json
import os
import shutil
import time
from collections import deque
from dataclasses import dataclass
from typing import Any, Dict, Iterator, List, Optional, Sequence, Tuple

import hlib

KEEP_FULL_ENV = "PARSEK_HARNESS_KEEP_FULL"
MANIFEST_NAME = "slim-save.json"
MANIFEST_SCHEMA = "parsek-slim-save/1"
ALWAYS_KEPT = ("persistent.sfs",)
GZ_SUFFIX = ".gz"
WHERE_SUFFIX = ".where.txt"
# A gzipped log is kept whole up to this many bytes of text (the plain copy of every other
# lane stops at hlib.ARTIFACT_LOG_CAP_BYTES); past it, head and tail as there.
LOG_CAP_BYTES = 2 * 1024 * 1024 * 1024
LOG_HEAD_BYTES = 256 * 1024 * 1024
_CHUNK = 1024 * 1024


class SlimSaveError(Exception):
    """A slim save that cannot be put together again, with the reason."""


def applies(spec: Optional[Dict], env: Optional[Dict[str, str]]) -> bool:
    """True when this lane's run is kept slim."""
    if (env or {}).get(KEEP_FULL_ENV, "").strip().lower() not in ("", "0", "false", "no", "off"):
        return False
    return hlib.is_local_fixture_template(((spec or {}).get("fixture") or {}).get("saveTemplate"))


# ---------------------------------------------------------------------------
# The save.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class SlimSave:
    """``kept`` / ``unchanged`` rows are manifest rows; an unchanged row names the template
    file with its content (``template``, only when that is another path: Parsek moves files)."""
    save_dir: str
    template_dir: str
    kept: Tuple[Dict[str, Any], ...]
    unchanged: Tuple[Dict[str, Any], ...]
    empty_dirs: Tuple[str, ...]
    removed: Tuple[str, ...]

    @property
    def kept_bytes(self) -> int:
        return sum(r["bytes"] for r in self.kept)

    @property
    def unchanged_bytes(self) -> int:
        return sum(r["bytes"] for r in self.unchanged)


def replace_patiently(src: str, dst: str, attempts: int = 6, delay_seconds: float = 0.5) -> None:
    """``os.replace`` for something that was just written: on Windows a scanner may still
    hold one of its files open, and the rename is refused until it lets go."""
    for attempt in range(1, attempts + 1):
        try:
            os.replace(src, dst)
            return
        except PermissionError:
            if attempt == attempts:
                raise
            time.sleep(delay_seconds)


def _native(root: str, rel: str) -> str:
    return os.path.join(root, *rel.split("/"))


def _list_tree(root: str) -> Tuple[Dict[str, int], List[str]]:
    """``{relative path: size}`` of every file under ``root``, and its empty folders. Raises
    on a folder that cannot be listed: a file nobody saw must not go missing silently."""
    def fail(exc: OSError) -> None:
        raise exc
    files: Dict[str, int] = {}
    empty: List[str] = []
    for folder, dirs, names in os.walk(root, onerror=fail):
        rel = os.path.relpath(folder, root).replace("\\", "/")
        prefix = "" if rel == "." else rel + "/"
        for name in names:
            files[prefix + name] = os.path.getsize(os.path.join(folder, name))
        if not dirs and not names and prefix:
            empty.append(rel)
    return files, sorted(empty)


def _sha256(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(_CHUNK), b""):
            digest.update(chunk)
    return digest.hexdigest()


def compare_save(save_dir: str, template_dir: str) -> SlimSave:
    """Which files of ``save_dir`` the template holds with the same content (sha256 over
    both files, never size and time). A missing template leaves every file kept."""
    files, empty = _list_tree(save_dir)
    template = _list_tree(template_dir)[0] if os.path.isdir(template_dir) else {}
    by_size: Dict[int, List[str]] = {}
    for rel in sorted(template):
        by_size.setdefault(template[rel], []).append(rel)
    hashes: Dict[str, str] = {}

    def template_hash(rel: str) -> str:
        if rel not in hashes:
            hashes[rel] = _sha256(_native(template_dir, rel))
        return hashes[rel]

    kept: List[Dict[str, Any]] = []
    unchanged: List[Dict[str, Any]] = []
    for rel in sorted(files):
        size = files[rel]
        row = {"path": rel, "bytes": size, "sha256": _sha256(_native(save_dir, rel))}
        # Its own path first: a file that did not move is never recorded as another one.
        same_size = sorted(by_size.get(size, ()), key=lambda t: t != rel)
        twin = None if rel in ALWAYS_KEPT else next(
            (t for t in same_size if template_hash(t) == row["sha256"]), None)
        if twin is None:
            kept.append(row)
        else:
            unchanged.append(row if twin == rel else dict(row, template=twin))
    return SlimSave(save_dir, template_dir, tuple(kept), tuple(unchanged), tuple(empty),
                    tuple(sorted(set(template) - set(files))))


def build_manifest(slim: SlimSave, run_id: str, template_name: str) -> Dict[str, Any]:
    return {"schema": MANIFEST_SCHEMA, "runId": run_id,
            "saveName": os.path.basename(os.path.normpath(slim.save_dir)),
            "template": template_name, "templateDir": os.path.abspath(slim.template_dir),
            "keptBytes": slim.kept_bytes, "unchangedBytes": slim.unchanged_bytes,
            "kept": list(slim.kept), "unchanged": list(slim.unchanged),
            "emptyDirs": list(slim.empty_dirs), "removedFromTemplate": list(slim.removed)}


def serialize_manifest(manifest: Dict[str, Any]) -> str:
    """JSON with one line for each file, so two manifests can be compared as text."""
    parts = []
    for key, value in manifest.items():
        if isinstance(value, list) and value:
            text = "[\n  %s\n ]" % ",\n  ".join(json.dumps(v) for v in value)
        else:
            text = json.dumps(value)
        parts.append(" %s: %s" % (json.dumps(key), text))
    return "{\n%s\n}\n" % ",\n".join(parts)


def write_slim_save(slim: SlimSave, dst: str, run_id: str, template_name: str,
                    tmp_suffix: str = hlib.SAVE_SNAPSHOT_TMP_SUFFIX) -> None:
    """Copy the kept files and the manifest to ``dst`` through a temporary name, so a run
    killed on the way leaves no folder that reads as a save. Copies, never links."""
    tmp = dst + tmp_suffix
    shutil.rmtree(tmp, ignore_errors=True)
    try:
        os.makedirs(tmp)
        for row in slim.kept:
            target = _native(tmp, row["path"])
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(_native(slim.save_dir, row["path"]), target)
        with open(os.path.join(tmp, MANIFEST_NAME), "w", encoding="utf-8", newline="\n") as fh:
            fh.write(serialize_manifest(build_manifest(slim, run_id, template_name)))
        replace_patiently(tmp, dst)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def read_manifest(slim_dir: str) -> Dict[str, Any]:
    path = os.path.join(slim_dir, MANIFEST_NAME)
    try:
        with open(path, "r", encoding="utf-8") as fh:
            manifest = json.load(fh)
    except (OSError, ValueError) as exc:
        raise SlimSaveError("%s is not readable (%s)" % (path, exc))
    if not isinstance(manifest, dict) or manifest.get("schema") != MANIFEST_SCHEMA:
        raise SlimSaveError("%s is not a %s manifest" % (path, MANIFEST_SCHEMA))
    return manifest


def _safe_rel(rel: Any) -> str:
    parts = rel.split("/") if isinstance(rel, str) else [""]
    if any(p in ("", ".", "..") or "\\" in p or ":" in p for p in parts):
        raise SlimSaveError("unsafe path in the manifest: %r" % (rel,))
    return rel


def _inside(path: str, folder: str) -> bool:
    path, folder = (os.path.normcase(os.path.realpath(p)) for p in (path, folder))
    return path == folder or path.startswith(folder + os.sep)


def rebuild_save(slim_dir: str, out_dir: str,
                 template_dirs: Sequence[str] = ()) -> Dict[str, int]:
    """Put the whole produced save together in ``out_dir`` (which must not exist): the kept
    files, and every file left out copied from the template. ``template_dirs`` are searched
    first, then the manifest's own; a file counts only when its hash is the recorded one, so
    a template that was staged again since is caught, never mixed in. Raises
    ``SlimSaveError`` and leaves no ``out_dir`` when a file cannot be found."""
    # A trailing separator would put the temporary folder inside the one to be written.
    out_dir = os.path.abspath(out_dir)
    manifest = read_manifest(slim_dir)
    sources = [d for d in list(template_dirs) + [manifest.get("templateDir")]
               if d and os.path.isdir(d)]
    if os.path.exists(out_dir):
        raise SlimSaveError("%s exists already" % out_dir)
    for folder in sources + [slim_dir]:
        if _inside(out_dir, folder):
            raise SlimSaveError("%s is inside %s, which is only read" % (out_dir, folder))
    tmp = out_dir + ".rebuild-tmp"
    shutil.rmtree(tmp, ignore_errors=True)
    bad: List[str] = []
    try:
        os.makedirs(tmp)
        for rel in manifest["emptyDirs"]:
            os.makedirs(_native(tmp, _safe_rel(rel)), exist_ok=True)
        for rows, folders in ((manifest["kept"], [slim_dir]), (manifest["unchanged"], sources)):
            for row in rows:
                rel = _safe_rel(row["path"])
                name = _safe_rel(row.get("template", rel))
                target = _native(tmp, rel)
                os.makedirs(os.path.dirname(target), exist_ok=True)
                for folder in folders:
                    src = _native(folder, name)
                    if (os.path.isfile(src) and os.path.getsize(src) == row["bytes"]
                            and _sha256(src) == row["sha256"]):
                        shutil.copy2(src, target)
                        break
                else:
                    bad.append(name)
        if bad:
            raise SlimSaveError(
                "%d file(s) missing or changed since the run, first: %s (searched: %s)"
                % (len(bad), ", ".join(bad[:5]), ", ".join(sources) or "no template folder"))
        replace_patiently(tmp, out_dir)
    except (KeyError, TypeError) as exc:
        raise SlimSaveError("malformed manifest in %s (%r)" % (slim_dir, exc))
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    return {"files": len(manifest["kept"]) + len(manifest["unchanged"]),
            "fromTemplate": len(manifest["unchanged"]),
            "bytes": manifest["keptBytes"] + manifest["unchangedBytes"]}


# ---------------------------------------------------------------------------
# The logs.
# ---------------------------------------------------------------------------


def where_text(target: str) -> str:
    return ("%s\n\nThe KSP.log of this run is kept once, gzipped, at the path in the first line\n"
            "(harness/README.md, \"Flights on a local fixture are kept slim\").\n"
            % os.path.abspath(target))


def write_where(folder: str, target: str, name: str = "KSP.log") -> str:
    """Leave the pointer to ``target`` in ``folder``, replacing an older one."""
    path = os.path.join(folder, name + WHERE_SUFFIX)
    tmp = path + ".harness-tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(where_text(target))
    replace_patiently(tmp, path)
    return path


def resolve_log(path: str) -> Optional[str]:
    """Where the log a reader expects at ``path`` (``.../KSP.log``) is: there, gzipped beside
    it, or where ``KSP.log.where.txt`` points. None when it is nowhere."""
    for candidate in (path, path + GZ_SUFFIX):
        if os.path.isfile(candidate):
            return candidate
    try:
        with open(path + WHERE_SUFFIX, "r", encoding="utf-8") as fh:
            target = fh.readline().strip()
    except OSError:
        return None
    return target if target and os.path.isfile(target) else None


def gzip_text_bytes(path: str) -> int:
    """The uncompressed size a gzip file states in its last four bytes (modulo 4 GiB, twice
    what ``LOG_CAP_BYTES`` lets in)."""
    with open(path, "rb") as fh:
        fh.seek(-4, os.SEEK_END)
        return int.from_bytes(fh.read(4), "little")


def log_lines(path: str) -> Iterator[str]:
    """Every line of a log, plain or gzipped, one after the other and without its line end: for a
    reader that must not lose a part of a long one. Raises OSError / EOFError / zlib.error on the way."""
    opener = gzip.open if path.endswith(GZ_SUFFIX) else open
    with opener(path, "rt", encoding="utf-8", errors="replace") as fh:
        for line in fh:
            yield line.rstrip("\n")


def read_log_text(path: str) -> str:
    """A log's text, plain or gzipped, with ``\\n`` line ends. At most what the plain copy of
    any other lane would hold (hlib.ARTIFACT_LOG_*): past that, head and tail with a line
    between them. Raises OSError / EOFError."""
    head_cap, cap = hlib.ARTIFACT_LOG_HEAD_BYTES, hlib.ARTIFACT_LOG_CAP_BYTES
    opener = gzip.open if path.endswith(GZ_SUFFIX) else open
    tail: deque = deque()
    tail_bytes = dropped = 0
    with opener(path, "rb") as fh:
        head = fh.read(min(head_cap, cap))
        for chunk in iter(lambda: fh.read(_CHUNK), b""):
            tail.append(chunk)
            tail_bytes += len(chunk)
            while tail_bytes > cap - len(head) and len(tail) > 1:
                gone = len(tail.popleft())
                tail_bytes -= gone
                dropped += gone
    marker = (b"\n[harness-artifact] %d bytes left out here while reading\n" % dropped
              if dropped else b"")
    text = b"".join([head, marker] + list(tail)).decode("utf-8", "replace")
    return text.replace("\r\n", "\n").replace("\r", "\n")
