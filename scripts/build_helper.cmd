@echo off
setlocal
cd /d "%~dp0.."
if /i "%VSCMD_ARG_TGT_ARCH%"=="x64" goto compile
if defined VSCMD_ARG_TGT_ARCH goto locate
where cl.exe >nul 2>&1 && goto compile
:locate
for /f "usebackq delims=" %%V in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%V"
if not defined VSROOT exit /b 1
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
:compile
if not exist build mkdir build
cl.exe /nologo /O2 /MT /W4 /WX /Fobuild\send_ctrl_c.obj /Fesing-box\send_ctrl_c.exe scripts\send_ctrl_c.c /link /MACHINE:X64
exit /b %errorlevel%
