# Frozen kerbals (DeepFreeze, USI Life Support)

Owner's go 2026-12-28 (card "Should Parsek support DeepFreeze, so frozen kerbals no longer count as
dead?": yes). Two mods can put a kerbal to sleep aboard his ship: DeepFreeze with its freezers, and USI
Life Support with its CryoTank. Both take him out of his seat, so to stock KSP he is aboard no ship.
Built from the public source of both mods; nothing of their code is copied. Flown by lane FRZ-1.

## 1. Rules

1. **Frozen means aboard.** A kerbal frozen in a ship belongs to that ship, exactly as if he sat in it.
   He is not dead, not missing and not free.
2. **He is held like the rest of the crew.** When the flight is saved he is kept for it, by the same rules
   as a kerbal in a seat. A recovered ship brings him home and ends the hold. A later flight that takes the
   ship over takes him with it.
3. **The ship comes back with him still frozen,** in the part he was frozen in, wherever Parsek puts a
   recorded ship into the world: at the end of its replay, after a rewind, after a Re-Fly.
4. **Taking a ship out of the world harms nobody.** When Parsek removes a ship (a rewind, a Re-Fly, a ship
   held back until its date), the kerbals frozen in it are freed first. Without that the mod would kill them
   with their ship. A kerbal Parsek cannot freeze again, because the mod is gone, is free and alive.
5. **Death stays death.** A failed thaw, no power with the mod's deadly setting on, or a ship destroyed
   with him aboard: he is dead, as the mod says.
6. **Thawed is an ordinary kerbal.** Thawed while a flight is recorded, he is in his seat again and nothing
   of the freeze is left on him.
7. **One kerbal, one place.** A ship that comes back does not freeze a kerbal who is alive aboard another
   ship by then, as it does not seat him.
8. **Old recordings stay as they are.** A flight saved before 1.0.7 with a DeepFreeze kerbal frozen at its
   end does not name him, so he still counts as lost there. A CryoTank keeps the names in the part.

**A rewind to a moment in the middle of a freeze or a thaw** follows from these rules. Both take DeepFreeze a
few seconds, and the game often starts recording inside them, because a freeze uses Glykerol. He is not lost
and never there twice: the rewind takes the ship out and frees him, awake, and he comes back with it once, as
he was at the end of the recording. A freeze under way is ordinary crew in his seat until its last step. A
thaw under way has him on DeepFreeze's list, already `Assigned` but in no seat, so a release makes him
`Available` too (`FrozenCrewReader.MustBeFreed`).

A freeze or a thaw writes nothing on the Timeline, and Parsek does not press either button: on a replay
nobody is frozen or thawed.

## 2. Limits

- In the cabin view of a watched ship the seat of a kerbal frozen in flight is empty from then on.
- The Cryofreezer's outside doors, which move only with JSI Advanced Transparent Pods installed, stay shut
  on replays.
- Recovering a ship ends the hold on a kerbal frozen in its CryoTank, but USI Life Support itself leaves him
  Missing, with or without Parsek: thaw him first. DeepFreeze wakes its kerbals at a recovery, or leaves
  them for its own thaw button at the space center, as its AutoRecover setting says.
- DeepFreeze's own timers and its count of power use follow the mod's data, so after a rewind they start
  from the rewind point, as with every life support mod.

## 3. Where each mod keeps him

| | DeepFreeze 1.33.0.3 | USI Life Support 112.0.1 |
|---|---|---|
| Who is frozen | `DFGameSettings` in the mod's own scenario: `KerbalInfo` by name with ship guid and part flight id, `PartInfo` per freezer, `VesselInfo` per ship | in the part: `ModuleCryoFreezer.KerbalName`, split by `\|`, while `FreezerEngaged` |
| His roster entry | `Unowned` and `Dead` | `Crew` and `Missing` |
| When his ship is removed | `onVesselWillDestroy` kills everybody listed under it | nothing |

## 4. How it is built

- **Capture.** Every ship snapshot notes who is frozen aboard in an optional node, `PARSEK_FROZEN_CREW`
  (`Crew/FrozenCrewSnapshot.cs`), with the mod's own entries beside the name.
  `CrewReservationManager.ExtractCrewFromSnapshot` lists them with the seated crew, so every reader of a
  snapshot's crew (end states, start and end crew, reservations, hand-overs) sees them aboard without a rule
  of its own. `InferCrewEndState` has no case for them.
- **Release** (rule 4). `FrozenCrewKeeper.Release` before each removal of a live ship,
  `FrozenCrewReader.ReleaseInSave` where a ship is cut out of a save file before the load: the mod's entries
  go, the kerbal is of the crew and `Available` again. It is never called for a ship that is really lost.
- **Restore** (rule 3). `FrozenCrewKeeper.Restore` after each spawn from a snapshot: the entries go back
  under the new ship guid and part ids, the roster gets the mod's own state. The spawn passes for dead,
  duplicate and reserved crew run over the frozen ones first (`VesselSpawner.PrepareFrozenCrew`), and stand-in
  names map both ways as for seats.
- **DeepFreeze's list** is read and written through the mod's own `Save` and `Load` methods by name
  (`Crew/DeepFreezeBook.cs`). A build of the mod where these are missing is logged once by `SupportedMods`,
  and Parsek then does what it did without the support.
- Without either mod installed, nothing is read or written.

## 5. Tests

`FrozenCrewTests` (capture, names, list, release in a save, also one made during a freeze or a thaw,
spawn copy, stand-ins). Lane
`FRZ-1-frozen-crew-across-rewind` on `modded-cryo`: status in `autotest-status/2026-12-28-frozen-crew.md`.
Not flown: a Re-Fly and a ship held back for a later flight, a failed thaw, an emergency thaw.
