<#
.SYNOPSIS
    What of Wander.Core the tests reach: lines and branches by folder, and
    the branches nobody takes in the folders that hold the user's files.

.DESCRIPTION
    Runs the Core tests under coverlet (the collector is already a package
    of the test project) and reads the cobertura report:

      * a line per folder of src\Wander.Core - lines and branches covered;
      * for the critical folders (-Critical: FileSystem, Undo, Operations
        by default) every line with a branch not taken, grouped by file -
        the list a new test is picked from.

    A number to look at, not a gate: there is no threshold and check.bat
    does not call this (check.bat cover does). A percentage made into a
    goal buys tests written for the percentage.

    The report itself stays in artifacts\coverage\ (coverage.cobertura.xml),
    the summary goes to artifacts\coverage\summary.txt as well.

    Output is kept ASCII on purpose: this runs from check.bat under cmd.

    Exit code: the tests' own.
#>
[CmdletBinding()]
param(
    [string] $Root,
    [string[]] $Critical = @('FileSystem', 'Undo', 'Operations'),
    # Uncovered branches listed per critical file, at most.
    [int] $PerFile = 12
)

$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $Root = Split-Path -Parent $PSScriptRoot
}

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$out = Join-Path $Root 'artifacts\coverage'
if (Test-Path -LiteralPath $out) {
    Remove-Item -LiteralPath $out -Recurse -Force
}

$env:DOTNET_CLI_UI_LANGUAGE = 'en'
& $dotnet test (Join-Path $Root 'tests\Wander.Core.Tests\Wander.Core.Tests.csproj') --nologo --verbosity quiet --no-build `
    --collect 'XPlat Code Coverage' --results-directory $out `
    -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include='[Wander.Core]*' | Out-Host
$code = $LASTEXITCODE

$report = Get-ChildItem -LiteralPath $out -Recurse -Filter 'coverage.cobertura.xml' | Select-Object -First 1
if (-not $report) {
    Write-Output '  no coverage.cobertura.xml - did the tests run?'
    exit 1
}
Copy-Item -LiteralPath $report.FullName -Destination (Join-Path $out 'coverage.cobertura.xml') -Force

[xml] $xml = Get-Content -LiteralPath $report.FullName -Raw
$inv = [System.Globalization.CultureInfo]::InvariantCulture

# Per file: lines (number -> hit), branches as "covered/total" per line.
# A class appears once per nested type and once per async state machine;
# the same line can come up in several - a hit in any of them counts.
$files = @{}
foreach ($class in $xml.SelectNodes('//class')) {
    $name = $class.filename -replace '/', '\'
    $i = $name.IndexOf('Wander.Core\')
    if ($i -ge 0) {
        $name = $name.Substring($i + 'Wander.Core\'.Length)
    }
    # Generated code (regex source generators) is nobody's to cover.
    if ($name -like 'obj\*') {
        continue
    }
    if (-not $files.ContainsKey($name)) {
        $files[$name] = @{ Lines = @{}; Branches = @{} }
    }
    $file = $files[$name]
    foreach ($line in $class.SelectNodes('lines/line')) {
        $n = [int] $line.number
        $hit = [int] $line.hits -gt 0
        $file.Lines[$n] = ($file.Lines[$n] -eq $true) -or $hit
        if ($line.branch -eq 'True' -and $line.'condition-coverage' -match '\((\d+)/(\d+)\)') {
            $covered = [int] $matches[1]
            $total = [int] $matches[2]
            if (-not $file.Branches.ContainsKey($n) -or $file.Branches[$n][0] -lt $covered) {
                $file.Branches[$n] = @($covered, $total)
            }
        }
    }
}

$folders = @{}
foreach ($name in $files.Keys) {
    $folder = if ($name -match '^([^\\]+)\\') { $matches[1] } else { '(root)' }
    if (-not $folders.ContainsKey($folder)) {
        $folders[$folder] = @{ Lines = 0; LinesHit = 0; Branches = 0; BranchesHit = 0 }
    }
    $f = $folders[$folder]
    foreach ($hit in $files[$name].Lines.Values) {
        $f.Lines++
        if ($hit) {
            $f.LinesHit++
        }
    }
    foreach ($pair in $files[$name].Branches.Values) {
        $f.Branches += $pair[1]
        $f.BranchesHit += $pair[0]
    }
}

function Format-Rate([int] $hit, [int] $of) {
    if ($of -eq 0) {
        return '    -'
    }

    return (100.0 * $hit / $of).ToString('F1', $inv).PadLeft(5)
}

$summary = New-Object System.Collections.Generic.List[string]
$summary.Add(('{0,-14} {1,7} {2,7} {3,9} {4,9}' -f 'folder', 'lines', 'line %', 'branches', 'branch %'))
$all = @{ Lines = 0; LinesHit = 0; Branches = 0; BranchesHit = 0 }
foreach ($folder in ($folders.Keys | Sort-Object)) {
    $f = $folders[$folder]
    $mark = if ($Critical -contains $folder) { ' *' } else { '' }
    $summary.Add(('{0,-14} {1,7} {2,7} {3,9} {4,9}{5}' -f $folder, $f.Lines, (Format-Rate $f.LinesHit $f.Lines), $f.Branches, (Format-Rate $f.BranchesHit $f.Branches), $mark))
    foreach ($key in @('Lines', 'LinesHit', 'Branches', 'BranchesHit')) {
        $all[$key] += $f[$key]
    }
}
$summary.Add(('{0,-14} {1,7} {2,7} {3,9} {4,9}' -f 'Wander.Core', $all.Lines, (Format-Rate $all.LinesHit $all.Lines), $all.Branches, (Format-Rate $all.BranchesHit $all.Branches)))

$summary.Add('')
$summary.Add('* critical: branches not taken, by file (line: taken/of)')
foreach ($name in ($files.Keys | Sort-Object)) {
    $folder = if ($name -match '^([^\\]+)\\') { $matches[1] } else { '(root)' }
    if ($Critical -notcontains $folder) {
        continue
    }
    $open = @($files[$name].Branches.GetEnumerator() | Where-Object { $_.Value[0] -lt $_.Value[1] } | Sort-Object Key)
    $dark = @($files[$name].Lines.GetEnumerator() | Where-Object { -not $_.Value }).Count
    if ($open.Count -eq 0 -and $dark -eq 0) {
        continue
    }
    $summary.Add(('  {0}: {1} line(s) never run, {2} branch(es) open' -f $name, $dark, $open.Count))
    $shown = $open | Select-Object -First $PerFile | ForEach-Object { '{0}: {1}/{2}' -f $_.Key, $_.Value[0], $_.Value[1] }
    if ($shown) {
        $more = if ($open.Count -gt $PerFile) { ', ... ' + ($open.Count - $PerFile) + ' more' } else { '' }
        $summary.Add('    ' + ($shown -join ', ') + $more)
    }
}

$summary | ForEach-Object { Write-Output $_ }
[System.IO.File]::WriteAllLines((Join-Path $out 'summary.txt'), $summary, (New-Object System.Text.UTF8Encoding($false)))
Write-Output ''
Write-Output '  -> artifacts\coverage\summary.txt, coverage.cobertura.xml'

exit $code
