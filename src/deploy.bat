@echo off
setlocal EnableDelayedExpansion
REM ModTheMew build + deploy + launch
REM Usage: deploy.bat [--build-only | --no-launch | --kill | --loaddlls | --save-prefix NAME]
REM Loaders:
REM   v1.0 / v1.1: Mewjector v3.5+ (NexusMods #218) version.dll -> mods\ModTheMewBoot.dll -> mods\ModTheMew.dll
REM   v1.2+:       Mewjector OR native `-loaddlls 1 "mods/ModTheMewBoot.dll"` + `mods\modinfo.gon` (zero version.dll)

set BUILD_ONLY=0
set NO_LAUNCH=0
set FORCE_KILL=0
set USE_LOADDLLS=0
set "SAVE_PREFIX="
:parse_args
if "%~1"=="" goto :args_done
if /I "%~1"=="--build-only" set BUILD_ONLY=1
if /I "%~1"=="--no-launch" set NO_LAUNCH=1
if /I "%~1"=="--kill" set FORCE_KILL=1
if /I "%~1"=="--loaddlls" set USE_LOADDLLS=1
if /I "%~1"=="--save-prefix" (
    set "SAVE_PREFIX=%~2"
    shift
)
shift
goto :parse_args
:args_done

REM Locate Mewgenics install (env override -> standard Steam paths)
if defined MEWGENICS_DIR (
    set "GAME=%MEWGENICS_DIR%"
) else if exist "C:\Program Files (x86)\Steam\steamapps\common\Mewgenics\Mewgenics.exe" (
    set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Mewgenics"
) else if exist "C:\Program Files\Steam\steamapps\common\Mewgenics\Mewgenics.exe" (
    set "GAME=C:\Program Files\Steam\steamapps\common\Mewgenics"
) else if exist "D:\SteamLibrary\steamapps\common\Mewgenics\Mewgenics.exe" (
    set "GAME=D:\SteamLibrary\steamapps\common\Mewgenics"
) else (
    set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Mewgenics"
)

set "VSPATH=C:\Program Files (x86)\Microsoft Visual Studio\Installer"

REM Locate gitignored deps (support running from both primary checkout and .worktrees\<lane>\src)
set "MEWJECTOR=..\reference\mewjector"
if not exist "!MEWJECTOR!\version.dll" if not exist "!MEWJECTOR!\build.bat" (
    if exist "..\..\..\reference\mewjector\version.dll" set "MEWJECTOR=..\..\..\reference\mewjector"
    if not exist "!MEWJECTOR!\version.dll" if exist "..\..\..\reference\mewjector\build.bat" set "MEWJECTOR=..\..\..\reference\mewjector"
)

set "MINHOOK_DLL=minhook\MinHook.x64.dll"
if not exist "!MINHOOK_DLL!" if exist "..\..\..\src\minhook\MinHook.x64.dll" set "MINHOOK_DLL=..\..\..\src\minhook\MinHook.x64.dll"

set "MODINFO_GON=..\mod\modinfo.gon"
if not exist "!MODINFO_GON!" if exist "..\..\..\mod\modinfo.gon" set "MODINFO_GON=..\..\..\mod\modinfo.gon"

REM Only terminate running game when launching or explicitly requested via --kill
if !BUILD_ONLY!==0 (
    if !NO_LAUNCH!==0 set FORCE_KILL=1
    if !FORCE_KILL!==1 (
        echo Stopping Mewgenics.exe if running...
        taskkill /F /IM Mewgenics.exe >nul 2>&1
        timeout /t 1 /nobreak >nul
    )
)

REM Build boot shim (embeds MinHook statically + TLS RNG + Win32 HUD)
echo Building ModTheMewBoot.dll...
pushd boot
call build.bat
popd
if not exist boot\ModTheMewBoot.dll goto :error

REM Build ModTheMew NativeAOT DLL
echo Building ModTheMew.dll...
set "PATH=%PATH%;%VSPATH%"
dotnet publish -c Release -r win-x64 --self-contained -v q
if errorlevel 1 goto :error

if !BUILD_ONLY!==1 (
    echo Build-only complete: bin\Release\net8.0\win-x64\publish\ModTheMew.dll and boot\ModTheMewBoot.dll
    goto :done
)

REM Build Mewjector if needed unless deploying strictly for v1.2 native -loaddlls
if !USE_LOADDLLS!==0 (
    if not exist "!MEWJECTOR!\version.dll" (
        if exist "!MEWJECTOR!\build.bat" (
            echo Building Mewjector version.dll...
            pushd "!MEWJECTOR!"
            call build.bat
            popd
        )
        if not exist "!MEWJECTOR!\version.dll" (
            echo ERROR: Mewjector version.dll not found at !MEWJECTOR!
            echo Install Mewjector v3.5 from Nexus #218 or clone github.com/githubuser508/mewjector to reference\mewjector
            goto :error
        )
    )
)

if not exist "!GAME!\Mewgenics.exe" (
    echo ERROR: Mewgenics.exe not found at "!GAME!". Set MEWGENICS_DIR to your install folder.
    goto :error
)

REM Deploy
echo Deploying to !GAME!...
if not exist "!GAME!\mods" mkdir "!GAME!\mods"
if not exist "!GAME!\lua_mods" mkdir "!GAME!\lua_mods"

if !USE_LOADDLLS!==0 (
    copy /Y "!MEWJECTOR!\version.dll" "!GAME!\version.dll" >nul
    if not exist "!GAME!\chainloader.ini" copy /Y "!MEWJECTOR!\chainloader.ini" "!GAME!\chainloader.ini" >nul
)
del /Q "!GAME!\version_real.dll" >nul 2>&1

copy /Y bin\Release\net8.0\win-x64\publish\ModTheMew.dll "!GAME!\mods\ModTheMew.dll" >nul
copy /Y boot\ModTheMewBoot.dll "!GAME!\mods\ModTheMewBoot.dll" >nul
if exist bin\Release\net8.0\win-x64\publish\e_sqlite3.dll copy /Y bin\Release\net8.0\win-x64\publish\e_sqlite3.dll "!GAME!\mods\e_sqlite3.dll" >nul
if exist "!MODINFO_GON!" copy /Y "!MODINFO_GON!" "!GAME!\mods\modinfo.gon" >nul

REM Clear logs
del /Q "!GAME!\modthemew.log" >nul 2>&1
del /Q "!GAME!\mod_logs\chainloader.log" >nul 2>&1

if !NO_LAUNCH!==1 goto :done

REM Always isolate saves with -savefilename v12test when launching a v1.2+ binary without --save-prefix
if not defined SAVE_PREFIX (
    set "MTM_CHECK_EXE=!GAME!\Mewgenics.exe"
    powershell -NoProfile -Command "if ([System.IO.File]::ReadAllText($env:MTM_CHECK_EXE, [System.Text.Encoding]::GetEncoding(28591)).Contains('-savefilename')) { exit 0 } else { exit 1 }" >nul 2>&1
    if not errorlevel 1 set "SAVE_PREFIX=v12test"
    set "MTM_CHECK_EXE="
)

set "LAUNCH_ARGS="
if defined SAVE_PREFIX set "LAUNCH_ARGS=!LAUNCH_ARGS! -savefilename "!SAVE_PREFIX!""
if !USE_LOADDLLS!==1 set "LAUNCH_ARGS=!LAUNCH_ARGS! -loaddlls 1 "mods/ModTheMewBoot.dll""

echo Launching Mewgenics!LAUNCH_ARGS!...
start "" /D "!GAME!" Mewgenics.exe!LAUNCH_ARGS!

:done
echo Done!
exit /b 0

:error
echo BUILD FAILED
exit /b 1
