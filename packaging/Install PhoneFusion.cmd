@echo off
rem Copies PhoneFusion into your own user account and adds it to the Start menu.
rem Needs no administrator rights. See tools\install.ps1 for exactly what it does.
if not exist "%~dp0tools\install.ps1" (
  echo The installer was not found next to this file.
  echo If you opened this from inside the zip: close it, right-click the zip,
  echo choose Extract All, and start again from the extracted folder.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\install.ps1"
pause
