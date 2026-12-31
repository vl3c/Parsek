# LSM-1: Parsek with the mod Loading Screen Manager

The mod shows the player's own pictures while the game starts and puts a settings entry in the main menu. Read from its
source it needs no code in Parsek (`../mod-compatibility-notes.md`, "Loading Screen Manager"); the lane is the proof. It
joined the install `modded-seamless`, so the lanes SML-1 to SML-6 now fly beside it too; SML-3 did, green
(`2026-12-30_2335`, 59 s).

In the menu pictures the card of Seamless shows its text twice, a little apart. That is Seamless's own fade: its frozen
frame holds the card, and the live text over it slides down as it goes (`Overlay.cs`, `Transitions.cs`). The mod's entry
"Loading Screen Mgr Settings" stands in the menu; Parsek's version line is under the black bar and proven by the log.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| LSM-1-loading-screen-manager | operator by the calibration discipline (modded-seamless, `eva2-lko-crewed`; green 2026-12-30, `2026-12-30_2334` at cd51002626, 69 s) | The game starts with the mod's picture list; Parsek's version line on both visits to the main menu (the mod's entry beside it is in the picture only); a live recording committed on a Quit to Main Menu that Seamless holds back; the save loaded back from the menu with it | D14 kerbin, sandbox, scene-flight |
