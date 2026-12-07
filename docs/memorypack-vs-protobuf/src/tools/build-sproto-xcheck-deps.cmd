@echo off
rem Builds the two Lua C modules needed by the sproto cross-check (sp-xcheck):
rem   ext\sproto-lua-build\sproto\core.dll  = the reference implementation's C core (cloudwu/sproto)
rem   ext\sproto-lua-build\lpeg.dll         = lpeg, required by sprotoparser.lua
rem Usage (from the serlab directory):  tools\build-sproto-xcheck-deps.cmd [Lua install dir]
rem Needs git, the VS 2022 C compiler (cl.exe) and a clone of cloudwu/sproto in ext\sproto-lua-upstream.
rem The Lua install dir must have include\ and lib\lua54.lib (Lua 5.4; the core must be built against
rem the same Lua that runs the check).
rem
rem The C core is built from ONE PINNED COMMIT of the reference, not from the clone's HEAD.
rem e93fd5a (2026-08-15, PR #123 "Reject overflowing field-size prefixes") changed todword() to return
rem size_t. The expression p[0] | p[1]<<8 | p[2]<<16 | p[3]<<24 is a signed int, so every dword whose
rem top byte is >= 0x80 now comes back sign-extended. In the 64-bit decode path that turns "low | hi<<32"
rem into 0xFFFFFFFF........, so the reference decodes doubles / 64-bit values whose low dword has bit 31
rem set as garbage (NaN for doubles) and fails to round-trip its own encoding.
rem 5b63245 (2025-12-29) is the last commit before that change.
rem
rem Left behind afterwards: the two dlls and src\ (the pinned C sources + COMMIT.txt). Object files,
rem import libraries and .exp files are removed.
rem No setlocal on purpose: a version with setlocal before the vcvars64 call was seen to stop silently
rem right after that call. Variables set here leak into the caller (harmless); the working directory
rem is restored with popd.
set LUA=%~1
if "%LUA%"=="" set LUA=C:\Users\Administrator\AppData\Local\Programs\Lua
set SPROTO_COMMIT=5b63245c5ebd243cad495b4fc1755ba8b6064ba6
set SRC_SPROTO=%~dp0..\ext\sproto-lua-upstream
set SRC_LPEG=%~dp0..\ext\lpeg-src\lpeg-1.1.0
set OUT=%~dp0..\ext\sproto-lua-build
set SRC=%OUT%\src
set OBJ=%OUT%\obj
set VCVARS=%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat

rem Every check runs before anything on disk is touched.
if not exist "%SRC_SPROTO%\.git" (
    echo missing clone %SRC_SPROTO% - run: git clone https://github.com/cloudwu/sproto ext/sproto-lua-upstream
    exit /b 1
)
if not exist "%SRC_LPEG%\lptree.c" (
    echo missing %SRC_LPEG%\lptree.c - unpack the lpeg 1.1.0 source tarball there
    exit /b 1
)
if not exist "%LUA%\lib\lua54.lib" (
    echo missing %LUA%\lib\lua54.lib - pass a Lua 5.4 install dir as the first argument
    exit /b 1
)
if not exist "%VCVARS%" (
    echo missing %VCVARS% - needs VS 2022 with the "Desktop development with C++" workload; edit VCVARS in this script if VS is elsewhere
    exit /b 1
)
where git >nul 2>&1
if errorlevel 1 (
    echo git is not on PATH
    exit /b 1
)
set VSCMD_SKIP_SENDTELEMETRY=1
call "%VCVARS%" >nul 2>&1
where cl >nul 2>&1
if errorlevel 1 (
    echo cannot set up the MSVC environment: cl.exe is not on PATH after vcvars64.bat
    exit /b 1
)

rem Extract the pinned C sources (the clone itself is left untouched).
rem COMMIT.txt is removed here and written again only after the build succeeded, so it always names
rem a commit that was really built into core.dll.
if not exist "%SRC%" mkdir "%SRC%"
del "%SRC%\COMMIT.txt" 2>nul
if exist "%SRC%\COMMIT.txt" (
    echo cannot replace %SRC%\COMMIT.txt - it is read-only or in use
    exit /b 1
)
for %%f in (sproto.c lsproto.c sproto.h msvcint.h) do (
    git -C "%SRC_SPROTO%" show %SPROTO_COMMIT%:%%f > "%SRC%\%%f"
    if errorlevel 1 (
        echo cannot extract %%f from %SRC_SPROTO% @ %SPROTO_COMMIT%
        exit /b 1
    )
)

if not exist "%OUT%\sproto" mkdir "%OUT%\sproto"
if not exist "%OBJ%" mkdir "%OBJ%"
rem pushd, not cd: without setlocal a cd would leave the caller's shell inside %OUT%.
rem The working directory is %OUT% so the import library / .exp land there and get deleted below.
pushd "%OUT%"
if errorlevel 1 (
    echo cannot enter %OUT%
    exit /b 1
)

cl /nologo /LD /O2 /W3 /DLUA_BUILD_AS_DLL /I"%LUA%\include" /Fo"%OBJ%\\" "%SRC%\sproto.c" "%SRC%\lsproto.c" /link /LIBPATH:"%LUA%\lib" lua54.lib /OUT:"%OUT%\sproto\core.dll"
if errorlevel 1 goto :fail

cl /nologo /LD /O2 /W3 /DLUA_BUILD_AS_DLL /I"%LUA%\include" /Fo"%OBJ%\\" "%SRC_LPEG%\lpcap.c" "%SRC_LPEG%\lpcode.c" "%SRC_LPEG%\lpcset.c" "%SRC_LPEG%\lpprint.c" "%SRC_LPEG%\lptree.c" "%SRC_LPEG%\lpvm.c" /link /LIBPATH:"%LUA%\lib" lua54.lib /EXPORT:luaopen_lpeg /OUT:"%OUT%\lpeg.dll"
if errorlevel 1 goto :fail
popd

git -C "%SRC_SPROTO%" rev-parse %SPROTO_COMMIT% > "%SRC%\COMMIT.txt"
if errorlevel 1 (
    echo built both dlls but could not resolve %SPROTO_COMMIT% in %SRC_SPROTO%
    exit /b 1
)

rd /s /q "%OBJ%"
del /q "%OUT%\*.lib" "%OUT%\*.exp" 2>nul

echo done: %OUT%\sproto\core.dll (from %SPROTO_COMMIT:~0,7%) and %OUT%\lpeg.dll
exit /b 0

:fail
popd
exit /b 1
