<#
.SYNOPSIS
  Fails when a tracked file or a commit message names something that belongs only to a higher edition (TASK-CORE-085).
.DESCRIPTION
  This repository is public. The patterns are not written in the repository: they come from the EDITION_LEAK_PATTERNS
  environment variable (in CI, the repository secret of the same name). Its value is one line, the base64 of the patterns as
  UTF-8 text with one regular expression per line: a one-line secret is what GitHub masks in the log. Without patterns (no
  secret, as in a pull request from a fork) the check is skipped with a warning. The value and the patterns are never printed.

  Every tracked text file is read, its path and its lines; with -CommitRange the commit messages of that range are read too.
  A match is reported by place and pattern number only: never the pattern or the text matched, which would put the name in
  the public CI log. Exit 1 on a match or a pattern that is not a valid regular expression, otherwise 0.
.EXAMPLE
  $env:EDITION_LEAK_PATTERNS = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("first-pattern`nsecond-pattern"))
  ./scripts/check-edition-leak.ps1 -CommitRange origin/dev..HEAD
#>
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [string]$CommitRange
)

$ErrorActionPreference = 'Stop'

# Written for Windows PowerShell 5.1 as well as PowerShell 7: no ?? or `u{} escapes
$encoded = "$env:EDITION_LEAK_PATTERNS".Trim()
$text = ''
if ($encoded) {
  try {
    $text = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
  }
  catch {
    # The value is a secret: the message does not repeat it
    Write-Output '::error::EDITION_LEAK_PATTERNS is not valid base64: set it to the base64 of the patterns, one per line.'
    exit 1
  }
}
$sources = @($text -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($sources.Count -eq 0) {
  Write-Output '::warning::EDITION_LEAK_PATTERNS is not set: the edition leak check was skipped.'
  exit 0
}

$patterns = [System.Collections.Generic.List[regex]]::new()
for ($i = 0; $i -lt $sources.Count; $i++) {
  try {
    $patterns.Add([regex]::new($sources[$i], [System.Text.RegularExpressions.RegexOptions]::CultureInvariant, [TimeSpan]::FromSeconds(5)))
  }
  catch {
    Write-Output "Edition leak pattern #$($i + 1) is not a valid regular expression."
    exit 1
  }
}

$found = [System.Collections.Generic.List[string]]::new()

# The numbers (1-based) of the patterns the text matches
function Get-Matches([string]$text) {
  for ($n = 0; $n -lt $patterns.Count; $n++) {
    if ($patterns[$n].IsMatch($text)) { $n + 1 }
  }
}

# git writes UTF-8; Windows PowerShell 5.1 would read it in the console code page, so paths and messages are read as UTF-8
function Invoke-Git([string[]]$arguments) {
  $console = [Console]::OutputEncoding
  try {
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    $output = & git -C $Root @arguments
  }
  finally {
    [Console]::OutputEncoding = $console
  }
  if ($LASTEXITCODE -ne 0) { throw "git $($arguments[0]) failed with exit code $LASTEXITCODE." }
  $output
}

# Tracked files: -z keeps paths unquoted
$paths = (Invoke-Git @('-c', 'core.quotepath=off', 'ls-files', '-z')) -join '' -split "`0" | Where-Object { $_ }
$utf8 = [System.Text.UTF8Encoding]::new($false)
foreach ($path in $paths) {
  foreach ($n in Get-Matches $path) { $found.Add("${path}: file path matches pattern #$n") }

  $full = Join-Path $Root $path
  if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }
  $bytes = [System.IO.File]::ReadAllBytes($full)
  # Binary files (a NUL byte near the start, as git decides) are not read
  if ([Array]::IndexOf($bytes, [byte]0, 0, [Math]::Min($bytes.Length, 8000)) -ge 0) { continue }
  $text = $utf8.GetString($bytes)
  if (-not (Get-Matches $text)) { continue }

  $lines = $text -split "`r?`n"
  for ($l = 0; $l -lt $lines.Count; $l++) {
    foreach ($n in Get-Matches $lines[$l]) { $found.Add("${path}:$($l + 1): matches pattern #$n") }
  }
}

if ($CommitRange) {
  # Each commit is the hash, a NUL, then the message; commits end with a record separator
  $log = (Invoke-Git @('log', '--format=%H%x00%B%x1e', $CommitRange)) -join "`n"
  foreach ($record in $log -split [char]0x1e) {
    $parts = $record.Trim() -split "`0", 2
    if ($parts.Count -lt 2) { continue }
    foreach ($n in Get-Matches $parts[1]) { $found.Add("commit $($parts[0].Substring(0, 12)): message matches pattern #$n") }
  }
}

if ($found.Count -gt 0) {
  $found | ForEach-Object { Write-Output $_ }
  Write-Output "::error::Edition leak check failed: $($found.Count) match(es). Remove the names before merging."
  exit 1
}
Write-Output "Edition leak check passed: $($paths.Count) files, $($patterns.Count) patterns$(if ($CommitRange) { ", commits $CommitRange" })."
exit 0
