# LVF-1 to LVF-4: what happens to the flight being flown when the player goes to another time

The live proof of LIVE-FLIGHT-AT-A-REWIND, FORWARD-REFUSED-IN-FLIGHT, LEAVE-ANYWAY-AT-THE-ALTIMETER-KEEPS-THE-FLIGHT
and PAD-SHIP-LOST-BY-A-REWIND-STAYS-PAID. WTT-3 changed with them: its press in the air, which it was proven with, is
now refused, and it warps from orbit. Its older row in `../autotest-status.md` stands for the first proof; the new
steps flew on 2027-01-01_2102, product right, red on a window for the press's clock that was 2 s off, re-flight owed.
RDC-2 (green on this branch, 2027-01-01_2049) is the same Re-Fly with a crashed flight that waits.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LVF-1-refly-from-a-running-flight | operator by the calibration discipline (stock-tree) | **FLOWN 2027-01-01_2035**, every step and pattern met, red on the file count alone (three files of dropped one-point debris wait for the collector), window re-read, re-flight owed. A Re-Fly started while another ship is flown and recorded: refused in the air with KSP's own sentence, the flight going on; in orbit the flight is saved first and the Re-Fly flies and merges in its own mission. | D1 auto-merge; D5 controlled-decoupled-child; D9 rewind-to-separation; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| LVF-2-rewind-and-forward-from-a-running-flight | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2027-01-01_2054**, attempt 1. The same for a rewind to a launch; then Forward from a third running flight moves the clock to the saved one while the third goes on being recorded, and the saved flight's ship is real at its end. | D1 auto-merge; D6 basic-playback; D9 rewind-to-launch, fast-forward; D14 kerbin, sandbox, scene-ksc, scene-editor, scene-flight |
| LVF-3-pad-ship-lost-by-a-rewind-is-not-paid | operator by the calibration discipline (stock-tree) | **FLOWN 2027-01-01_2043**, funds equal, red on RecordsDepth alone (known for this host, now declared), re-flight owed. A new ship waits unflown on the pad while the player rewinds to an earlier mission: its launch price is given back, and `careerCompare` finds the career after that launch date equal to the one before the launch. | D8 funds; D9 rewind-to-launch; D14 kerbin, career, scene-ksc, scene-editor, scene-flight |
| LVF-4-leave-anyway-at-the-altimeter | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2027-01-01_2100**, attempt 1. The altimeter's Space Center button with a recorded kerbal on the ladder, then stock's Leave Anyway: the flight since the last save is gone from the recordings, files included. | D1 auto-record-eva, discard-rollback; D14 kerbin, sandbox, scene-flight, scene-ksc |
