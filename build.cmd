@echo off
rem Builds CMR04 Rewind into out\ : dinput8.dll (core), RewindTest.exe and NetTest.exe (tests), CMR04Rewind.exe (launcher).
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
set "CORE=src\core\config.cpp src\core\log.cpp src\core\live.cpp src\core\rewind.cpp src\core\engine\*.cpp src\core\features\*.cpp"
set "CFLAGS=/nologo /MP /std:c++17 /O2 /MT /W4 /WX /EHsc /utf-8 /DWIN32_LEAN_AND_MEAN /DNOMINMAX /D_CRT_SECURE_NO_WARNINGS"

echo [1/3] dinput8.dll
cl %CFLAGS% /LD /Fo"out\obj\dll\\" %CORE% src\core\dllmain.cpp src\core\regshim.cpp src\core\display.cpp src\core\quit.cpp src\core\files.cpp src\core\input\*.cpp src\core\overlay\*.cpp src\core\net\*.cpp /Fe"out\dinput8.dll" /link /DEF:src\core\dinput8.def /NOIMPLIB /NOEXP /MAP:out\dinput8.map advapi32.lib user32.lib gdi32.lib dxguid.lib hid.lib setupapi.lib ws2_32.lib winhttp.lib delayimp.lib /DELAYLOAD:winhttp.dll >out\build-dll.log || ( type out\build-dll.log & goto :fail )
echo [2/3] RewindTest.exe
cl %CFLAGS% /Fo"out\obj\test\\" %CORE% src\test\RewindTest.cpp /Fe"out\RewindTest.exe" advapi32.lib >out\build-test.log || ( type out\build-test.log & goto :fail )
if not exist out\obj\net mkdir out\obj\net
cl %CFLAGS% /Fo"out\obj\net\\" %CORE% src\test\NetTest.cpp src\core\net\links.cpp src\core\net\lobby.cpp /Fe"out\NetTest.exe" /link advapi32.lib ws2_32.lib winhttp.lib >out\build-net.log || ( type out\build-net.log & goto :fail )

echo [3/3] CMR04Rewind.exe
rem the map files of the HD textures travel inside the launcher
set "MAPS="
for %%F in (tools\hd\maps\*.map tools\hd\maps\*.inc) do call set "MAPS=%%MAPS%% /resource:%%F,hd.%%~nxF"
set "CSC=%VS%\MSBuild\Current\Bin\Roslyn\csc.exe"
set "REF=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8.1"
if not exist "%REF%\mscorlib.dll" set "REF=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
if not exist "%REF%\mscorlib.dll" set "REF=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
rem the WPF assemblies sit in a folder of their own when only the runtime is there
set "WPF=%REF%\"
if not exist "%WPF%PresentationCore.dll" set "WPF=%REF%\WPF\"
"%CSC%" /nologo /noconfig /nostdlib+ /target:winexe /platform:x86 /optimize+ /warnaserror+ /langversion:7.3 /reference:"%REF%\mscorlib.dll" /reference:"%REF%\System.dll" /reference:"%REF%\System.Core.dll" /reference:"%REF%\System.Drawing.dll" /reference:"%WPF%WindowsBase.dll" /reference:"%WPF%PresentationCore.dll" /reference:"%WPF%PresentationFramework.dll" /reference:"%REF%\System.Xaml.dll" /reference:"%REF%\System.Xml.dll" /reference:"%REF%\System.Numerics.dll" /reference:"%REF%\System.Runtime.Serialization.dll" /win32manifest:src\launcher\app.manifest /win32icon:src\launcher\app.ico /resource:src\launcher\Theme.xaml,Rewind.Theme.xaml /resource:out\dinput8.dll,Rewind.core.dll %MAPS% /out:out\CMR04Rewind.exe src\launcher\*.cs src\launcher\hd\*.cs >out\build-launcher.log || ( type out\build-launcher.log & goto :fail )
rem the HD texture converter works on large pictures: let the 32-bit launcher use 4 GB
editbin /nologo /LARGEADDRESSAWARE out\CMR04Rewind.exe >>out\build-launcher.log || ( type out\build-launcher.log & goto :fail )

echo Build OK
popd
exit /b 0
:fail
popd
exit /b 1
