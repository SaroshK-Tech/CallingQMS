@echo off
REM Build the standalone EQMS kiosk dispenser EXE.
REM Uses the C# compiler that ships with .NET Framework 4.x - no SDK, NuGet or
REM Visual Studio installation is required.
setlocal
cd /d "%~dp0"

REM Optional output name override, e.g.  set EQMS_EXE_NAME=EQMS-Kiosk-App.exe && build.bat
REM Useful when antivirus blocks the default file name in dist\.
set "EXENAME=EQMS-Kiosk.exe"
if defined EQMS_EXE_NAME set "EXENAME=%EQMS_EXE_NAME%"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] .NET Framework 4.x compiler ^(csc.exe^) was not found.
    echo         Install .NET Framework 4.8 on this PC and try again.
    exit /b 1
)

if not exist "dist" mkdir "dist"
if not exist "assets\logo01.png" (
    echo [ERROR] assets\logo01.png is missing.
    exit /b 1
)
copy /y "assets\logo01.png" "dist\logo01.png" >nul

set "ICONOPT="
if exist "assets\eqms.ico" set "ICONOPT=/win32icon:assets\eqms.ico"

echo Compiling %EXENAME%...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /debug- /win32manifest:app.manifest %ICONOPT% ^
    /out:"dist\%EXENAME%" ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Security.dll ^
    src\*.cs
if errorlevel 1 (
    echo.
    echo [ERROR] Build failed. See the compiler output above.
    exit /b 1
)

echo.
echo Build complete: dist\%EXENAME%
echo.
echo   Run now      : dist\%EXENAME%
echo   Configure    : dist\%EXENAME% --config
echo   Install shell: install_as_shell.bat   ^(admin / UAC^)
echo   Remove shell : uninstall_shell.bat    ^(admin / UAC^)
echo.
endlocal
