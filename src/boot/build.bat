@echo off
setlocal EnableDelayedExpansion
pushd "%~dp0"
set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"

if exist "%VSWHERE%" (
    for /f "usebackq tokens=*" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do (
        if exist "%%I\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%%I\VC\Auxiliary\Build\vcvars64.bat"
    )
)

if not defined VCVARS (
    for %%P in (
        "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
        "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
        "C:\Program Files\Microsoft Visual Studio\2022\Professional\VC\Auxiliary\Build\vcvars64.bat"
        "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\VC\Auxiliary\Build\vcvars64.bat"
    ) do (
        if not defined VCVARS if exist %%~P set "VCVARS=%%~P"
    )
)

if not defined VCVARS (
    echo ERROR: Visual Studio x64 C++ Build Tools ^(vcvars64.bat^) not found.
    popd
    exit /b 1
)

REM Locate MinHook sources (primary checkout or lane worktree)
set "MH=..\minhook"
if not exist "!MH!\src\hook.c" if exist "..\..\..\..\src\minhook\src\hook.c" set "MH=..\..\..\..\src\minhook"
if not exist "!MH!\src\hook.c" (
    echo ERROR: MinHook C sources not found at !MH!
    popd
    exit /b 1
)

call "%VCVARS%" >nul 2>&1

echo Compiling ModTheMewBoot.dll ^(with static MinHook + Plugin SDK + TLS RNG + Win32 HUD + VS Lobby + Error Capture^)...
cl /LD /O2 /W3 /WX /DUNICODE /D_UNICODE /nologo /I"..\..\include" /I"!MH!\include" /I"!MH!\src" ^
    modthemew_boot.c modthemew_hud.c modthemew_lobby.c modthemew_errors.c ^
    "!MH!\src\buffer.c" "!MH!\src\hook.c" "!MH!\src\trampoline.c" "!MH!\src\hde\hde64.c" ^
    /Fe:ModTheMewBoot.dll ^
    /link /DEF:modthemew_boot.def kernel32.lib user32.lib gdi32.lib
if errorlevel 1 (
    echo BUILD FAILED
    popd
    exit /b 1
)
del /Q *.obj *.exp *.lib >nul 2>&1
echo Build succeeded: ModTheMewBoot.dll
popd
