@echo off
rem Builds and runs the tests. A small test window flashes on your main monitor.
rem "tests\run.cmd live" also stretches the real game window, if it is running.
setlocal
cd /d "%~dp0.."
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Core.dll
set OUT=%TEMP%\VPXCompanionTest.exe
"%CSC%" /nologo /target:exe /platform:anycpu /win32manifest:app.manifest /resource:app.ico,VPXCompanion.app.ico /main:VPXCompanion.Tests.EngineTest %REFS% /out:"%OUT%" src\*.cs tests\EngineTest.cs
if errorlevel 1 exit /b 1
"%OUT%" %*
