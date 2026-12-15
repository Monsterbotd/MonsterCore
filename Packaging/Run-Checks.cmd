@echo off
"%~dp0MonsterCore.Tests.exe"
set "code=%errorlevel%"
pause
exit /b %code%
