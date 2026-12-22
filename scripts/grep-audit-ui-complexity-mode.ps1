# Phase 8 of Basic / Advanced UI mode (design §13.4): enforce the section 9
# visibility-only invariant mechanically. The UI complexity-mode vocabulary
# (UiComplexityMode / UiSurfaceVisibility / UiSurface / uiComplexityMode) may
# appear ONLY in UI draw paths, the two deferred-apply Update hosts, and the
# settings layer. Any other file naming the mode is recording, playback,
# logistics, ledger or rewind code becoming mode-dependent, which the feature
# explicitly forbids.
#
# Scan root is Source/Parsek, so Source/Parsek.Tests is out of scope for free.
# Source/Parsek/InGameTests is IN the scan root and is allowlisted explicitly.
#
# Matching is plain SUBSTRING (case-sensitive), not word-boundary: an
# identifier such as ApplyPendingUiComplexityModeIfAny carries the vocabulary
# even though \b would not fire around it, and an identifier smuggling the mode
# into a recorder file is exactly the rot this gate exists to stop.
#
# Exit 0: every hit's file is allowlisted.
# Exit 1: at least one unapproved mode reference exists; offending sites are
#         printed to stdout in "<file>:<line>: <match>" format.
# Exit 2: script misconfiguration (missing source root or allowlist).

param(
    [string]$RepoRoot
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "grep-audit-lib.ps1")

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
}

$sourceRoot = Join-Path $RepoRoot "Source/Parsek"
$allowlistPath = Join-Path $PSScriptRoot "ui-complexity-mode-audit-allowlist.txt"

if (-not (Test-Path $sourceRoot)) {
    Write-Error "grep-audit: source root not found: $sourceRoot"
    exit 2
}
if (-not (Test-Path $allowlistPath)) {
    Write-Error "grep-audit: allowlist not found: $allowlistPath"
    exit 2
}

# Load allowlist, strip comments + whitespace, normalize separators.
# Entries ending in "/" are directory prefixes (every file underneath allowed).
# Entries starting with "!" are still-scanned files: scanned even when a prefix
# covers them (a "!" entry wins over every allowing entry).
# Other entries are exact file matches (repo-relative, forward slashes).
$allowedFiles = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
$scannedFiles = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
$allowedPrefixes = New-Object System.Collections.Generic.List[string]
foreach ($rawLine in Get-Content $allowlistPath) {
    $line = $rawLine.Trim()
    if ($line.Length -eq 0) { continue }
    if ($line.StartsWith('#')) { continue }
    $normalized = $line -replace '\\', '/'
    if ($normalized.StartsWith('!')) {
        [void]$scannedFiles.Add($normalized.Substring(1).Trim())
    } elseif ($normalized.EndsWith('/')) {
        $allowedPrefixes.Add($normalized)
    } else {
        [void]$allowedFiles.Add($normalized)
    }
}

# A still-scanned entry that names no file would silently stop scanning a file
# that was renamed under an allowed prefix, so it is a misconfiguration.
foreach ($scanned in $scannedFiles) {
    if (-not (Test-Path (Join-Path $RepoRoot $scanned))) {
        Write-Error "grep-audit: still-scanned allowlist entry names no file: $scanned"
        exit 2
    }
}

function Test-Allowed([string]$rel) {
    if ($scannedFiles.Contains($rel)) { return $false }
    if ($allowedFiles.Contains($rel)) { return $true }
    foreach ($p in $allowedPrefixes) {
        if ($rel.StartsWith($p, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }
    return $false
}

# The mode vocabulary per design §13.4. UiSurfaceVisibility subsumes UiSurface
# as a substring; both are listed so the enforced vocabulary reads verbatim
# against the doc.
$patterns = @(
    'UiComplexityMode',
    'UiSurfaceVisibility',
    'UiSurface',
    'uiComplexityMode',
    # Design 9.1: a mode read wearing a plain-bool name. It is deliberately consumable
    # from outside the UI (ParsekFlight's proximity message), so without it in this list
    # ANY file could read the mode through it and the gate would still report OK - which
    # is exactly the rot this gate exists to prevent.
    'IsSpawnControlReachable'
)

$violations = New-Object System.Collections.Generic.List[string]
$hitsTotal = 0

$repoRootFull = (Resolve-Path $RepoRoot).Path -replace '\\', '/'

$files = Get-ChildItem -Path $sourceRoot -Recurse -Filter *.cs -File
foreach ($file in $files) {
    if (-not (Test-GrepAuditFileHoldsToken $file.FullName $patterns)) { continue }
    $fullPath = $file.FullName -replace '\\', '/'
    # Relative to repo root so allowlist entries can be written as e.g.
    # Source/Parsek/UI/ParsekUI.cs
    $rel = $fullPath
    if ($rel.StartsWith($repoRootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        $rel = $rel.Substring($repoRootFull.Length).TrimStart('/')
    }

    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $text = $lines[$i]
        foreach ($pat in $patterns) {
            if ($text.Contains($pat)) {
                $hitsTotal++
                if (-not (Test-Allowed $rel)) {
                    $lineNum = $i + 1
                    $trimmed = $text.Trim()
                    $violations.Add("${rel}:${lineNum}: ${trimmed}")
                }
                break
            }
        }
    }
}

if ($violations.Count -gt 0) {
    $vcount = $violations.Count
    Write-Host "grep-audit: $vcount unapproved UI complexity-mode reference(s) found (total pattern hits: $hitsTotal)"
    foreach ($v in $violations) {
        Write-Host $v
    }
    exit 1
}

Write-Host "grep-audit: OK ($hitsTotal pattern hit(s), all in allowlisted files)"
exit 0
