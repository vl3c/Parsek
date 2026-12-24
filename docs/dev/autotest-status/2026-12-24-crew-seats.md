# Kerbals in their recorded seats in the cabin view

**IVA-2 authored, not yet green: two kerbals change cabins in a recorded flight and the cabin view of its rewatch follows them; a visit with only such a move is dropped** (PR 3689, todo CREW-SEATS-IN-CABIN-VIEW, `parsek-flight-recorder-design.md` 4.15). LAB-2's host on `stock-minimal`: the LABX Orbital Lab with Valentina in its pod and Bob in its lab, two crew transfers, the visit's third, then a Mission Rewatch from both cabins with a picture before and after each move.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| IVA-2-kerbal-changes-cabin | operator by the calibration discipline (stock-minimal, `lab-lko-science`) | **NOT YET GREEN** (authored 2026-12-24, todo CREW-SEATS-IN-CABIN-VIEW), never flown. Recorded crew seats: Valentina goes from the pod to the lab and Bob from the lab to the pod, three layouts noted; a visit on which Bob only goes back is dropped as idle; in a Mission Rewatch the pod's cabin gives the normal view back when it empties, the lab shows both in their own seats, then Valentina alone in seat 1 with the view from it. | none until its first green flight |
