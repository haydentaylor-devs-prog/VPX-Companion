@echo off
rem Builds GameSpan.exe with the C# compiler that ships with Windows (.NET Framework 4.8).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Core.dll
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /win32manifest:app.manifest /win32icon:app.ico /resource:app.ico,GameSpan.app.ico %REFS% /out:GameSpan.exe src\*.cs
if errorlevel 1 exit /b 1
echo Built GameSpan.exe
