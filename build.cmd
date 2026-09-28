@echo off
rem Builds CMR04 Rewind into out\ : dinput8.dll (core), RewindTest.exe (test tool).
rem Needs Visual Studio or Build Tools with the C++ x86 compiler and a Windows SDK.
setlocal
set "ROOT=%~dp0"
pushd "%ROOT%" || exit /b 1

set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" ( echo vswhere.exe not found: install Visual Studio Build Tools & goto :fail )
set "VS="
"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath >"%TEMP%\cmr04rewind-vs.txt"
set /p VS=<"%TEMP%\cmr04rewind-vs.txt"
del "%TEMP%\cmr04rewind-vs.txt" >nul 2>&1
if not defined VS ( echo Visual Studio C++ tools not found & goto :fail )
call "%VS%\VC\Auxiliary\Build\vcvars32.bat" >nul 2>&1 || goto :fail

if not exist out\obj\dll mkdir out\obj\dll
if not exist out\obj\test mkdir out\obj\test
set "CORE=src\core\config.cpp src\core\log.cpp src\core\rewind.cpp src\core\engine\*.cpp src\core\features\*.cpp"
set "CFLAGS=/nologo /std:c++17 /O2 /MT /W4 /WX /EHsc /utf-8 /DWIN32_LEAN_AND_MEAN /DNOMINMAX /D_CRT_SECURE_NO_WARNINGS"

echo [1/2] dinput8.dll
cl %CFLAGS% /LD /Fo"out\obj\dll\\" %CORE% src\core\dllmain.cpp src\core\regshim.cpp /Fe"out\dinput8.dll" /link /DEF:src\core\dinput8.def /NOIMPLIB /NOEXP advapi32.lib user32.lib >out\build-dll.log || ( type out\build-dll.log & goto :fail )
echo [2/2] RewindTest.exe
cl %CFLAGS% /Fo"out\obj\test\\" %CORE% src\test\RewindTest.cpp /Fe"out\RewindTest.exe" advapi32.lib >out\build-test.log || ( type out\build-test.log & goto :fail )

echo Build OK
popd
exit /b 0
:fail
popd
exit /b 1
