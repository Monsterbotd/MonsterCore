@echo off
setlocal
pushd "%~dp0." || exit /b 1
echo Running the 30-minute MonsterCore stability test. Leave this window open.
powershell.exe -NoProfile -Command "$log=Join-Path $env:TEMP ('MonsterCore-Stability-'+(Get-Date -Format yyyyMMdd-HHmmss)+'.txt'); Write-Host ('Report: '+$log); & '.\MonsterCore.Tests.exe' --soak 30 2>&1 | Tee-Object -FilePath $log; exit $LASTEXITCODE"
set "code=%errorlevel%"
if not "%code%"=="0" echo Test failed. Review the output above.
popd
pause
exit /b %code%
