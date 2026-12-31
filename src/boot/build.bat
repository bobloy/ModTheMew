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

REM Locate vendored Dear ImGui v1.92.9b sources (primary checkout or lane worktree)
set "IMGUI=..\imgui"
if not exist "!IMGUI!\imgui.cpp" if exist "..\..\..\..\src\imgui\imgui.cpp" set "IMGUI=..\..\..\..\src\imgui"
if not exist "!IMGUI!\imgui.cpp" (
    echo ERROR: Vendored Dear ImGui sources not found at !IMGUI!
    popd
    exit /b 1
)

call "%VCVARS%" >nul 2>&1

del /Q *.obj *.exp *.lib >nul 2>&1

echo Compiling ModTheMewBoot C modules + MinHook...
cl /c /O2 /MT /W3 /WX /DUNICODE /D_UNICODE /nologo ^
    /I"..\..\include" /I"!MH!\include" /I"!MH!\src" ^
    modthemew_boot.c modthemew_hud.c modthemew_lobby.c modthemew_errors.c ^
    "!MH!\src\buffer.c" "!MH!\src\hook.c" "!MH!\src\trampoline.c" "!MH!\src\hde\hde64.c"
if errorlevel 1 (
    echo BUILD FAILED ^(C sources^)
    popd
    exit /b 1
)

echo Compiling ModTheMewBoot OpenGL Dear ImGui Overlay ^(C++17^)...
cl /c /std:c++17 /EHsc /O2 /MT /W3 /WX /DUNICODE /D_UNICODE /nologo ^
    /I"..\..\include" /I"!MH!\include" /I"!IMGUI!" /I"!IMGUI!\backends" ^
    modthemew_overlay.cpp
if errorlevel 1 (
    echo BUILD FAILED ^(modthemew_overlay.cpp^)
    popd
    exit /b 1
)

echo Compiling vendored Dear ImGui v1.92.9b ^(Win32 + OpenGL3 backends^)...
cl /c /std:c++17 /EHsc /O2 /MT /W3 /DUNICODE /D_UNICODE /nologo ^
    /I"!IMGUI!" /I"!IMGUI!\backends" ^
    "!IMGUI!\imgui.cpp" "!IMGUI!\imgui_draw.cpp" "!IMGUI!\imgui_tables.cpp" "!IMGUI!\imgui_widgets.cpp" ^
    "!IMGUI!\backends\imgui_impl_win32.cpp" "!IMGUI!\backends\imgui_impl_opengl3.cpp"
if errorlevel 1 (
    echo BUILD FAILED ^(Dear ImGui^)
    popd
    exit /b 1
)

echo Linking ModTheMewBoot.dll ^(static MinHook + Plugin SDK + OpenGL Dear ImGui Overlay + HUD + VS Lobby + Error Capture^)...
link /DLL /NOLOGO /OPT:REF /OPT:ICF /DEF:modthemew_boot.def /OUT:ModTheMewBoot.dll ^
    modthemew_boot.obj modthemew_hud.obj modthemew_lobby.obj modthemew_errors.obj modthemew_overlay.obj ^
    buffer.obj hook.obj trampoline.obj hde64.obj ^
    imgui.obj imgui_draw.obj imgui_tables.obj imgui_widgets.obj imgui_impl_win32.obj imgui_impl_opengl3.obj ^
    kernel32.lib user32.lib gdi32.lib opengl32.lib
if errorlevel 1 (
    echo BUILD FAILED ^(link^)
    popd
    exit /b 1
)

del /Q *.obj *.exp *.lib >nul 2>&1
echo Build succeeded: ModTheMewBoot.dll
popd
