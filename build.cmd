@echo off
rem Builds dji-rc.exe with the C# compiler that ships with Windows (.NET Framework 4.x). No SDK needed.
rem   build.cmd         build
rem   build.cmd test    build, then run the built-in tests
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe not found at %CSC%
  exit /b 1
)
"%CSC%" /nologo /optimize+ /warn:4 /warnaserror+ /platform:x64 /target:exe /out:"%~dp0dji-rc.exe" ^
  /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /recurse:"%~dp0src\*.cs"
if errorlevel 1 exit /b 1
echo Built %~dp0dji-rc.exe
if /i "%~1"=="test" "%~dp0dji-rc.exe" selftest
