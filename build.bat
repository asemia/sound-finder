@echo off
rem Build Sound Finder with the C# compiler that ships with Windows (.NET Framework 4.x).
rem No SDK or internet needed. Output: dist\SoundFinder.exe
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set CSC=%FW%\csc.exe
if not exist "%CSC%" echo csc.exe not found in %FW% && exit /b 1
if not exist dist mkdir dist
if not exist build mkdir build

"%CSC%" /nologo /codepage:65001 /target:exe /out:build\MakeIcon.exe /r:System.Drawing.dll tools\MakeIcon.cs || exit /b 1
build\MakeIcon.exe src\app.ico || exit /b 1

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /warn:3 ^
 /out:dist\SoundFinder.exe ^
 /win32icon:src\app.ico /win32manifest:src\app.manifest ^
 /resource:src\app.ico,app.ico ^
 /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
 /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" ^
 /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
 src\*.cs || exit /b 1

echo Build OK: dist\SoundFinder.exe
