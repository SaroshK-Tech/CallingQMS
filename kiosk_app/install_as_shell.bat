@echo off
REM Run this ON THE KIOSK PC to make EQMS Kiosk the Windows shell.
REM Windows then starts dist\EQMS-Kiosk.exe instead of explorer.exe at sign-in,
REM so the ticket screen is the first (and only) thing on screen after boot.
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

if not exist "kiosk_app.ini" (
    echo [WARNING] kiosk_app.ini does not exist yet.
    echo           The app will ask for the server URL on the next start.
    echo.
)

echo Installing EQMS Kiosk as the Windows shell.
echo Approve the UAC prompt when Windows asks for administrator rights.
echo.
"%EXE%" --install-shell

echo.
echo If the UAC prompt was approved, sign out and back in ^(or reboot^).
echo The kiosk screen will start instead of the normal desktop.
echo.
echo To undo this later:
echo   - double-click uninstall_shell.bat, or
echo   - double-click dist\EQMS-Kiosk.exe and choose "Restore Explorer shell" in service mode,
echo   - or in an emergency press Ctrl+Alt+Del, open Task Manager,
echo     File -^> Run new task -^> explorer.exe
echo     and set Shell back to explorer.exe in
echo     HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon
echo.
pause
endlocal
