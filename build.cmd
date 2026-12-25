@echo off
rem Exit AudioToggle from its tray icon first, or the .exe will be locked.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /out:AudioToggle.exe AudioToggle.cs
