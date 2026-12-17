@echo off
setlocal
echo AndroidDesk Link 5.4 - Optional ADB and scrcpy setup
echo Google Android SDK terms: https://developer.android.com/studio/terms
echo scrcpy: https://github.com/Genymobile/scrcpy
choice /M "Agree to the applicable terms and download the official archives"
if errorlevel 2 exit /b 1
powershell.exe -NoProfile -File "%~dp0Install-DeviceTools.ps1"
if errorlevel 1 (
  echo Installation failed. See README.md for manual setup.
  pause
  exit /b 1
)
pause
