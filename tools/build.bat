@echo off
setlocal
rem Canonical build for KGS - uses VS Build Tools Roslyn csc directly,
rem no .NET SDK or framework targeting packs required.

set CSC="C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe"
if not exist %CSC% (
    echo Roslyn csc not found at %CSC% - adjust CSC in tools\build.bat
    exit /b 1
)

if "%KSPDIR%"=="" set KSPDIR=D:\KSP\KSP_1.12.5_KGS
set MANAGED=%KSPDIR%\KSP_x64_Data\Managed
set FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
set OUT=GameData\KerbalGuidanceSystems\Plugins
set ROOT=%~dp0..

pushd %ROOT%
if not exist %OUT% mkdir %OUT%

echo [1/2] KGS.Common
%CSC% /nologo /target:library /nostdlib /optimize+ /langversion:latest ^
    /out:%OUT%\KGS.Common.dll ^
    src\KGS.Common\*.cs ^
    /r:%FW%\mscorlib.dll /r:%FW%\System.dll || exit /b 1

echo [2/2] KGS.Plugin
%CSC% /nologo /target:library /nostdlib /optimize+ /langversion:latest ^
    /out:%OUT%\KGS.Plugin.dll ^
    src\KGS.Plugin\*.cs ^
    /r:%FW%\mscorlib.dll /r:%FW%\System.dll /r:%FW%\System.Core.dll ^
    /r:"%MANAGED%\Assembly-CSharp.dll" ^
    /r:"%MANAGED%\UnityEngine.dll" ^
    /r:"%MANAGED%\UnityEngine.AnimationModule.dll" ^
    /r:"%MANAGED%\UnityEngine.CoreModule.dll" ^
    /r:"%MANAGED%\UnityEngine.IMGUIModule.dll" ^
    /r:"%MANAGED%\UnityEngine.InputLegacyModule.dll" ^
    /r:%OUT%\KGS.Common.dll || exit /b 1

echo Syncing WebUI into GameData...
xcopy /E /I /Y WebUI GameData\KerbalGuidanceSystems\WebUI >nul

echo Build OK: %OUT%\KGS.Plugin.dll
popd
