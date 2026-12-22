"""Results the architecture tools hand to each other between two steps of one CI job.

A main push runs the compiled-IL suite and then builds the metrics row
(metrics.py) from the same Parsek.dll and source tree. With PARSEK_ARCH_CACHE
naming a folder, the first process to build a result stores it there and the
second reads it. Unset (a local run, a pull request), `cached` just builds.

A result is found only by the content it was built from: the assembly's bytes,
every scanned source file's path and bytes, every tool and settings file in
this folder, and the Python version. Anything else is a miss, and so is an
entry that does not load. The entries are pickles, so the folder must be one
that only this job writes: the workflow puts it under RUNNER_TEMP, which the
runner empties for every job, never in a cache shared between runs.
"""

from __future__ import annotations

import functools
import hashlib
import os
import pickle
import sys
from pathlib import Path

ENV = "PARSEK_ARCH_CACHE"
TOOLS = Path(__file__).resolve().parent
TOOL_SUFFIXES = (".py", ".toml", ".json")


def _add_file(digest, name, path):
    data = Path(path).read_bytes()
    digest.update(("%s\0%d\0" % (name, len(data))).encode("utf-8"))
    digest.update(data)


@functools.lru_cache(maxsize=None)
def inputs_digest(dll, source_root, modules, tools=TOOLS):
    """The hex digest of everything a result over (assembly, source tree, module map) depends on."""
    import archview  # noqa: PLC0415

    digest = hashlib.sha256(sys.version.encode("utf-8"))
    for path in sorted(Path(tools).iterdir()):
        if path.suffix in TOOL_SUFFIXES:
            _add_file(digest, path.name, path)
    _add_file(digest, "modules", modules)
    _add_file(digest, "dll", dll)
    for rel in archview.iter_source_files(Path(source_root)):
        _add_file(digest, rel.as_posix(), Path(source_root) / rel)
    return digest.hexdigest()


def cached(kind, dll, source_root, modules, build):
    """build(), or the result a process of this job stored for the same `kind` and inputs."""
    folder = os.environ.get(ENV)
    if not folder:
        return build()
    entry = Path(folder) / ("%s-%s.pickle" % (kind, inputs_digest(str(dll), str(source_root), str(modules))))
    try:
        result = pickle.loads(entry.read_bytes())
        print("job cache: read %s" % entry.name, file=sys.stderr)
        return result
    except FileNotFoundError:
        pass
    except Exception as error:  # noqa: BLE001 (any unreadable entry is a miss)
        print("job cache: %s does not load (%r), building it" % (entry.name, error), file=sys.stderr)
    result = build()
    entry.parent.mkdir(parents=True, exist_ok=True)
    partial = entry.with_name("%s.%d.tmp" % (entry.name, os.getpid()))
    partial.write_bytes(pickle.dumps(result, pickle.HIGHEST_PROTOCOL))
    os.replace(partial, entry)
    print("job cache: stored %s" % entry.name, file=sys.stderr)
    return result
