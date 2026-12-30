@echo off
rem Starts PhoneFusion from this folder without installing anything.
if not exist "%~dp0app\PhoneFusion.exe" (
  echo PhoneFusion.exe was not found next to this file.
  echo If you opened this from inside the zip: close it, right-click the zip,
  echo choose Extract All, and start again from the extracted folder.
  pause
  exit /b 1
)
start "" "%~dp0app\PhoneFusion.exe"
