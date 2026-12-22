"""Committed files, read and parsed once per test process.

The suites sweep every scenario spec (and the C# source tree) from dozens of
tests. Parsing the whole spec set costs about 0.7 s, a copy of the parsed set
about 0.04 s, so each file is parsed once and every caller gets its OWN copy: a
test may mutate what it receives and no other test sees it.

Only files under `harness/` and `Source/` are kept: a temp file a test writes is
read every time it is asked for. Test-only: nothing but test modules imports this.
"""

import os
import pickle
import tomllib
import types
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
SCENARIOS_DIR = os.path.join(HARNESS_ROOT, "scenarios")
_CACHED_TREES = (HARNESS_ROOT + os.sep,
                 os.path.join(os.path.dirname(HARNESS_ROOT), "Source") + os.sep)

_TOML = {}
_TEXT = {}


def load_toml(source):
    """The parsed TOML of `source` (a path, or a file object opened from one)."""
    path = os.path.abspath(getattr(source, "name", source))
    blob = _TOML.get(path)
    if blob is None:
        with open(path, "rb") as fh:
            parsed = tomllib.load(fh)
        if not path.startswith(_CACHED_TREES):
            return parsed
        blob = _TOML[path] = pickle.dumps(parsed, pickle.HIGHEST_PROTOCOL)
    return pickle.loads(blob)


def share_toml(*modules):
    """For a `setUpModule`: the `tomllib.load` of each production module answers from
    this cache until the test module is done. The runner's own admission path and the
    tools read the whole spec set per call, and a test module makes dozens of calls."""
    for module in modules:
        shared = types.SimpleNamespace(load=load_toml, loads=tomllib.loads,
                                       TOMLDecodeError=tomllib.TOMLDecodeError)
        patcher = mock.patch.object(module, "tomllib", shared)
        patcher.start()
        unittest.addModuleCleanup(patcher.stop)


def read_text(path, encoding="utf-8"):
    """The text of `path`. A str is immutable, so every caller shares it."""
    key = (os.path.abspath(path), encoding)
    text = _TEXT.get(key)
    if text is None:
        with open(key[0], "r", encoding=encoding) as fh:
            text = fh.read()
        if key[0].startswith(_CACHED_TREES):
            _TEXT[key] = text
    return text


def scenario_names():
    """The committed spec file names, sorted. Never empty: a sweep over nothing
    would pass with nothing checked."""
    names = sorted(n for n in os.listdir(SCENARIOS_DIR) if n.endswith(".toml"))
    if not names:
        raise AssertionError("no committed scenario specs under %s" % SCENARIOS_DIR)
    return names
