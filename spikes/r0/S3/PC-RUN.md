# S3 on the PC: the four looks, two test suit sets, a save without the DLC, a ghost kerbal

Two lanes in one leased `stock-tree` copy, unattended, about 25 minutes. Nothing here needs
hands. Branch `mp/spike-s3`, never merged.

From the worktree's `harness/`, after `dotnet build ..\Source\Parsek\Parsek.csproj -c Debug -p:SkipKspDeploy=true`:

```powershell
python ..\spikes\r0\S3\run_s3.py --selftest
python tools\ksp_lease.py claim --owner spike-s3 --profile stock-tree
python provision\provision.py --profile stock-tree --lease
python ..\spikes\r0\S3\run_s3.py
python tools\ksp_lease.py release
```

| lane | asks |
|---|---|
| `SPIKE-S3-LOOKS` | how the four suits look; do the two test sets load; does a suit go on a ghost kerbal without touching the shared material |
| `SPIKE-S3-NODLC` | the same save in a game without the expansions: what suit does each kerbal get |

For the second lane the driver renames the copy's `GameData\SquadExpansion` junction out of
`GameData` and back. It never deletes anything. If the driver was killed half way, run
`run_s3.py --restore` BEFORE the release.

Results: `<umbrella>\logs\spikes\S3\<date>-<time>\` with `summary-s3.md`, both `KSP.log` and
the pictures.
