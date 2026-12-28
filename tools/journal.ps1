<#
.SYNOPSIS
    Reads the batch journal: which batches are red, since when, and on what.

.DESCRIPTION
    artifacts\test-runs.tsv has a line per batch run (the Core tests, the
    harness selfcheck, every scenario); artifacts\test-failures.tsv has a
    line per failed test or step, by name. Nobody read either, and the
    scenario set stayed red on its last step from 2026-11-24 to 2026-12-28
    without anyone seeing it. This script is the reader.

        .\tools\journal.ps1            every batch: runs, red ones, the last
                                       run, the red streak; then what failed
                                       and how often (flaky = failed in some
                                       runs of a batch that also passed)
        .\tools\journal.ps1 -Days 30   the same over the last 30 days

    check.bat calls it with -Brief at the end of a green check: the time
    each step took, and one line per batch whose LAST run was red - the
    scenarios are not part of check.bat, so this is where their state
    shows up every day.

    Output is kept ASCII on purpose: this runs from check.bat under cmd,
    whose console codepage is not UTF-8.

    Exit code is always 0: this reports, the batches themselves judge.
#>
[CmdletBinding()]
param(
    [string] $Root,
    [switch] $Brief,
    [string] $Times,
    [string] $Mode,
    [int] $Days = 0
)

$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $Root = Split-Path -Parent $PSScriptRoot
}

$inv = [System.Globalization.CultureInfo]::InvariantCulture

# --- Step times of the check that has just run ---------------------------

# "name=start|end;..." with cmd's %time% on both sides ("12:34:56,78" or
# with a dot, a leading space before ten o'clock). A step that did not run
# has an empty side and is left out.
function ConvertTo-Seconds([string] $text) {
    $t = $text.Trim()
    if ($t -notmatch '^(\d+):(\d+):(\d+)[.,](\d+)$') {
        return $null
    }

    return [int] $matches[1] * 3600 + [int] $matches[2] * 60 + [int] $matches[3] + [double] ('0.' + $matches[4])
}

if ($Times) {
    $parts = New-Object System.Collections.Generic.List[string]
    $total = 0.0
    foreach ($item in $Times -split ';') {
        if ($item -notmatch '^([^=]+)=(.*)\|(.*)$') {
            continue
        }
        $from = ConvertTo-Seconds $matches[2]
        $to = ConvertTo-Seconds $matches[3]
        $name = $matches[1]
        if ($null -eq $from -or $null -eq $to) {
            continue
        }
        $span = $to - $from
        if ($span -lt 0) {
            # Over midnight.
            $span += 86400
        }
        if ($name -eq 'smoke' -and $Mode -ne 'run') {
            continue
        }
        $total += $span
        $parts.Add(('{0} {1}' -f $name, $span.ToString('F0', $inv)))
    }
    if ($parts.Count -gt 0) {
        Write-Output ('  time, s: ' + ($parts -join ', ') + '; total ' + $total.ToString('F0', $inv))
    }
}

# --- The journal ---------------------------------------------------------

$runsPath = Join-Path $Root 'artifacts\test-runs.tsv'
$failsPath = Join-Path $Root 'artifacts\test-failures.tsv'
if (-not (Test-Path -LiteralPath $runsPath)) {
    if (-not $Brief) {
        Write-Output 'no artifacts\test-runs.tsv yet'
    }
    exit 0
}

$since = $null
if ($Days -gt 0) {
    $since = (Get-Date).AddDays(-$Days).ToString('yyyy-MM-dd HH:mm:ss')
}

$batches = @{}
$order = New-Object System.Collections.Generic.List[string]
foreach ($line in [System.IO.File]::ReadAllLines($runsPath)) {
    $f = $line -split "`t"
    if ($f.Count -lt 6 -or $f[0] -eq 'when') {
        continue
    }
    if ($since -and $f[0] -lt $since) {
        continue
    }
    if (-not $batches.ContainsKey($f[1])) {
        $batches[$f[1]] = New-Object System.Collections.Generic.List[object]
        $order.Add($f[1])
    }
    $batches[$f[1]].Add([pscustomobject]@{ When = $f[0]; Passed = $f[2]; Total = $f[3]; Seconds = $f[4]; Status = $f[5] })
}

# The red streak at the tail of a batch: how many runs in a row, and the
# date of the first of them.
function Get-Streak($runs) {
    $n = 0
    $first = $null
    for ($i = $runs.Count - 1; $i -ge 0; $i--) {
        if ($runs[$i].Status -eq 'ok') {
            break
        }
        $n++
        $first = $runs[$i].When
    }

    return [pscustomobject]@{ Count = $n; Since = $first }
}

if ($Brief) {
    $red = New-Object System.Collections.Generic.List[string]
    foreach ($name in ($order | Sort-Object)) {
        $streak = Get-Streak $batches[$name]
        if ($streak.Count -gt 0) {
            $red.Add(('{0} ({1} since {2})' -f $name, $streak.Count, $streak.Since.Substring(0, 10)))
        }
    }
    if ($red.Count -gt 0) {
        Write-Output ('  RED at their last run, not run by this check: ' + ($red -join ', '))
        Write-Output '  details: .\tools\journal.ps1'
    }
    exit 0
}

Write-Output ('{0,-18} {1,5} {2,5}  {3,-19} {4,-6} {5}' -f 'batch', 'runs', 'red', 'last run', 'status', 'red streak')
foreach ($name in ($order | Sort-Object)) {
    $runs = $batches[$name]
    $last = $runs[$runs.Count - 1]
    $redCount = @($runs | Where-Object { $_.Status -ne 'ok' }).Count
    $streak = Get-Streak $runs
    $tail = ''
    if ($streak.Count -gt 0) {
        $tail = ('{0} in a row since {1}' -f $streak.Count, $streak.Since.Substring(0, 10))
    }
    Write-Output ('{0,-18} {1,5} {2,5}  {3,-19} {4,-6} {5}' -f $name, $runs.Count, $redCount, $last.When, $last.Status, $tail)
}

if (-not (Test-Path -LiteralPath $failsPath)) {
    Write-Output ''
    Write-Output 'no artifacts\test-failures.tsv yet: names are recorded from 2026-12-28 on'
    exit 0
}

# What failed, by name. The digits of a reason are folded so that "took
# 5123 ms" and "took 4870 ms" count as one thing.
$what = @{}
foreach ($line in [System.IO.File]::ReadAllLines($failsPath)) {
    $f = $line -split "`t"
    if ($f.Count -lt 3 -or $f[0] -eq 'when') {
        continue
    }
    if ($since -and $f[0] -lt $since) {
        continue
    }
    $key = $f[1] + "`t" + ($f[2] -replace '\d+([.,]\d+)?', 'N')
    if (-not $what.ContainsKey($key)) {
        $what[$key] = [pscustomobject]@{ Batch = $f[1]; What = $f[2]; Count = 0; First = $f[0]; Last = $f[0] }
    }
    $what[$key].Count++
    $what[$key].Last = $f[0]
}

Write-Output ''
Write-Output ('{0,5}  {1,-10} {2,-10} {3,-16} {4}' -f 'times', 'first', 'last', 'batch', 'what failed')
foreach ($item in ($what.Values | Sort-Object -Property @{ Expression = 'Count'; Descending = $true }, 'Batch')) {
    $text = $item.What
    if ($text.Length -gt 150) {
        $text = $text.Substring(0, 150) + '...'
    }
    Write-Output ('{0,5}  {1,-10} {2,-10} {3,-16} {4}' -f $item.Count, $item.First.Substring(0, 10), $item.Last.Substring(0, 10), $item.Batch, $text)
}

exit 0
