<#
.SYNOPSIS
    Runs the Core tests and appends one line about the run to the batch journal.

.DESCRIPTION
    A thin wrapper around `dotnet test` for check.bat. The test output goes to
    the console exactly as before; afterwards one line goes to
    artifacts\test-runs.tsv - when, how many passed out of how many, how long
    it took, ok or fail. The harness (`selfcheck`, `run`) writes the same file
    in the same format (RunJournal.cs); docs/qa_harness.md, the batch-journal section.

    A failed test goes by name into artifacts\test-failures.tsv (the
    harness writes its failed steps there too): "one test failed" twelve
    times in the journal could not be told apart - the same flaky test, or
    twelve different ones in the middle of work. tools\journal.ps1 reads it.

    A test that hangs is named and the run ended after -HangSeconds
    (--blame-hang): without it check.bat just stood there.

    -Repeat N runs the tests N times without building and prints which
    tests failed in how many of the runs - the hunt for a flaky one
    (check.bat flaky). Each run is a line in the journal as batch "flaky".

    The counts come from the VSTest summary line
    ("Passed!  - Failed: 0, Passed: 1043, Skipped: 0, Total: 1043, ...");
    several test projects would add up. A run that died before reporting is
    recorded as 0 of 0 with status "fail".

    Output is kept ASCII on purpose: this runs from check.bat under cmd,
    whose console codepage is not UTF-8.

    Exit code is dotnet test's own.
#>
[CmdletBinding()]
param(
    [string] $Root,
    [string] $Solution = 'Wander.slnx',
    [int] $Repeat = 1,
    [int] $HangSeconds = 120
)

$ErrorActionPreference = 'Continue'

# Not a param default: $PSScriptRoot is not populated yet while defaults are
# being evaluated in Windows PowerShell 5.1.
if (-not $Root) {
    $Root = Split-Path -Parent $PSScriptRoot
}

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$journal = Join-Path $Root 'artifacts\test-runs.tsv'

function Write-Journal([string] $path, [string] $batch, [int] $passed, [int] $total, [double] $seconds, [string] $status) {
    $dir = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Path $dir | Out-Null
    }
    # Without BOM, and the same header the harness writes: two writers, one file.
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    if (-not (Test-Path -LiteralPath $path)) {
        [System.IO.File]::AppendAllText($path, "when`tbatch`tpassed`ttotal`tseconds`tstatus`r`n", $utf8)
    }
    $when = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $sec = $seconds.ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    $line = "{0}`t{1}`t{2}`t{3}`t{4}`t{5}`r`n" -f $when, $batch, $passed, $total, $sec, $status
    [System.IO.File]::AppendAllText($path, $line, $utf8)
}

function Write-Failures([string] $path, [string] $batch, $names) {
    if ($names.Count -eq 0) {
        return
    }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    if (-not (Test-Path -LiteralPath $path)) {
        [System.IO.File]::AppendAllText($path, "when`tbatch`twhat`r`n", $utf8)
    }
    $when = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    foreach ($name in $names) {
        [System.IO.File]::AppendAllText($path, ("{0}`t{1}`t{2}`r`n" -f $when, $batch, $name), $utf8)
    }
}

$failures = Join-Path $Root 'artifacts\test-failures.tsv'
$results = Join-Path $Root 'artifacts\test-results'
$batch = if ($Repeat -gt 1) { 'flaky' } else { 'tests' }

# The summary line is localized (a Russian system prints it in Russian);
# English for this one process keeps the regex a single line. Environment
# variables set here die with the script.
$env:DOTNET_CLI_UI_LANGUAGE = 'en'

$worst = 0
$tally = @{}
for ($run = 1; $run -le $Repeat; $run++) {
    $script:passed = 0
    $script:total = 0
    $script:failed = New-Object System.Collections.Generic.List[string]
    $clock = [System.Diagnostics.Stopwatch]::StartNew()

    & $dotnet test (Join-Path $Root $Solution) --nologo --verbosity minimal --no-restore --no-build `
        --blame-hang --blame-hang-timeout "$($HangSeconds)s" --blame-hang-dump-type none --results-directory $results | ForEach-Object {
        $line = [string] $_
        if ($Repeat -eq 1) {
            Write-Output $line
        }
        if ($line -match 'Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)') {
            $script:passed += [int] $matches[2]
            $script:total += [int] $matches[4]
        } elseif ($line -match '^\s*Failed\s+(\S+)\s+\[') {
            # "  Failed Namespace.Class.Method [12 ms]"; a theory row carries
            # its arguments after the name, and they stay out of the key.
            $script:failed.Add($matches[1])
        } elseif ($line -match 'The active test run was aborted|Test host process crashed') {
            $script:failed.Add('(the test host died: ' + $line.Trim() + ')')
        }
    }
    $code = $LASTEXITCODE
    $clock.Stop()

    $status = if ($code -eq 0) { 'ok' } else { 'fail' }
    Write-Journal $journal $batch $script:passed $script:total $clock.Elapsed.TotalSeconds $status
    $names = @($script:failed | Sort-Object -Unique)
    if ($code -ne 0 -and $names.Count -eq 0) {
        $names = @('(red with no test named - read the output)')
    }
    Write-Failures $failures $batch $names
    foreach ($name in $names) {
        $tally[$name] = 1 + [int] $tally[$name]
    }
    if ($code -ne 0) {
        $worst = $code
    }

    $sec = $clock.Elapsed.TotalSeconds.ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($Repeat -eq 1) {
        Write-Output ("  journal: {0} of {1} in {2} s -> artifacts\test-runs.tsv" -f $script:passed, $script:total, $sec)
    } else {
        Write-Output ("  run {0,3} of {1}: {2} of {3} in {4} s {5}" -f $run, $Repeat, $script:passed, $script:total, $sec, $status)
    }
}

if ($Repeat -gt 1) {
    Write-Output ''
    if ($tally.Count -eq 0) {
        Write-Output ("  no test failed in {0} runs" -f $Repeat)
    } else {
        Write-Output ("  failed in N of {0} runs:" -f $Repeat)
        foreach ($name in ($tally.Keys | Sort-Object)) {
            Write-Output ("  {0,4}  {1}" -f $tally[$name], $name)
        }
    }
}

exit $worst
