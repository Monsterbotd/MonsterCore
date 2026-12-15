@echo off
setlocal
pushd "%~dp0." || exit /b 1
dotnet run --project MonsterCore.Tests --no-build
set "result=%errorlevel%"
popd
if not "%result%"=="0" echo Test run failed. Check the output above.
if /i not "%~1"=="--no-pause" pause
exit /b %result%

