"""Unit tests for scripts/release.py: the reader of the test passes' output.

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
import subprocess
import sys
import textwrap
import unittest
from unittest import mock

SCRIPTS = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPTS)

import release  # noqa: E402

# More than a pipe holds, after a character that code page 1252 does not have.
CHILD = "import sys; sys.stdout.reconfigure(encoding='utf-8'); print('\\u2193 first'); [print('x' * 99) for _ in range(5000)]"


def run_with_a_code_page_1252_console(safe):
    """The report of run_concurrently in a process whose output is redirected on Windows. A reader that
    stops reading leaves the pass waiting on a full pipe, which the timeout turns into a failure."""
    code = textwrap.dedent("""
        import sys
        sys.path.insert(0, {scripts!r})
        import release
        if {safe}:
            release.make_output_safe(sys.stdout)
        failed = release.run_concurrently([("Debug", [sys.executable, "-c", {child!r}])])
        print("FAILED:", ascii(failed))
    """).format(scripts=SCRIPTS, safe=safe, child=CHILD)
    env = dict(os.environ, PYTHONIOENCODING="cp1252:strict", PYTHONUTF8="0")
    done = subprocess.run([sys.executable, "-c", code], env=env, stdout=subprocess.PIPE, timeout=60, check=True)
    return done.stdout.decode("utf-8", errors="replace")


class OutputReaderTests(unittest.TestCase):
    def test_a_pass_is_printed_whole_with_characters_the_console_does_not_have(self):
        out = run_with_a_code_page_1252_console(safe=True)
        self.assertIn("[Debug] \u2193 first", out)
        self.assertEqual(5000, out.count("[Debug] xxx"))
        self.assertIn("FAILED: []", out)

    def test_a_pass_whose_output_cannot_be_printed_ends_and_fails(self):
        out = run_with_a_code_page_1252_console(safe=False)
        self.assertIn("Debug (its output could not be printed: UnicodeEncodeError", out)

    def test_the_script_makes_its_output_safe_before_anything_else(self):
        stream = io.TextIOWrapper(io.BytesIO(), encoding="cp1252")
        with mock.patch.object(release.sys, "stdout", stream), \
                mock.patch.object(release, "read_version", side_effect=KeyboardInterrupt):
            with self.assertRaises(KeyboardInterrupt):
                release.main()
        self.assertEqual("utf-8", stream.encoding)


if __name__ == "__main__":
    unittest.main()
