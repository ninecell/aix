#requires -Version 5.1
# aix installer for Windows.
#
# Steps, in order:
#   1. read install.toml (next to this script, or next to -Source)
#   2. get the aix package and check its SHA512 (Secure Hash Algorithm, 512 bits)
#   3. unpack it into a temporary folder and run "aix version" from there
#   4. if aix cannot start because .NET is missing or too old: get the .NET
#      installer, run it (needs administrator rights), run "aix version" again.
#      With -Sdk the SDK (Software Development Kit) installer is taken here: it contains the runtime
#   5. copy aix into the install folder and put that folder on the user PATH
#   6. with -Sdk: check the .NET SDK that aix build needs the same way, install it
#      unless step 4 did already
# The aix that is already on the machine is not touched until the new one starts.
# An existing install folder is replaced only when it holds nothing but aix's own
# files. aix is often run from a working folder that also holds the business files
# (apps, conf, manifest.toml); such a folder is left alone and nothing in it is deleted.
# The .NET installer always installs into C:\Program Files\dotnet. When DOTNET_ROOT points to
# another folder, aix looks for .NET only there, so the script stops before installing .NET
# for aix and says so. It does not stop for the SDK that aix build needs: that is found
# through the dotnet command on the PATH.
#
# How to run (default Windows refuses to run scripts unless the policy flag is given):
#   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Sdk
#   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Help
#
# This file is ASCII only on purpose. Windows PowerShell 5.1 reads a file without
# BOM with the system code page, and a Chinese comment can swallow the next line.
param(
    [string]$Source,
    [string]$InstallDir,
    [switch]$Sdk,
    [switch]$Help
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # the progress bar slows downloads down a lot
# The messages of this script are English. This line makes Windows PowerShell report its own
# errors in English too; without it they follow the language of Windows.
[CultureInfo]::CurrentUICulture = 'en-US'
# with -Sdk: step 4 installs the SDK package already when aix cannot start, and sets this
$SdkInstalled = $false
# the old folder that could not be deleted when the install folder was replaced in this run (it was
# reported already); set by Replace-AixFiles
$KeptOldFolder = ''

function Say([string]$Message) { Write-Host "aix install: $Message" }

function Fail([string]$Message) {
    [Console]::Error.WriteLine("aix install: $Message")
    exit 1
}

function Show-Usage {
    Write-Host @'
aix installer for Windows

  install.ps1 [-Source <folder or http address>] [-InstallDir <folder>] [-Sdk]

  -Source      where install.toml and the packages are (default: the folder of this script)
  -InstallDir  where to put aix (default: the folder of the aix already on the PATH,
               else %LOCALAPPDATA%\aix)
  -Sdk         also install the .NET SDK that aix build needs

An existing -InstallDir is replaced only when it holds nothing but aix's own files.
'@
}

function Get-Platform {
    # ARM64 on an ARM machine, also when this PowerShell itself runs as x64
    $architecture = $env:PROCESSOR_ARCHITEW6432
    if (-not $architecture) { $architecture = $env:PROCESSOR_ARCHITECTURE }
    switch ($architecture) {
        'AMD64' { return 'win-x64' }
        'ARM64' { return 'win-arm64' }
    }
    Fail "unsupported CPU architecture: $architecture"
}

function Get-DefaultInstallDir {
    # an aix that is already on the PATH is replaced where it is
    $existing = Get-Command aix -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandType -eq 'Application' } | Select-Object -First 1
    if ($existing) { return (Split-Path -Parent $existing.Path) }
    return (Join-Path $env:LOCALAPPDATA 'aix')
}

function Read-Manifest([string]$Path) {
    # install.toml travels with the packages. Only lines in the form  key = "value"
    # are read; its header says so.
    $manifest = @{}
    $lineNumber = 0
    foreach ($line in Get-Content -LiteralPath $Path -Encoding UTF8) {
        $lineNumber++
        if ($line -match '^\s*(#.*)?$') { continue }
        if ($line -notmatch '^\s*([A-Za-z0-9_.-]+)\s*=\s*"([^"]*)"\s*(#.*)?$') {
            Fail "install.toml line $lineNumber is not in the form  key = ""value"": $line"
        }
        # a key that is written twice would silently hide one of the two values
        if ($manifest.ContainsKey($Matches[1])) { Fail "install.toml has the key '$($Matches[1])' more than once" }
        $manifest[$Matches[1]] = $Matches[2]
    }
    return $manifest
}

function Get-ManifestValue([hashtable]$Manifest, [string]$Key) {
    $value = $Manifest[$Key]
    if (-not $value) { Fail "install.toml has no value for '$Key'" }
    return $value
}

function Get-FromSource([string]$RelativePath, [string]$Destination) {
    # $Source is a folder (a network share like \\server\share works too) or an http(s) address
    if ($script:Source -match '^https?://') {
        $url = "$($script:Source)/$RelativePath"
        Say "downloading $url"
        try { Invoke-WebRequest -Uri $url -OutFile $Destination -UseBasicParsing }
        catch { Fail "download failed: $url ($($_.Exception.Message))" }
        return
    }
    $path = Join-Path $script:Source ($RelativePath -replace '/', '\')
    if (-not (Test-Path -LiteralPath $path)) { Fail "not found: $path" }
    Say "copying $path"
    Copy-Item -LiteralPath $path -Destination $Destination
}

function Assert-Hash([string]$Path, [string]$Expected) {
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA512).Hash
    if ($actual -ne $Expected) {
        Fail "$([IO.Path]::GetFileName($Path)): SHA512 mismatch. install.toml says $Expected, the file has $actual"
    }
}

function Invoke-Program([string]$FilePath, [string[]]$Arguments, [string]$Directory, [string]$OutPrefix) {
    # Runs a console program and returns its exit code. What it prints goes to
    # "$OutPrefix.out.txt" and "$OutPrefix.err.txt", to be shown only on failure.
    $start = @{
        FilePath = $FilePath; ArgumentList = $Arguments; WorkingDirectory = $Directory
        NoNewWindow = $true; Wait = $true; PassThru = $true
        RedirectStandardOutput = "$OutPrefix.out.txt"; RedirectStandardError = "$OutPrefix.err.txt"
    }
    return (Start-Process @start).ExitCode
}

function Show-Output([string]$OutPrefix) {
    foreach ($suffix in 'out', 'err') {
        $path = "$OutPrefix.$suffix.txt"
        if (Test-Path -LiteralPath $path) {
            Get-Content -LiteralPath $path | ForEach-Object { [Console]::Error.WriteLine("  $_") }
        }
    }
}

function Test-LauncherFailure([int]$ExitCode) {
    # aix itself only exits with 0, 1 or 2. 0x800080xx comes from the small launcher
    # built into aix.exe, which runs before any aix code: no usable .NET was found.
    return ('{0:X8}' -f $ExitCode).StartsWith('800080')
}

function Format-ExitCode([int]$Code) {
    # a negative code is a Windows error code; its hex form is the one to search for
    if ($Code -lt 0) { return "$Code (0x$('{0:X8}' -f $Code))" }
    return "$Code"
}

function Get-InstalledDotnet {
    # the dotnet.exe that the official .NET installer manages
    $programFiles = if ($env:PROCESSOR_ARCHITEW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
    return (Join-Path $programFiles 'dotnet\dotnet.exe')
}

function Get-DotnetOnPath {
    # the dotnet command as it is on the PATH right now: that is the one aix build uses
    return (Get-Command dotnet -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandType -eq 'Application' } | Select-Object -First 1).Path
}

function Get-DotnetRootSetting {
    # The DOTNET_ROOT variable that aix follows, if any: DOTNET_ROOT_<arch> comes first and
    # DOTNET_ROOT only when that is not set, which is the order aix looks in. Besides this
    # process, the values saved for the user and for the machine are read too: a terminal that
    # is opened later gets those. A value whose path does not exist is skipped: aix takes the
    # variable as not set then (measured here with this aix).
    $suffix = $script:platform -replace '^win-', ''
    foreach ($name in "DOTNET_ROOT_$($suffix.ToUpper())", 'DOTNET_ROOT') {
        foreach ($scope in 'Process', 'User', 'Machine') {
            $value = [Environment]::GetEnvironmentVariable($name, $scope)
            if ($value -and (Test-Path -LiteralPath $value)) { return @{ Name = $name; Value = $value } }
        }
    }
    return $null
}

function Get-LongPath([string]$Path) {
    # the full path without a trailing backslash; one in the short form (ADMINI~1) comes back in the
    # long form. A path that .NET refuses to take apart is returned as it is, without the backslash
    try { return ([IO.Path]::GetFullPath($Path).TrimEnd('\')) }
    catch { return $Path.TrimEnd('\') }
}

function Assert-DotnetRootAllowsInstall([string]$InstalledDir) {
    # When DOTNET_ROOT_<arch> (or DOTNET_ROOT) is set, aix looks for .NET only in that folder
    # and not in $InstalledDir, so installing there could not make aix start.
    $setting = Get-DotnetRootSetting
    if (-not $setting) { return }
    # Both paths are brought into their long form first: a path in the short form (C:\PROGRA~1\dotnet)
    # is the same folder as C:\Program Files\dotnet, and .NET reads the variable the long way round.
    $folder = Get-LongPath $setting.Value
    if ($folder -ine (Get-LongPath $InstalledDir)) {
        Fail "$($setting.Name) is set to '$($setting.Value)', so aix looks for .NET only in that folder. The .NET installer installs into $InstalledDir, which would not help. Unset $($setting.Name), or point it to $InstalledDir, then run this script again"
    }
}

function Install-DotnetPackage([hashtable]$Manifest, [string]$Platform, [string]$Kind, [switch]$ForAix) {
    # $Kind is "runtime" or "sdk". The installer is the official one: it always installs
    # into the system (C:\Program Files\dotnet), so it needs administrator rights.
    # With -ForAix the package is taken to make aix start, so DOTNET_ROOT is checked here.
    # The SDK step does not pass it: aix build uses the dotnet command on the PATH.
    $installedDir = Split-Path -Parent (Get-InstalledDotnet)
    if ($ForAix) { Assert-DotnetRootAllowsInstall $installedDir }
    $file = Get-ManifestValue $Manifest "dotnet.$Kind.$Platform.file"
    $installer = Join-Path $script:WorkDir ([IO.Path]::GetFileName($file))
    Get-FromSource $file $installer
    Assert-Hash $installer (Get-ManifestValue $Manifest "dotnet.$Kind.$Platform.sha512")
    $word = if ($Kind -eq 'sdk') { 'SDK' } else { $Kind }
    Say "installing .NET $word (approve the administrator prompt, or cancel it to stop)"
    $start = @{
        FilePath = $installer; ArgumentList = '/install', '/quiet', '/norestart'
        Verb = 'RunAs'; Wait = $true; PassThru = $true
    }
    try { $process = Start-Process @start }
    catch { Fail "the .NET installer could not be started: $($_.Exception.Message)" }
    if ($process.ExitCode -eq 3010) { Say "Windows has to be restarted before .NET is fully installed" }
    elseif ($process.ExitCode -ne 0) { Fail "the .NET installer returned exit code $($process.ExitCode)" }
}

function Test-DotnetSdk([string]$Dotnet, [string]$Version, [string]$OutPrefix) {
    # Asks this dotnet.exe whether it can build with SDK version $Version: "dotnet --version"
    # is run next to a global.json that names $Version, so dotnet decides by itself and no
    # version numbers are compared here.
    if (-not $Dotnet -or -not (Test-Path -LiteralPath $Dotnet)) { return $false }
    $probeDir = Join-Path $script:WorkDir 'sdk'
    New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
    $json = '{"sdk":{"version":"' + $Version + '","rollForward":"latestFeature","allowPrerelease":false}}'
    Set-Content -LiteralPath (Join-Path $probeDir 'global.json') -Value $json -Encoding ASCII
    return ((Invoke-Program $Dotnet @('--version') $probeDir $OutPrefix) -eq 0)
}

function Get-FirstLine([string]$Path) {
    return (Get-Content -LiteralPath $Path -TotalCount 1).Trim()
}

function Install-SdkIfNeeded([hashtable]$Manifest, [string]$Platform) {
    $version = Get-ManifestValue $Manifest "dotnet.sdk.$Platform.version"
    $pathOut = Join-Path $script:WorkDir 'dotnet-path'
    $installedOut = Join-Path $script:WorkDir 'dotnet-installed'
    $installed = Get-InstalledDotnet
    $installedDir = Split-Path -Parent $installed
    # The dotnet command on the PATH is asked first and asked again after installing:
    # that is the one aix build uses. The freshly installed one is only asked when
    # the one on the PATH cannot build.
    $dotnet = Get-DotnetOnPath
    $usable = Test-DotnetSdk $dotnet $version $pathOut
    if (-not $usable -and -not $script:SdkInstalled) {
        Install-DotnetPackage $Manifest $Platform 'sdk'
        $dotnet = Get-DotnetOnPath
        $usable = Test-DotnetSdk $dotnet $version $pathOut
    }
    if ($usable) {
        Say "the .NET SDK $(Get-FirstLine "$pathOut.out.txt") is available"
    }
    elseif (-not (Test-DotnetSdk $installed $version $installedOut)) {
        Show-Output $installedOut
        Fail "the .NET SDK is still not usable after installing it"
    }
    elseif ($dotnet) {
        Show-Output $pathOut
        Fail "the .NET SDK was installed into $installedDir, but the dotnet command on the PATH is $dotnet and it cannot build aix. Put $installedDir before it on the PATH"
    }
    else {
        Say "the .NET SDK $(Get-FirstLine "$installedOut.out.txt") is installed in $installedDir. If the dotnet command is not found in a new terminal window, add that folder to the PATH"
    }
}

function Find-AppDir([string]$Root) {
    $found = @(Get-ChildItem -LiteralPath $Root -Recurse -File -Filter 'aix.exe')
    if ($found.Count -ne 1) { Fail "the aix package must contain exactly one aix.exe, found $($found.Count)" }
    return $found[0].DirectoryName
}

function Assert-AixNotRunning([string]$Dir) {
    $exe = Join-Path $Dir 'aix.exe'
    if (-not (Test-Path -LiteralPath $exe)) { return }
    # A program that is running cannot be opened for writing. A read-only file cannot
    # either, but that is "access denied" and does not mean the program is running.
    try {
        $handle = [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None')
        $handle.Close()
    } catch [IO.IOException] {
        Fail "aix is running from $Dir. Stop it and run this script again"
    } catch {
        # cannot tell: nothing happens here, the old version is put back if the copy fails
    }
}

function Copy-AixFiles([string]$FromDir, [string]$ToDir) {
    # copies the contents of $FromDir into $ToDir, which exists already
    New-Item -ItemType Directory -Force -Path $ToDir | Out-Null
    Get-ChildItem -LiteralPath $FromDir -Force | Copy-Item -Destination $ToDir -Recurse
}

function Install-AixIntoEmptyFolder([string]$FromDir, [string]$ToDir) {
    try { Copy-AixFiles $FromDir $ToDir }
    catch {
        # a half copied folder would be left behind
        Get-ChildItem -LiteralPath $ToDir -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
        throw "copying aix failed: $($_.Exception.Message)"
    }
}

function Assert-FolderHoldsOnlyAixFiles([string]$FromDir, [string]$ToDir) {
    # Only a folder that holds nothing but aix's own files is replaced. Every entry needs an entry
    # of the same name in the package that is a folder on both sides or on neither: with a folder
    # called aix.exe in it (a working folder of someone), names alone would pass. A half copied
    # folder left by an interrupted run holds nothing else either, so running the script again repairs it.
    $extra = @(Get-ChildItem -LiteralPath $ToDir -Force | Where-Object {
        $counterpart = Join-Path $FromDir $_.Name
        -not (Test-Path -LiteralPath $counterpart) -or ($_.PSIsContainer -ne (Test-Path -LiteralPath $counterpart -PathType Container))
    })
    if ($extra.Count -gt 0) {
        # at most five names are shown, so that a folder with very many other files does not fill the screen
        $shown = ($extra | Select-Object -First 5 | ForEach-Object { $_.Name }) -join ', '
        if ($extra.Count -gt 5) { $shown += " and $($extra.Count - 5) more" }
        Fail "$ToDir holds files that are not in the new aix package ($shown), so it may be a folder you work in and it is left as it is. If these are your own files, move them or pass another -InstallDir. If they are left over from an older aix, delete them and run this script again"
    }
}

function Replace-AixFiles([string]$FromDir, [string]$ToDir) {
    Assert-AixNotRunning $ToDir
    # move the old version aside first: if copying fails, it is put back untouched
    $oldDir = "$ToDir.old-$PID"
    # a folder of that name left behind by an interrupted earlier run would block the move
    if (Test-Path -LiteralPath $oldDir) { Remove-Item -LiteralPath $oldDir -Recurse -Force -ErrorAction SilentlyContinue }
    try { Rename-Item -LiteralPath $ToDir -NewName (Split-Path -Leaf $oldDir) -ErrorAction Stop }
    catch { Fail "cannot rename $ToDir (a file in it may be in use, or you have no permission to rename it): $($_.Exception.Message)" }
    try { Copy-AixFiles $FromDir $ToDir }
    catch {
        $why = $_.Exception.Message
        # the half copied new version goes first, so that the old one can take its place again
        if (Test-Path -LiteralPath $ToDir) { Remove-Item -LiteralPath $ToDir -Recurse -Force -ErrorAction SilentlyContinue }
        try { Rename-Item -LiteralPath $oldDir -NewName (Split-Path -Leaf $ToDir) -ErrorAction Stop }
        catch {
            Fail "copying aix failed ($why), and the old version could not be put back. It is kept in $oldDir, move it back to $ToDir by hand"
        }
        throw "copying aix failed, the old version is back in place: $why"
    }
    Remove-Item -LiteralPath $oldDir -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $oldDir) {
        Say "some files in $oldDir could not be deleted; remove that folder later"
        $script:KeptOldFolder = $oldDir
    }
}

function Report-LeftoverOldFolders([string]$Dir) {
    # When the install folder is replaced, the old one is first renamed to "<install folder>.old-<number>"
    # and deleted once the new one is in place. One that is still there (an earlier run was interrupted,
    # or the delete failed then) is most likely an old version that is not needed any more. All that is
    # known is the name, so it is only reported, and the one of this run was reported already.
    try {
        $prefix = (Split-Path -Leaf $Dir) + '.old-'
        $leftovers = @(Get-ChildItem -LiteralPath (Split-Path -Parent $Dir) -Directory -Force |
            Where-Object { $_.Name.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -and $_.Name.Substring($prefix.Length) -match '^\d+$' })
        foreach ($leftover in $leftovers) {
            if ($leftover.FullName -ine $script:KeptOldFolder) {
                Say "$($leftover.FullName) looks like an old copy of the aix install folder left behind by an earlier run; if you did not put it there yourself, it can be deleted"
            }
        }
    } catch {
        # aix is installed and on the PATH by now; this is only a hint and must not fail the script
        Say "old copies of the install folder next to $Dir could not be checked ($($_.Exception.Message))"
    }
}

function Install-AixFiles([string]$FromDir, [string]$ToDir) {
    New-Item -ItemType Directory -Force -Path $ToDir | Out-Null
    if (@(Get-ChildItem -LiteralPath $ToDir -Force).Count -eq 0) {
        Install-AixIntoEmptyFolder $FromDir $ToDir
        return
    }
    Assert-FolderHoldsOnlyAixFiles $FromDir $ToDir
    Replace-AixFiles $FromDir $ToDir
}

function Add-InstallDirToPath([string]$Dir) {
    $already = $env:PATH -split ';' | Where-Object { $_.TrimEnd('\') -ieq $Dir.TrimEnd('\') }
    if ($already) { Say "$Dir is already on the PATH"; return }
    # Read the user PATH as written (with its %VARIABLES%) and write it back in the
    # same form. [Environment]::SetEnvironmentVariable would rewrite the other entries.
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment', $true)
    try {
        $old = ''
        $kind = [Microsoft.Win32.RegistryValueKind]::ExpandString
        if ($key.GetValueNames() -contains 'Path') {
            $old = $key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
            $kind = $key.GetValueKind('Path')
        }
        $new = $Dir
        if ($old) { $new = "$Dir;$old" }
        $key.SetValue('Path', $new, $kind)
    } finally { $key.Close() }
    $env:PATH = "$Dir;$env:PATH"
    Update-ExplorerEnvironment
    Say "added $Dir to the user PATH. Open a new terminal window, then run: aix version"
}

function Update-ExplorerEnvironment {
    # Tells Explorer to read the environment again, so that windows opened from now on
    # get the new PATH. Windows opened earlier keep the old one. When this is not allowed
    # (a restricted PowerShell), aix is still installed and the PATH is still written,
    # so it is only reported.
    try {
        if (-not ('AixInstall.Native' -as [type])) {
            Add-Type -Namespace AixInstall -Name Native -MemberDefinition @'
[DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
'@
        }
        $result = [IntPtr]::Zero
        [void][AixInstall.Native]::SendMessageTimeout([IntPtr]0xFFFF, 0x1A, [IntPtr]::Zero, 'Environment', 2, 5000, [ref]$result)
    } catch {
        Say "Windows could not be told about the new PATH ($($_.Exception.Message)). New windows may not see it before you sign out and in again"
    }
}

if ($Help) { Show-Usage; exit 0 }
$platform = Get-Platform
if (-not $Source) { $Source = $PSScriptRoot }
if (-not $Source) { Fail "the folder of this script is unknown; pass -Source" }
$Source = $Source.TrimEnd('\', '/')
if (-not $InstallDir) { $InstallDir = Get-DefaultInstallDir }
$InstallDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallDir).TrimEnd('\')
if (-not $InstallDir -or $InstallDir -match '^[A-Za-z]:$') { Fail "-InstallDir cannot be a drive root" }

$WorkDir = Join-Path ([IO.Path]::GetTempPath()) ('aix-install-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
    $manifestFile = Join-Path $WorkDir 'install.toml'
    if ($Source -notmatch '^https?://') { $manifestFile = Join-Path $Source 'install.toml' }
    if (-not (Test-Path -LiteralPath $manifestFile)) { Get-FromSource 'install.toml' $manifestFile }
    $manifest = Read-Manifest $manifestFile

    $aixFile = Get-ManifestValue $manifest "aix.$platform.file"
    if ($aixFile -notlike '*.zip') { Fail "unsupported package type on Windows: $aixFile (expected .zip)" }
    $package = Join-Path $WorkDir ([IO.Path]::GetFileName($aixFile))
    Get-FromSource $aixFile $package
    Assert-Hash $package (Get-ManifestValue $manifest "aix.$platform.sha512")
    $newDir = Join-Path $WorkDir 'new'
    try { Expand-Archive -LiteralPath $package -DestinationPath $newDir -Force }
    catch { Fail "cannot unpack $([IO.Path]::GetFileName($package)): $($_.Exception.Message)" }
    $appDir = Find-AppDir $newDir

    # aix also looks at the current directory, so run it from an empty one
    $runDir = Join-Path $WorkDir 'run'
    New-Item -ItemType Directory -Force -Path $runDir | Out-Null
    $aix = Join-Path $appDir 'aix.exe'
    $aixOut = Join-Path $WorkDir 'aix'
    $code = Invoke-Program $aix @('version') $runDir $aixOut
    if (Test-LauncherFailure $code) {
        Show-Output $aixOut
        # With -Sdk the SDK package is taken right away: it contains the runtime, so
        # taking the runtime package first would be a second install of the same thing.
        if ($Sdk) { Install-DotnetPackage $manifest $platform 'sdk' -ForAix; $script:SdkInstalled = $true }
        else { Install-DotnetPackage $manifest $platform 'runtime' -ForAix }
        $code = Invoke-Program $aix @('version') $runDir $aixOut
        if ($code -ne 0) {
            Show-Output $aixOut
            Fail "aix still cannot start after installing .NET (exit code $(Format-ExitCode $code))"
        }
    } elseif ($code -ne 0) {
        Show-Output $aixOut
        Fail "aix itself failed with exit code $(Format-ExitCode $code). This is not a .NET problem"
    }

    Install-AixFiles $appDir $InstallDir
    Add-InstallDirToPath $InstallDir
    # the version is the one line that is just a version (with a digit in it), in case aix prints a banner first
    $aixVersion = Get-Content -LiteralPath "$($aixOut).out.txt" |
        Where-Object { $_.Trim() -match '^[0-9A-Za-z.+-]*[0-9][0-9A-Za-z.+-]*$' } | Select-Object -First 1
    if ($aixVersion) { Say "aix $($aixVersion.Trim()) is installed in $InstallDir" }
    else { Say "aix is installed in $InstallDir" }
    Report-LeftoverOldFolders $InstallDir

    if ($Sdk) { Install-SdkIfNeeded $manifest $platform }
} catch {
    [Console]::Error.WriteLine("aix install: $($_.Exception.Message)")
    exit 1
} finally {
    if (Test-Path -LiteralPath $WorkDir) { Remove-Item -LiteralPath $WorkDir -Recurse -Force -ErrorAction SilentlyContinue }
}
