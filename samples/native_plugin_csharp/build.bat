@echo off
setlocal EnableDelayedExpansion
pushd "%~dp0"

set "VSPATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer"
set "PATH=%PATH%;%VSPATH%"

set "BUILD_TMP=%TEMP%\ModTheMew_SamplePluginCSharp"
set "PUB_DIR=!BUILD_TMP!\publish"

echo Publishing NativeAOT SamplePluginCSharp.dll...
dotnet publish SamplePluginCSharp.csproj -c Release -r win-x64 --self-contained -v q -o "!PUB_DIR!"
if errorlevel 1 (
    echo BUILD FAILED
    popd
    exit /b 1
)

if not exist "!PUB_DIR!\SamplePluginCSharp.dll" (
    echo ERROR: Published SamplePluginCSharp.dll not found at "!PUB_DIR!\SamplePluginCSharp.dll"
    popd
    exit /b 1
)

copy /Y "!PUB_DIR!\SamplePluginCSharp.dll" "SamplePluginCSharp.dll" >nul
echo Build succeeded: SamplePluginCSharp.dll
popd
