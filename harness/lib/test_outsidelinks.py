"""outsidelinks: a copy that shares a folder or a file with a game outside the
umbrella is found, and run.py refuses to fly it. Temp trees only.

    python -m unittest discover -s harness/lib
"""

import os
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
for _p in (os.path.dirname(HERE), HERE):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import outsidelinks  # noqa: E402
import run  # noqa: E402


def _write(path, data=b"x"):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(data)


def _link_dir(target, link):
    os.makedirs(os.path.dirname(link), exist_ok=True)
    if os.name == "nt":
        subprocess.run(["cmd", "/c", "mklink", "/J", link, target], check=True, capture_output=True)
    else:
        os.symlink(target, link, target_is_directory=True)


class _Tree(unittest.TestCase):

    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = os.path.realpath(tmp.name)
        self.um = os.path.join(self.root, "umbrella")
        self.copy = os.path.join(self.um, "automation", "copy")
        self.dev = os.path.join(self.um, "dev", "GameData")
        self.other = os.path.join(self.root, "umbrella-steam", "GameData")
        _write(os.path.join(self.copy, "GameData", "Mod", "a.cfg"))
        _write(os.path.join(self.dev, "Squad", "squadcorefx.ksp"))
        _write(os.path.join(self.other, "Squad", "squadcorefx.ksp"))
        _write(os.path.join(self.other, "Mod", "a.cfg"))

    def _names(self, path):
        """hard_link_names for any system: the tree's files that are the same file."""
        st = os.stat(path)
        out = []
        for r, _, names in os.walk(self.root):
            out += [os.path.join(r, n) for n in names
                    if os.path.samestat(os.lstat(os.path.join(r, n)), st)]
        return out

    def _find(self, **kw):
        kw.setdefault("names_of", self._names)
        return outsidelinks.find(self.copy, [self.um], **kw)

    def _rel(self, links):
        return [(l.kind, os.path.relpath(l.path, self.um).replace(os.sep, "/")) for l in links]


class FindTests(_Tree):

    def test_links_inside_the_umbrella_are_fine(self):
        _link_dir(os.path.join(self.dev, "Squad"), os.path.join(self.copy, "GameData", "Squad"))
        os.link(os.path.join(self.dev, "Squad", "squadcorefx.ksp"),
                os.path.join(self.copy, "shared.assets"))
        self.assertEqual(self._find(), [])

    def test_a_junction_out_is_found_also_beside_a_folder_with_the_same_beginning(self):
        # "umbrella-steam" starts with "umbrella"; it is still another folder.
        _link_dir(os.path.join(self.other, "Squad"), os.path.join(self.copy, "GameData", "Squad"))
        self.assertEqual(self._rel(self._find()), [("junction", "automation/copy/GameData/Squad")])

    def test_a_hard_link_out_is_found(self):
        os.link(os.path.join(self.other, "Mod", "a.cfg"),
                os.path.join(self.copy, "GameData", "Mod", "b.cfg"))
        links = self._find()
        self.assertEqual(self._rel(links), [("hard-link", "automation/copy/GameData/Mod/b.cfg")])
        self.assertEqual(links[0].target, os.path.join(self.other, "Mod", "a.cfg"))
        self.assertIn("1 path(s) lead outside", outsidelinks.describe(links))

    def test_what_an_inside_link_leads_to_is_searched_too(self):
        os.link(os.path.join(self.other, "Mod", "a.cfg"), os.path.join(self.dev, "Squad", "a.cfg"))
        _link_dir(os.path.join(self.other, "Mod"), os.path.join(self.dev, "Squad", "Deep"))
        _link_dir(os.path.join(self.dev, "Squad"), os.path.join(self.copy, "GameData", "Squad"))
        self.assertEqual(self._rel(self._find()),
                         [("junction", "dev/GameData/Squad/Deep"), ("hard-link", "dev/GameData/Squad/a.cfg")])

    def test_a_link_back_to_the_copy_ends(self):
        _link_dir(self.copy, os.path.join(self.copy, "GameData", "Loop"))
        self.assertEqual(self._find(), [])

    def test_the_limit(self):
        for i in range(4):
            os.link(os.path.join(self.other, "Mod", "a.cfg"), os.path.join(self.copy, "%d.cfg" % i))
        self.assertEqual(len(self._find(limit=3)), 3)
        self.assertEqual(len(self._find(limit=None)), 4)

    def test_a_missing_copy_has_no_links(self):
        self.assertEqual(outsidelinks.find(os.path.join(self.um, "none"), [self.um]), [])

    def test_names_that_cannot_be_read_are_reported_on_windows(self):
        os.link(os.path.join(self.dev, "Squad", "squadcorefx.ksp"), os.path.join(self.copy, "b"))
        kinds = [l.kind for l in self._find(names_of=lambda p: None)]
        self.assertEqual(kinds, ["unknown"] if os.name == "nt" else [])

    @unittest.skipUnless(os.name == "nt", "lists hard links through the Windows API")
    def test_the_system_lists_every_name(self):
        a = os.path.join(self.other, "Mod", "a.cfg")
        b = os.path.join(self.copy, "GameData", "Mod", "b.cfg")
        os.link(a, b)
        self.assertEqual({os.path.normcase(n) for n in outsidelinks.hard_link_names(b)},
                         {os.path.normcase(a), os.path.normcase(b)})
        self.assertEqual(self._rel(outsidelinks.find(self.copy, [self.um])),
                         [("hard-link", "automation/copy/GameData/Mod/b.cfg")])

    def test_a_target_is_judged_before_the_link_is_made(self):
        squad = os.path.join(self.dev, "Squad")
        self.assertEqual(outsidelinks.leads_outside(squad, [self.um]), [])
        self.assertEqual([l.kind for l in outsidelinks.leads_outside(self.other, [self.um])], ["junction"])
        _link_dir(os.path.join(self.other, "Mod"), os.path.join(squad, "Deep"))
        self.assertEqual(len(outsidelinks.leads_outside(squad, [self.um])), 1)


class AdmitTests(_Tree):

    def _admit(self):
        with mock.patch.object(run, "read_manifest", return_value=({"components": {}}, False)), \
                mock.patch.object(run, "build_expected_from_manifest", return_value={}), \
                mock.patch.object(run, "_reference_dll_drift", return_value=None), \
                mock.patch.object(run.provlib, "compare_manifest", return_value=[]):
            return run.admit_instance_dir("steam-mirror", self.copy, self.um, mock.Mock())

    def test_run_refuses_a_copy_that_leads_out(self):
        self.assertTrue(self._admit()[0].admitted)
        _link_dir(os.path.join(self.other, "Squad"), os.path.join(self.copy, "GameData", "Squad"))
        admission, diff, _ = self._admit()
        self.assertFalse(admission.admitted)
        self.assertEqual(admission.subkind, "drift")
        self.assertEqual(len(diff), 1)
        self.assertTrue(diff[0]["field"].startswith("outsideLink."))


if __name__ == "__main__":
    unittest.main()
