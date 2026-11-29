@echo off
setlocal
if not defined UNITY_EDITOR_PATH set "UNITY_EDITOR_PATH=E:\Unity\6000.3.29f1\Editor\Unity.exe"
if not exist "%UNITY_EDITOR_PATH%" set "UNITY_EDITOR_PATH=%ProgramFiles%\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe"
if not exist "%UNITY_EDITOR_PATH%" (
    echo Unity 6000.3.29f1 was not found.
    pause
    exit /b 1
)
set "TEMP=%~dp0Builds\.unity-work\Temp"
set "TMP=%TEMP%"
set "UPM_CACHE_ROOT=%~dp0Builds\.unity-work\Upm"
if not exist "%TEMP%" mkdir "%TEMP%"
if not exist "%UPM_CACHE_ROOT%" mkdir "%UPM_CACHE_ROOT%"
start "" "%UNITY_EDITOR_PATH%" -projectPath "%~dp0." -openfile "%~dp0Assets\Scenes\Emberwatch.unity"
