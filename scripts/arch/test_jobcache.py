"""Tests for jobcache.py: a stored result is used only for the inputs it was built from."""

import contextlib
import io
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))

import jobcache  # noqa: E402


class JobCacheTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.source = self.root / "src"
        (self.source / "Core").mkdir(parents=True)
        (self.source / "Core" / "Thing.cs").write_text("class Thing { }", encoding="utf-8")
        self.dll = self.root / "Parsek.dll"
        self.dll.write_bytes(b"dll one")
        self.modules = self.root / "modules.toml"
        self.modules.write_text("x = 1\n", encoding="utf-8")
        self.cache = self.root / "cache"
        self.builds = 0

    def get(self, kind="facts", cache=True):
        jobcache.inputs_digest.cache_clear()  # a new process

        def build():
            self.builds += 1
            return {"build": self.builds}

        env = {jobcache.ENV: str(self.cache) if cache else ""}
        with mock.patch.dict(os.environ, env), contextlib.redirect_stderr(io.StringIO()):
            return jobcache.cached(kind, self.dll, self.source, self.modules, build)["build"]

    def test_a_second_process_reads_the_first_ones_result(self):
        self.assertEqual([self.get(), self.get()], [1, 1])

    def test_without_a_folder_every_call_builds_and_nothing_is_written(self):
        self.assertEqual([self.get(cache=False), self.get(cache=False)], [1, 2])
        self.assertFalse(self.cache.exists())

    def test_every_input_is_part_of_the_key(self):
        def add_file():
            (self.source / "Core" / "Other.cs").write_text("class Other { }", encoding="utf-8")

        changes = {
            "the assembly": lambda: self.dll.write_bytes(b"dll two"),
            "a source file": lambda: (self.source / "Core" / "Thing.cs").write_text("class Thinh { }", encoding="utf-8"),
            "a new source file": add_file,
            "a renamed source file": lambda: (self.source / "Core" / "Other.cs").rename(self.source / "Core" / "More.cs"),
            "the module map": lambda: self.modules.write_text("x = 2\n", encoding="utf-8"),
        }
        self.assertEqual(self.get(), 1)
        for expected, (label, change) in enumerate(changes.items(), 2):
            with self.subTest(label):
                change()
                self.assertEqual([self.get(), self.get()], [expected, expected])

    def test_a_tool_change_is_part_of_the_key(self):
        tools = self.root / "tools"
        tools.mkdir()
        digests = set()
        for name, text in (("a.py", "1"), ("a.py", "2"), ("pins.toml", "1"), ("pins.toml", "2"), ("notes.md", "1")):
            (tools / name).write_text(text, encoding="utf-8")
            jobcache.inputs_digest.cache_clear()
            digests.add(jobcache.inputs_digest(str(self.dll), str(self.source), str(self.modules), tools))
        self.assertEqual(len(digests), 4)  # the .md file is no tool

    def test_two_kinds_do_not_share_an_entry(self):
        self.assertEqual([self.get("facts"), self.get("semantic"), self.get("facts")], [1, 2, 1])

    def test_a_damaged_entry_is_rebuilt(self):
        self.assertEqual(self.get(), 1)
        for entry in self.cache.iterdir():
            entry.write_bytes(b"not a pickle")
        self.assertEqual([self.get(), self.get()], [2, 2])


if __name__ == "__main__":
    unittest.main()
