@echo off
setlocal
rem Installs the mod into the local KSP copy by syncing our GameData
rem subfolder into the KSP install's GameData directory.

if "%KSPDIR%"=="" set KSPDIR=D:\KSP\KSP_1.12.5_KGS
set SRC=%~dp0..\GameData\KerbalGuidanceSystems
set DST=%KSPDIR%\GameData\KerbalGuidanceSystems

if not exist "%KSPDIR%\KSP_x64.exe" (
    echo KSPDIR "%KSPDIR%" does not look like a KSP install
    exit /b 1
)

echo Installing KGS to %DST%
robocopy "%SRC%" "%DST%" /E /NFL /NDL /NJH /R:1 /W:1
echo Done. robocopy exit %errorlevel% (values ^<8 are success)
