@echo off
REM Run this ON THE KIOSK PC to give the normal Windows desktop back.
REM Puts the previous shell (normally explorer.exe) back into the Winlogon key.
setlocal
cd /d "%~dp0"

set "EXE=%~dp0dist\EQMS-Kiosk.exe"
if not exist "%EXE%" (
    echo [ERROR] dist\EQMS-Kiosk.exe was not found.
    echo         Run build.bat first, then try again.
    echo.
    pause
    exit /b 1
)

echo Restoring explorer.exe as the Windows shell.
echo Approve the UAC prompt when Windows asks for administrator rights.
echo.
"%EXE%" --restore-shell

echo.
echo Sign out and back in ^(or reboot^) to get the normal desktop again.
echo.
pause
endlocal
