@echo off
rem Builds Bridge - just double-click. Output: App\Bridge.exe  (details: build.log)
rem If Bridge is running, the running exe is renamed to Bridge.old.exe; the new Bridge closes and deletes it when it starts.
cd /d "%~dp0"
if exist "App\Bridge.exe" (
  del /q "App\Bridge.old.exe" 2>nul
  ren "App\Bridge.exe" Bridge.old.exe
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %* > "%~dp0build.log" 2>&1
if errorlevel 1 (
  if not exist "App\Bridge.exe" if exist "App\Bridge.old.exe" ren "App\Bridge.old.exe" Bridge.exe
  echo Build FAILED. Details: build.log
  type "%~dp0build.log"
  pause
  exit /b 1
)
echo Built: App\Bridge.exe
timeout /t 3 >nul
