@echo off
rem Removes PhoneFusion from this user account. The script is run from a copy in
rem the temporary folder, because it deletes the folder this file is in.
copy /y "%~dp0tools\uninstall.ps1" "%TEMP%\PhoneFusion-uninstall.ps1" >nul || (echo The uninstaller was not found next to this file. & pause & exit /b 1)
(powershell -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\PhoneFusion-uninstall.ps1" -Target "%~dp0." & pause & exit /b)
