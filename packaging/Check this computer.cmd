@echo off
rem Writes what PhoneFusion found on this computer to a text file and opens it.
rem Starts nothing else and works with PhoneFusion running or not.
if not exist "%~dp0app\PhoneFusion.exe" (
  echo PhoneFusion.exe was not found next to this file.
  echo If you opened this from inside the zip: close it, right-click the zip,
  echo choose Extract All, and start again from the extracted folder.
  pause
  exit /b 1
)
set "REPORT=%TEMP%\PhoneFusion-check.txt"
start "" /wait "%~dp0app\PhoneFusion.exe" "--preflight=%REPORT%"
if exist "%REPORT%" (start "" notepad "%REPORT%") else (echo The report could not be written. & pause)
