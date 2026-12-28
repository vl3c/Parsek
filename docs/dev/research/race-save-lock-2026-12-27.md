# Can a multiplayer save be made to open only with Parsek? (R7-11, 2026-12-27)

Read in the decompiled KSP 1.12.5 (`Assembly-CSharp.dll`) and in the source of KSPCommunityFixes (51b2d2c). Lane
RACE-42 proves it in the game with Parsek, and the last section without. The idea: the save file names a KSP version that KSP refuses, and
Parsek puts the real one back before stock reads it.

**Answer:** yes, with `0.0.0.Parsek` as the version. A plain version below 0.21.0 is refused too, but it is not safe (see below).

## Every way a save is written

| Who | Stock method | Lock |
| --- | --- | --- |
| Autosave, scene change, F5, named save, Save in the pause menus, a new game, other mods, Parsek | `GamePersistence.SaveGame(Game, ...)`: `Game.Save` into a node, the node to the file, then the `.loadmeta` | Set in the node after `Game.Save`, for the game being saved only |
| Launch and revert to the editor | `GamePersistence.SaveGame(GameBackup, ...)`: writes the kept node, no `.loadmeta` | Set for the write and taken off again: stock reverts from the same node |
| The `Backup` folder | `SaveMode.BACKUP` copies the file that is there | The copy has what the file had |
| Parsek's rewind and Re-Fly quicksaves, the pre-Parsek copy | file copies, `ConfigNode.Load` and `Save` | Stays as it was |
| Mission checkpoints (Making History) | their own code | None; no multiplayer game is a mission |
| Anything else that writes the file | - | None until the next save |

`Game.Save` also runs for the revert states, for copies in memory and for `ToString`. Those get no lock.

## Every way a save is read

| Who | Stock path | Refused at `0.0.0.Parsek` without Parsek | Where Parsek opens it |
| --- | --- | --- | --- |
| Resume Saved, Continue a game | `LoadSFSFile`, `KSPUpgradePipeline.Process`, `LoadGameCfg` | Yes. The upgrade throws on the version, before it changes anything | `LoadSFSFile`, so the upgrade sees the real version |
| F9, Alt+F9, Load in flight | the same, in `QuickSaveLoad` | Yes, the same way | the same |
| Load at the Space Center | the same, in `KSCPauseMenu` | Yes, the same way | the same |
| Every scene (Space Center, Tracking Station, editor, flight), scenarios, kRPC, Parsek's rewind and Re-Fly | `LoadGame`: `LoadSFSFile`, `LoadGameCfg`, no upgrade | Yes: `Game(ConfigNode)` is not compatible, `LoadGame` gives null | the same |
| The same with KSPCommunityFixes, `SceneLoadSpeedBoost`, on by default | `LoadGameCfg` with the node of the last save, no file | - | `LoadGameCfg` |
| The list in the Load windows | the `.loadmeta` when its time fits the save, else `LoadGame` and a new `.loadmeta` | Yes, both ways: "incompatible" | `PlayerProfileInfo.Load` |
| Revert to launch | the kept node in memory | - | It never has the lock |

The Load button of an incompatible save is not grey. A click asks "Confirmation Needed: Save is incompatible with this version of
KSP. Are you sure you want to continue?". Ok throws as in the table, so nothing loads, nothing says why, and the question stays
until Cancel. In the Load window of the Space Center it leaves the window stuck too (last section).

## Holes, and what closes them

| Hole | Closed by |
| --- | --- |
| Every upgrade step of stock starts at 0.21.0 and refuses an older save, but one step of a mod that accepts it is enough: the save is then set to 0.21.0, every old step runs over a save of today, and stock writes it back. That would damage the save | `0.0.0.Parsek`: `new Version(...)` throws on it before any step is asked. The list and `Game(ConfigNode)` read three numbers, or none, and refuse it |
| `SpaceCenterMain.Start` writes a new `persistent.sfs` over one that it cannot load. A lock Parsek itself could not open would lose the save | Nothing is locked unless both patches that open a locked save applied. A lost or damaged kept version falls back to `versionFull`, then to 1.12.5 |
| A KSP without Parsek rewrites the `.loadmeta` with `0.0.0` and no counts | Such a list file is not believed: stock reads the save again and writes a new one |
| A failed write, a crash, Parsek removed | The version is one line; the user guide says what to put there |

Craft files and the flight state have versions of their own, which stay as they are. The harness reads no save's version.
RACE-42 runs stock's code with Parsek's readers off, which is the same code on the same file.

## In the game, without Parsek

Tried on 2026-12-28 in the `stock-tree` copy with Parsek taken out (KSPCommunityFixes and MechJeb still in), with copies of RACE-49's
save: `harness/tools/save_without_parsek.py`, result `REFUSED, UNCHANGED`.

| Way in | What the player sees |
| --- | --- |
| Main menu, Resume Saved | The row says "Save incompatible" and can be picked. Load asks as above; Ok throws `FormatException` and the question stays |
| The same, for a save copied over by hand (its `.loadmeta` is older than the file) | The same. KSP reads the save again and writes a new `.loadmeta` |
| `GamePersistence.LoadGame` on it | Null, and "The persistent SFS file is incompatible with this version of KSP." |
| Space Center, Load, a locked quicksave | The same question, and Ok throws. Then the Load window cannot be closed any more: stock takes the pause menu away before it reads the file, and Cancel throws on the menu that is gone (`KSCPauseMenu.onLoadDialogDismiss`). The window was still there in flight afterwards; no file is touched. It takes a locked quicksave in the folder of a save without the lock, so a file copied there by hand: a multiplayer save does not get to the Space Center at all |
| Flight, quickload of a locked quicksave | `FormatException`, the flight goes on |
| The same kind of save without the lock | It opens |

Every file of the two locked saves and of the locked quicksave was hashed before and after: the same, but for the new `.loadmeta`
of the copied one.
