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

call "%VCVARS%" >nul 2>&1

echo Compiling sample_plugin.dll...
cl /LD /O2 /W4 /WX /nologo /I"..\..\include" sample_plugin.c /Fe:sample_plugin.dll /link kernel32.lib
if errorlevel 1 (
    echo BUILD FAILED
    popd
    exit /b 1
)
del /Q *.obj *.exp *.lib >nul 2>&1
echo Build succeeded: sample_plugin.dll
popd
