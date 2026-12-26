@echo off
rem Builds the plugin and packs a distributable release zip:
rem   release/KerbalGuidanceSystems-<version>.zip
rem Zip layout (standard KSP mod layout):
rem   GameData/KerbalGuidanceSystems/...   parts, plugins, WebUI, version file
rem   GameData/KerbalGuidanceSystems/LICENSE, README.md
rem User state (PluginData/settings.cfg, logs, onboard caches) is NOT shipped.
setlocal
set VERSION=0.1.0
cd /d "%~dp0.."

echo [1/4] Building plugin...
call tools\build.bat >nul
if errorlevel 1 (echo BUILD FAILED & exit /b 1)

echo [2/4] Staging...
if exist release\staging rmdir /s /q release\staging
mkdir release\staging\GameData\KerbalGuidanceSystems
robocopy GameData\KerbalGuidanceSystems release\staging\GameData\KerbalGuidanceSystems /E /XD Onboard /XF settings.cfg /NFL /NDL /NJH /NJS /R:1 /W:1 >nul
copy /y LICENSE release\staging\GameData\KerbalGuidanceSystems\ >nul
copy /y README.md release\staging\GameData\KerbalGuidanceSystems\ >nul

echo [3/4] Packing...
if exist release\KerbalGuidanceSystems-%VERSION%.zip del /q release\KerbalGuidanceSystems-%VERSION%.zip
powershell -NoProfile -Command "Compress-Archive -Path 'release\staging\GameData' -DestinationPath 'release\KerbalGuidanceSystems-%VERSION%.zip' -CompressionLevel Optimal"
if errorlevel 1 (echo PACK FAILED & exit /b 1)

echo [4/4] Cleaning staging...
rmdir /s /q release\staging
echo Done: release\KerbalGuidanceSystems-%VERSION%.zip
