@echo off
setlocal
rem 打开 Emberwatch 工程。Unity 路径按以下顺序查找：
rem   1. 环境变量 UNITY_EDITOR_PATH
rem   2. 常见安装目录下的 6000.3.29f1
rem   3. Unity Hub 默认目录
set "VERSION=6000.3.29f1"

if defined UNITY_EDITOR_PATH (
    if exist "%UNITY_EDITOR_PATH%" goto :found
)

for %%R in ("E:\Unity" "D:\Unity" "C:\Unity" "C:\Program Files\Unity\Hub\Editor" "%LOCALAPPDATA%\Unity\Hub\Editor") do (
    if exist "%%~R\%VERSION%\Editor\Unity.exe" (
        set "UNITY_EDITOR_PATH=%%~R\%VERSION%\Editor\Unity.exe"
        goto :found
    )
)
for %%R in ("E:\Unity" "C:\Program Files\Unity\Hub\Editor") do (
    if exist "%%~R" (
        for /d %%D in ("%%~R\*") do (
            if exist "%%~D\Editor\Unity.exe" (
                set "UNITY_EDITOR_PATH=%%~D\Editor\Unity.exe"
                goto :found
            )
        )
    )
)

echo Unity %VERSION% was not found.
echo Install it, or set UNITY_EDITOR_PATH to your Unity.exe.
pause
exit /b 1

:found
echo Using Unity: %UNITY_EDITOR_PATH%
set "TEMP=%~dp0Builds\.unity-work\Temp"
set "TMP=%TEMP%"
set "UPM_CACHE_ROOT=%~dp0Builds\.unity-work\Upm"
if not exist "%TEMP%" mkdir "%TEMP%"
if not exist "%UPM_CACHE_ROOT%" mkdir "%UPM_CACHE_ROOT%"
start "" "%UNITY_EDITOR_PATH%" -projectPath "%~dp0." -openfile "%~dp0Assets\Scenes\Emberwatch.unity"
