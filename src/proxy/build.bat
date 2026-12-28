@echo off
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1

echo [1/2] Compiling...
cl /c /nologo /O2 /W3 version.c
if errorlevel 1 goto :error

echo [2/2] Linking...
link /nologo /DLL /DEF:version.def /OUT:version.dll version.obj kernel32.lib user32.lib
if errorlevel 1 goto :error

echo Build succeeded: version.dll
goto :end

:error
echo BUILD FAILED
exit /b 1

:end
