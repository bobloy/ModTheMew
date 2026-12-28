@echo off
setlocal EnableDelayedExpansion
REM ModTheMew build + deploy + launch
REM Usage: deploy.bat [--build-only | --no-launch | --kill]
REM Loader: Mewjector v3.5+ (NexusMods #218), built from reference\mewjector.
REM Load chain: Mewjector version.dll -> mods\ModTheMewBoot.dll -> mods\ModTheMew.dll

set BUILD_ONLY=0
set NO_LAUNCH=0
set FORCE_KILL=0
for %%A in (%*) do (
    if /I "%%~A"=="--build-only" set BUILD_ONLY=1
    if /I "%%~A"=="--no-launch" set NO_LAUNCH=1
    if /I "%%~A"=="--kill" set FORCE_KILL=1
)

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

REM Build Mewjector if needed (clone: git clone https://github.com/githubuser508/mewjector reference\mewjector)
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

if not exist "!GAME!\Mewgenics.exe" (
    echo ERROR: Mewgenics.exe not found at "!GAME!". Set MEWGENICS_DIR to your install folder.
    goto :error
)

REM Deploy
echo Deploying to !GAME!...
if not exist "!GAME!\mods" mkdir "!GAME!\mods"
if not exist "!GAME!\lua_mods" mkdir "!GAME!\lua_mods"

copy /Y "!MEWJECTOR!\version.dll" "!GAME!\version.dll" >nul
if not exist "!GAME!\chainloader.ini" copy /Y "!MEWJECTOR!\chainloader.ini" "!GAME!\chainloader.ini" >nul
del /Q "!GAME!\version_real.dll" >nul 2>&1

copy /Y bin\Release\net8.0\win-x64\publish\ModTheMew.dll "!GAME!\mods\ModTheMew.dll" >nul
copy /Y boot\ModTheMewBoot.dll "!GAME!\mods\ModTheMewBoot.dll" >nul
if exist bin\Release\net8.0\win-x64\publish\e_sqlite3.dll copy /Y bin\Release\net8.0\win-x64\publish\e_sqlite3.dll "!GAME!\mods\e_sqlite3.dll" >nul

REM Clear logs
del /Q "!GAME!\modthemew.log" >nul 2>&1
del /Q "!GAME!\mod_logs\chainloader.log" >nul 2>&1

if !NO_LAUNCH!==1 goto :done

echo Launching Mewgenics...
start /D "!GAME!" Mewgenics.exe

:done
echo Done!
exit /b 0

:error
echo BUILD FAILED
exit /b 1
