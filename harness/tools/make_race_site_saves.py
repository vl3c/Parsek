"""Scratch branch mp/flight-r2-03-04 only, never merged. Fills fixtures/local-saves/race-site-<1..3> with
the committed career fixture plus a hand-written race mark for that home slot."""
import os, shutil
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "fixtures", "saves", "cs-career-contracts")
MARK = """	SCENARIO
	{
		name = ParsekRaceScenario
		scene = 7, 5, 8, 6
		raceLinkFormat = 1
		raceId = flight_r2
		playerId = player%d
		siteSlot = %d
		siteTableId = kerbin-equator-%d
		ladderId = none
		dateUnit = kerbin
		calendar = kerbin
		alternateSites = False
		gameMode = CAREER
		difficultyDigest = none
	}
"""
for name, slot, table in ((1, 1, 1), (2, 2, 1), (3, 3, 1), (9, 1, 9)):
    dst = os.path.join(ROOT, "fixtures", "local-saves", "race-site-%d" % name)
    shutil.rmtree(dst, ignore_errors=True)
    shutil.copytree(SRC, dst)
    path = os.path.join(dst, "persistent.sfs")
    with open(path, encoding="utf-8", newline="") as f:
        text = f.read()
    eol = "\r\n" if "\r\n" in text else "\n"
    for key in ("kscComplete", "editorComplete", "tsComplete"):
        assert text.count(key + " = False") == 1, key
        text = text.replace(key + " = False", key + " = True")
    if name == 9:  # the same save without the mark, to load after the refusal
        with open(os.path.join(dst, "normal.sfs"), "w", encoding="utf-8", newline="") as f:
            f.write(text)
    at = text.index("\tSCENARIO" + eol)
    text = text[:at] + (MARK % (slot, slot, table)).replace("\n", eol) + text[at:]
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)
    print("wrote", dst)
