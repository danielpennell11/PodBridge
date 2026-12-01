@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET SDK isn't installed. Install it with:
  echo     winget install Microsoft.DotNet.SDK.8
  echo then run this file again.
  pause
  exit /b 1
)
echo Building PodBridge...
dotnet publish PodBridge.csproj -c Release -o "%~dp0dist"
if errorlevel 1 (
  echo.
  echo Build failed - copy the errors above and send them to Claude.
  pause
  exit /b 1
)
echo.
echo Done: "%~dp0dist\PodBridge.exe"
start "" "%~dp0dist"
pause
