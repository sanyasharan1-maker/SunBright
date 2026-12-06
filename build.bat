@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found in Microsoft.NET Framework v4.0.30319.
    exit /b 1
)

echo Stopping running SunBright.exe if any...
taskkill /f /im SunBright.exe >nul 2>nul
ping -n 2 127.0.0.1 >nul

echo Building SunBright.exe...
"%CSC%" /target:winexe /platform:x64 /nologo /optimize+ /win32icon:"%~dp0src\app.ico" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0SunBright.exe" src\Program.cs src\Lang.cs src\Theme.cs src\DdcController.cs src\ScheduleManager.cs src\PopupForm.cs src\SettingsForm.cs

if errorlevel 1 (
    echo.
    echo [ERROR] SunBright.exe build failed!
    exit /b 1
)

echo BUILD OK: %~dp0SunBright.exe

echo Building SunBrightSetup.exe...
"%CSC%" /target:winexe /platform:x64 /nologo /optimize+ /win32icon:"%~dp0src\app.ico" /win32manifest:"%~dp0installer\setup.manifest" /resource:"%~dp0SunBright.exe",SunBright.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0SunBrightSetup.exe" installer\SetupProgram.cs src\Lang.cs src\Theme.cs

if errorlevel 1 (
    echo.
    echo [ERROR] SunBrightSetup.exe build failed!
    exit /b 1
)

echo BUILD OK: %~dp0SunBrightSetup.exe

if /i "%~1"=="--no-run" exit /b 0

echo Launching SunBright.exe...
start "" "%~dp0SunBright.exe"
exit /b 0
