@echo off
rem ===========================================================
rem  Wander - combined verification entry point.
rem
rem    tools\check.bat            build + format verify + strings + resources + layers + site + tests
rem    tools\check.bat run        + smoke launch of the app
rem    tools\check.bat quick      build + tests only - inside a piece of work, not before a commit
rem    tools\check.bat format     apply dotnet format (writes files)
rem    tools\check.bat deep [N]   build + the generated-input tests N times deeper (100), from a new start each day
rem    tools\check.bat cover      build + what of Core the tests reach, by folder; open branches in FileSystem, Undo, Operations
rem    tools\check.bat flaky [N]  build + the Core tests N times (20): which tests fail now and then
rem    tools\check.bat qa         build + harness selfcheck + smoke-walk
rem    tools\check.bat qa --rebuild   same, the sandbox regenerated first
rem
rem  Exit code 0 on success, non-zero on the first failed step.
rem ===========================================================
setlocal enabledelayedexpansion

set DOTNET="C:\Program Files\dotnet\dotnet.exe"
set SLN=Wander.slnx
rem  One place, because it drifted once: the app moved to a versioned Windows
rem  TFM and the smoke path below kept pointing at the old folder, so
rem  `check.bat run` reported "smoke launch FAILED" for a path that simply
rem  did not exist any more.
set TFM=net10.0-windows10.0.19041.0
set HARNESS=tests\Wander.Harness\bin\Debug\%TFM%\Wander.Harness.exe
set MODE=%1
if "%MODE%"=="" set MODE=check

rem  A word this file does not know used to run as the plain check: a typo
rem  in "run" skipped the smoke launch and still printed OK.
set KNOWN=
for %%m in (check run quick format qa flaky deep cover) do if /i "%MODE%"=="%%m" set KNOWN=1
if not defined KNOWN goto :unknown

rem  Warnings fail the build here (not in the project files: a warning in
rem  the middle of work should not stop Rider). NU190x - a package advisory
rem  published today - stays a warning: it is news, not this change.
set BUILD=%DOTNET% build %SLN% --nologo -warnaserror "-warnnotaserror:NU1900;NU1901;NU1902;NU1903;NU1904"

rem  The modes below are labels, not parenthesised blocks: `exit /b 1` from
rem  inside a block leaves cmd's exit code at 0, and `check.bat qa` answered
rem  0 for a failed scenario (2026-12-28).
if /i "%MODE%"=="format" goto :format
if /i "%MODE%"=="qa" goto :qa
if /i "%MODE%"=="flaky" goto :flaky
if /i "%MODE%"=="deep" goto :deep
if /i "%MODE%"=="cover" goto :cover
goto :check

:deep
rem  The tests that generate their inputs (Trials: operations and their
rem  undo, the decision machines, the format readers), with many times the
rem  cases of the ordinary run and other seeds than it has. Minutes; a
rem  failure names its seed - WANDER_TRIALS_FROM=seed replays it.
echo === build ===
%BUILD%
if errorlevel 1 exit /b 1
set DEPTH=%2
if "%DEPTH%"=="" set DEPTH=100
set /a WANDER_TRIALS=200*%DEPTH%
rem  Another stretch of seeds every day, the same within the day.
for /f %%s in ('powershell -NoProfile -Command "1000 * ((Get-Date) - [datetime]'2026-01-01').Days"') do set WANDER_TRIALS_FROM=%%s
echo.
echo === generated-input tests x %DEPTH%, seeds from %WANDER_TRIALS_FROM% ===
%DOTNET% test tests\Wander.Core.Tests\Wander.Core.Tests.csproj --no-build --nologo --verbosity minimal --filter "FullyQualifiedName~UndoModelTests|FullyQualifiedName~DecisionPropertyTests|FullyQualifiedName~ReaderFuzzTests|FullyQualifiedName~OperationFaultSweepTests"
exit /b %errorlevel%

:cover
echo === build ===
%BUILD%
if errorlevel 1 exit /b 1
echo.
echo === coverage of Wander.Core ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0coverage.ps1"
exit /b %errorlevel%

:flaky
echo === build ===
%BUILD%
if errorlevel 1 exit /b 1
set RUNS=%2
if "%RUNS%"=="" set RUNS=20
echo.
echo === tests x %RUNS% ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-tests.ps1" -Repeat %RUNS%
exit /b %errorlevel%

:unknown
echo unknown mode "%MODE%" - check, run, quick, format, qa, flaky, deep, cover
exit /b 64

:format
%DOTNET% format %SLN% --no-restore
exit /b %errorlevel%

:qa
rem  The window harness: minutes rather than seconds, because it generates a
rem  sandbox and drives the real application through it. Deliberately not
rem  part of the ordinary check - see docs/qa_harness.md, "Автоматизация".
echo === build ===
%BUILD%
if errorlevel 1 exit /b 1

echo.
echo === harness selfcheck ===
rem Generators against the readers the app uses. Cheap, and it is what
rem tells a broken scenario from a malformed test file.
"%~dp0..\%HARNESS%" selfcheck
if errorlevel 1 exit /b 1

echo.
echo === harness smoke-walk ===
rem --rebuild from a Claude session: its %TEMP% is virtualised and the
rem old sandbox there is empty - docs/qa_harness.md.
set REBUILD=
if /i "%2"=="--rebuild" set REBUILD=--rebuild
"%~dp0..\%HARNESS%" run "%~dp0..\tests\Wander.Harness\Scenarios\smoke-walk.json" %REBUILD%
rem The harness answers with its exit code: 0 passed, 2 a step failed,
rem 70 the harness itself fell over. The path to report.md is the last
rem line it prints, and it is the thing to read either way.
if %errorlevel% neq 0 goto :qa_failed

echo.
echo OK
exit /b 0

:qa_failed
echo   harness FAILED - read the report above
exit /b 1

:check

set T0=%time%
echo === build ===
%BUILD%
if errorlevel 1 exit /b 1
set T1=%time%
if /i "%MODE%"=="quick" goto :tests

echo.
echo === format verify ===
%DOTNET% format %SLN% --verify-no-changes --no-restore
if errorlevel 1 exit /b 1
set T2=%time%

echo.
echo === strings ===
rem Resource keys against Strings.resx. The tests cannot reach this (they
rem cover Wander.Core only), and a typo in a key shows up nowhere except as
rem the key itself appearing in the UI in place of a label.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-strings.ps1"
if errorlevel 1 exit /b 1

echo.
echo === resources ===
rem XAML resource keys: every one used is defined somewhere. Same blind
rem spot as the strings - a mistyped key fails only when its view is built.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check-resources.ps1"
if errorlevel 1 exit /b 1

echo.
echo === layers ===
rem Folders inside a project do not depend on each other in a circle
rem (ARCHITECTURE, rule O7). The cycles already written down there are the
rem baseline; a new edge of a cycle fails here, on the change that made it.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deps.ps1" -Check
if errorlevel 1 exit /b 1

echo.
echo === site ===
rem The site generator over docs/GUIDE.md and the landing: page structure,
rem slugs and every link, into artifacts\site - open index.html there to
rem look. Nothing is deployed from here (.github/workflows/site.yml does it
rem on a site-* tag; docs/SITE.md).
%DOTNET% run --project "%~dp0site" --no-build -- --out "%~dp0..\artifacts\site"
if errorlevel 1 exit /b 1
set T3=%time%

:tests
echo.
echo === tests ===
rem Through a script rather than `dotnet test` directly: same command, plus
rem one line per run in artifacts\test-runs.tsv - passed of total and the
rem time it took. The harness writes the same file (docs/qa_harness.md).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-tests.ps1"
if errorlevel 1 exit /b 1
set T4=%time%

if /i "%MODE%"=="run" (
    echo.
    echo === smoke run ===
    set EXE=src\Wander.App\bin\Debug\%TFM%\Wander.exe
    rem Its own data root, not %LOCALAPPDATA%\Wander: a smoke run opens a
    rem log and writes state.json like any other launch, and a check that
    rem runs a dozen times a day left a dozen two-second sessions in the
    rem real logs folder - and overwrote the real state.json on the way.
    set SMOKEDATA=%~dp0..\artifacts\smoke
    if exist "!SMOKEDATA!" rd /s /q "!SMOKEDATA!"
    rem --smoke keeps the window off-screen and closes it after a couple of
    rem seconds, and the exit code is the answer. Called directly rather than
    rem through `start`, so this batch waits for it and can read that code —
    rem the previous version launched, slept and killed, and printed "ok"
    rem even when the app had already died on startup.
    rem The existence check is not belt and braces: launching a path that is
    rem not there fails with cmd's own message and "see the logs", and the
    rem logs of a process that never started say nothing.
    rem A folder of the repository to start in: with no state.json a session
    rem starts in the working folder, and that is the user's Documents.
    if not exist "!EXE!" (
        echo   smoke launch FAILED - no such file: !EXE!
        set SMOKE_FAILED=1
    ) else (
        "!EXE!" --smoke --data-dir "!SMOKEDATA!\data" --folder "%~dp0..\tests\Fixtures"
        rem `if errorlevel 1` compares as signed and misses a .NET crash,
        rem which exits with 0xE0434352 — negative as an int32. `neq 0`
        rem catches both.
        if !errorlevel! neq 0 (
            set SMOKE_FAILED=1
        ) else (
            echo   smoke launch ok
            rem Green leaves nothing behind; red keeps the folder, because
            rem the log inside it is what the message below points at.
            rd /s /q "!SMOKEDATA!"
        )
    )
)

rem Reported out here, not inside the block above: `exit /b` from within a
rem parenthesised block leaves cmd's own exit code at whatever the last
rem command in it set — the echo — and check.bat is judged by that code.
if defined SMOKE_FAILED goto :smoke_failed

rem Where the time went, and whether the harness scenarios - which this
rem check does not run - were red the last time somebody ran them.
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0journal.ps1" -Brief -Times "build=%T0%|%T1%;format=%T1%|%T2%;strings+resources+layers+site=%T2%|%T3%;tests=%T3%|%T4%;smoke=%T4%|%time%" -Mode %MODE%

echo.
echo OK
exit /b 0

:smoke_failed
echo   smoke launch FAILED - see artifacts\smoke\data\logs (exit 3: a binding did not resolve, lines "BINDING")
exit /b 1
