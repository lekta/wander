<#
.SYNOPSIS
    The NuGet packages of the solution against the advisory database and
    the latest versions.

.DESCRIPTION
    Two lists, by `dotnet package list` over Wander.slnx:

      * vulnerable - direct and transitive, any severity; a hit fails the
        script (exit 1);
      * outdated - what has a newer version; reported, never a failure.

    Needs the network (nuget.org), which is why it is not a step of
    check.bat: a check that goes red when the Wi-Fi is down gets ignored.
    Run at release preparation and whenever a package is added.

    Restore already warns about advisories (NU1901-NU1904, NuGetAudit is on
    for every package of a .NET 10 project) - this is the same answer asked
    on purpose, with the transitive packages spelled out.

    Output is kept ASCII on purpose.

    Exit code: 0 no known vulnerability, 1 at least one, 2 the list could
    not be made (no network).
#>
[CmdletBinding()]
param(
    [string] $Root
)

$ErrorActionPreference = 'Continue'

if (-not $Root) {
    $Root = Split-Path -Parent $PSScriptRoot
}

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$sln = Join-Path $Root 'Wander.slnx'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'

Write-Output '=== vulnerable (direct and transitive) ==='
$vulnerable = @(& $dotnet package list --project $sln --vulnerable --include-transitive 2>&1 | ForEach-Object { [string] $_ })
$listed = $LASTEXITCODE
$vulnerable | ForEach-Object { Write-Output $_ }
if ($listed -ne 0) {
    Write-Output '  the list could not be made - no network?'
    exit 2
}

Write-Output ''
Write-Output '=== outdated ==='
& $dotnet package list --project $sln --outdated 2>&1 | ForEach-Object { Write-Output ([string] $_) }

# A package line of the listing starts with ">"; "has no vulnerable
# packages" lines do not.
$hits = @($vulnerable | Where-Object { $_ -match '^\s*>\s' })
if ($hits.Count -gt 0) {
    Write-Output ''
    Write-Output ('  {0} vulnerable package line(s)' -f $hits.Count)
    exit 1
}

exit 0
