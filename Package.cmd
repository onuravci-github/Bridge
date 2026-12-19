@echo off
rem Makes the Bridge installer - just double-click. Output: Dist\Bridge-<version>-Setup.exe and .sha256  (details: package.log)
rem Builds without test code (the Tests folder never goes into the package), then packs it with the Creaps Installer.
setlocal
cd /d "%~dp0"
if exist "Dist\publish" rmdir /s /q "Dist\publish"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -NoTests -OutDir "%~dp0Dist\publish" > "%~dp0package.log" 2>&1 || goto failed
copy /y LICENSE "Dist\publish\LICENSE.txt" >> "%~dp0package.log" 2>&1 || goto failed
set "PACK=%CREAPS_PACK%"
if "%PACK%"=="" set "PACK=%~dp0..\CreapsInstaller\Dist\creaps-pack.exe"
if not exist "%PACK%" (
  echo creaps-pack.exe not found. Run CreapsInstaller\Package.cmd first, or set CREAPS_PACK. >> "%~dp0package.log"
  goto failed
)
"%PACK%" Installer\manifest.json --out Dist >> "%~dp0package.log" 2>&1 || goto failed
echo Done: Dist\Bridge-*-Setup.exe
goto end
:failed
echo Packaging FAILED. Details: package.log
type "%~dp0package.log"
:end
if "%~1"=="" pause
