# Rewind file path grep gate: no reader opens a logical rewind file path directly.
#
# Why: design-recorder-format-step.md 8.2 / 8.6.2 and risk R-6. A Re-Fly point quicksave is
# stored as <rpId>.sfs.gz or <rpId>.sfs and a Rewind-to-Launch save as <name>.sfs.gz or
# <name>.sfs, while the records keep the logical .sfs name. A File.Exists / File.Copy /
# ConfigNode.Load on the logical path misses every compressed file, and on the Re-Fly side
# that seals, disables or forgets points on the new build itself.
#
# Scan root is Source/Parsek. Comments are stripped (line and block comments outside string
# and char literals). A file whose stripped text names a rewind file path builder
# (BuildRewindPointRelativePath, RewindPointsSubdir, QuicksaveFilename,
# BuildRewindSaveRelativePath, ResolveAbsoluteQuicksavePath, ResolveQuicksaveAbsolutePath,
# or the "RewindPoints" literal) has its File.Exists( / File.Copy( / ConfigNode.Load( lines
# counted, one per line. Such a file must be listed in scripts/rewind-file-paths-allowlist.txt;
# an entry with a count pins the exact number, so a new read beside a rewind path in an
# already-listed file still reds the gate. RewindFileContainer is the owner.
#
# Exit 0: every hit is in a listed file and every pinned count matches.
# Exit 1: an unlisted hit or a pin mismatch; details printed to stdout.
# Exit 2: script misconfiguration (missing source root or allowlist, bad entry).
#
# Keep in step with the managed fallback in Source/Parsek.Tests/GrepAuditTests.cs.

param(
    [string]$RepoRoot
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
}

$sourceRoot = Join-Path $RepoRoot "Source/Parsek"
$allowlistPath = Join-Path $PSScriptRoot "rewind-file-paths-allowlist.txt"

if (-not (Test-Path $sourceRoot)) {
    Write-Error "grep-audit: source root not found: $sourceRoot"
    exit 2
}
if (-not (Test-Path $allowlistPath)) {
    Write-Error "grep-audit: allowlist not found: $allowlistPath"
    exit 2
}

$ownerFiles = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
$pinnedFiles = [System.Collections.Generic.Dictionary[string,int]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($rawLine in Get-Content $allowlistPath) {
    $line = $rawLine.Trim()
    if ($line.Length -eq 0) { continue }
    if ($line.StartsWith('#')) { continue }
    $parts = $line -split '\s+'
    $path = $parts[0] -replace '\\', '/'
    if ($parts.Length -gt 2) {
        Write-Error "grep-audit: bad allowlist entry: $line"
        exit 2
    }
    if ($parts.Length -eq 2) {
        $n = 0
        if (-not [int]::TryParse($parts[1], [ref]$n)) {
            Write-Error "grep-audit: bad allowlist count: $line"
            exit 2
        }
        $pinnedFiles[$path] = $n
    } else {
        [void]$ownerFiles.Add($path)
    }
}

$pathTokens = @(
    'BuildRewindPointRelativePath',
    'RewindPointsSubdir',
    'QuicksaveFilename',
    'BuildRewindSaveRelativePath',
    'ResolveAbsoluteQuicksavePath',
    'ResolveQuicksaveAbsolutePath',
    '"RewindPoints"'
)
$ioTokens = @(
    'File.Exists(',
    'File.Copy(',
    'ConfigNode.Load('
)

# Strips // and /* */ comments outside string and char literals ("...", @"...", '...').
# The block-comment state carries across lines; a string never does.
function Remove-CSharpComments([string[]]$lines) {
    $out = New-Object System.Collections.Generic.List[string]
    $inBlock = $false
    foreach ($line in $lines) {
        $sb = New-Object System.Text.StringBuilder
        $i = 0
        $inStr = $false
        $verbatim = $false
        $inChar = $false
        $len = $line.Length
        while ($i -lt $len) {
            $c = $line[$i]
            if ($inBlock) {
                if ($c -eq '*' -and ($i + 1) -lt $len -and $line[$i + 1] -eq '/') { $inBlock = $false; $i += 2; continue }
                $i++; continue
            }
            if ($inStr) {
                [void]$sb.Append($c)
                if ($verbatim) {
                    if ($c -eq '"') {
                        if (($i + 1) -lt $len -and $line[$i + 1] -eq '"') { [void]$sb.Append('"'); $i += 2; continue }
                        $inStr = $false
                    }
                } else {
                    if ($c -eq '\') {
                        if (($i + 1) -lt $len) { [void]$sb.Append($line[$i + 1]) }
                        $i += 2; continue
                    }
                    if ($c -eq '"') { $inStr = $false }
                }
                $i++; continue
            }
            if ($inChar) {
                [void]$sb.Append($c)
                if ($c -eq '\') {
                    if (($i + 1) -lt $len) { [void]$sb.Append($line[$i + 1]) }
                    $i += 2; continue
                }
                if ($c -eq "'") { $inChar = $false }
                $i++; continue
            }
            if ($c -eq '/' -and ($i + 1) -lt $len -and $line[$i + 1] -eq '/') { break }
            if ($c -eq '/' -and ($i + 1) -lt $len -and $line[$i + 1] -eq '*') { $inBlock = $true; $i += 2; continue }
            if ($c -eq '"') {
                $inStr = $true
                $verbatim = ($i -gt 0 -and $line[$i - 1] -eq '@') -or ($i -gt 1 -and ($line.Substring($i - 2, 2) -ceq '$@' -or $line.Substring($i - 2, 2) -ceq '@$'))
                [void]$sb.Append($c); $i++; continue
            }
            if ($c -eq "'") { $inChar = $true; [void]$sb.Append($c); $i++; continue }
            [void]$sb.Append($c); $i++
        }
        $out.Add($sb.ToString())
    }
    return ,$out
}

$repoRootFull = (Resolve-Path $RepoRoot).Path -replace '\\', '/'
$violations = New-Object System.Collections.Generic.List[string]
$hitsByFile = @{}
$hitsTotal = 0

$files = Get-ChildItem -Path $sourceRoot -Recurse -Filter *.cs -File
foreach ($file in $files) {
    $fullPath = $file.FullName -replace '\\', '/'
    $rel = $fullPath
    if ($rel.StartsWith($repoRootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        $rel = $rel.Substring($repoRootFull.Length).TrimStart('/')
    }

    $raw = [System.IO.File]::ReadAllText($file.FullName)
    # The comment strip walks every character, so only a file whose raw text has both a path
    # token and an IO token gets it: stripping only removes text, so no other file can hit
    # (short of a block comment written inside a token).
    $rawPath = $false
    foreach ($tok in $pathTokens) { if ($raw.Contains($tok)) { $rawPath = $true; break } }
    if (-not $rawPath) { continue }
    $rawIo = $false
    foreach ($tok in $ioTokens) { if ($raw.Contains($tok)) { $rawIo = $true; break } }
    if (-not $rawIo) { continue }
    $lines = Remove-CSharpComments ($raw -split "`n")

    $namesPath = $false
    foreach ($text in $lines) {
        foreach ($tok in $pathTokens) {
            if ($text.Contains($tok)) { $namesPath = $true; break }
        }
        if ($namesPath) { break }
    }
    if (-not $namesPath) { continue }

    $hitLines = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $text = $lines[$i]
        foreach ($tok in $ioTokens) {
            if ($text.Contains($tok)) {
                $lineNum = $i + 1
                $trimmed = $text.Trim()
                $hitLines.Add("${rel}:${lineNum}: ${trimmed}")
                break
            }
        }
    }
    if ($hitLines.Count -eq 0) { continue }
    $hitsTotal += $hitLines.Count
    $hitsByFile[$rel] = $hitLines.Count

    if ($ownerFiles.Contains($rel)) { continue }
    if ($pinnedFiles.ContainsKey($rel)) {
        $pin = $pinnedFiles[$rel]
        if ($pin -ne $hitLines.Count) {
            $found = $hitLines.Count
            $violations.Add("${rel}: pinned ${pin} rewind-path read hit(s), found ${found}")
            foreach ($h in $hitLines) { $violations.Add("  $h") }
        }
        continue
    }
    foreach ($h in $hitLines) { $violations.Add($h) }
}

foreach ($pinned in $pinnedFiles.Keys) {
    if (-not $hitsByFile.ContainsKey($pinned)) {
        $pin = $pinnedFiles[$pinned]
        $violations.Add("${pinned}: pinned ${pin} rewind-path read hit(s), found 0 (stale entry)")
    }
}

if ($violations.Count -gt 0) {
    Write-Host "grep-audit: rewind file path gate failed (total hits: $hitsTotal)."
    Write-Host "A rewind point or launch save is stored as <name>.sfs.gz or <name>.sfs while its record keeps the logical .sfs name (design-recorder-format-step.md 8.2, 8.6.2, R-6). Resolve the stored file (RecordingPaths.ResolveRewindPointQuicksavePath / ResolveRewindSavePath, RewindInvoker.ResolveStoredQuicksavePath) and read it through RewindFileContainer, or re-read the site and update its pin in scripts/rewind-file-paths-allowlist.txt."
    foreach ($v in $violations) {
        Write-Host $v
    }
    exit 1
}

Write-Host "grep-audit: OK ($hitsTotal rewind-path read hit(s), all in allowlisted files with matching pins)"
exit 0
