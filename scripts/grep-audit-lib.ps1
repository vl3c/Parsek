# Shared by the whole-tree grep-audit gates (dot-sourced, never run on its own).
#
# A gate matches line by line, and a PowerShell loop over every line of every file under
# Source/Parsek is what made a gate take 10 to 45 s. A token or pattern that holds no line
# break is in a line exactly when it is in the file's whole text, so each gate asks the
# whole text first (one .NET call per file) and runs its own per-line loop, unchanged, only
# over a file that holds a hit. The verdict, the hit counts and the printed lines are the
# per-line loop's.

# Whether the file's text holds any of the case-sensitive literal tokens.
function Test-GrepAuditFileHoldsToken([string]$Path, [string[]]$Tokens) {
    $raw = [System.IO.File]::ReadAllText($Path)
    foreach ($tok in $Tokens) {
        if ($raw.Contains($tok)) { return $true }
    }
    return $false
}

# Whether the file's text matches any of the patterns, case-insensitively as -match does.
function Test-GrepAuditFileMatches([string]$Path, [string[]]$Patterns) {
    $raw = [System.IO.File]::ReadAllText($Path)
    foreach ($pat in $Patterns) {
        if ([regex]::IsMatch($raw, $pat, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)) { return $true }
    }
    return $false
}
