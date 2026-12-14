@echo off
rem Discovery Copilot launcher. Usage:
rem   START.bat                      live interview (dashboard opens in your browser)
rem   START.bat probe                environment / audio device report
rem   START.bat feasibility --setup both --seconds 30
rem   START.bat replay               synthetic interview replay (free, offline)
rem   START.bat config-test          check API key + model availability (free)
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET 8 SDK not found. Install it with:  winget install Microsoft.DotNet.SDK.8
  pause
  exit /b 1
)
dotnet build "src\DiscoveryCopilot\DiscoveryCopilot.csproj" -c Release -f net8.0-windows --nologo -v q
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
"src\DiscoveryCopilot\bin\Release\net8.0-windows\DiscoveryCopilot.exe" %*
echo.
pause
