# Dot-source this file: . ./dev.ps1
$script:IlomiloPortRoot = $PSScriptRoot

function inspect-game {
    [CmdletBinding()]
    param([string]$XapPath = (Join-Path $script:IlomiloPortRoot 'game/ilomilo v1.2.0.0.xap'))
    & python (Join-Path $script:IlomiloPortRoot 'tools/inspect_game.py') --xap $XapPath
    if ($LASTEXITCODE -ne 0) { throw 'Game inspection failed; see the diagnostic above.' }
}

function prepare-game {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('desktopgl', 'ios', 'android-x64', 'android-arm64')][string]$Platform,
        [string]$XapPath = (Join-Path $script:IlomiloPortRoot 'game/ilomilo v1.2.0.0.xap'),
        [switch]$Fresh
    )
    $prepareArguments = @('--platform', $Platform.ToLowerInvariant(), '--xap', $XapPath)
    if ($Fresh) { $prepareArguments += '--fresh' }
    & python (Join-Path $script:IlomiloPortRoot 'tools/prepare_game.py') @prepareArguments
    if ($LASTEXITCODE -ne 0) { throw 'Game preparation failed; see the diagnostic above.' }
}

function build-ios {
    [CmdletBinding()]
    param(
        [string]$DotNet,
        [switch]$NoRestore,
        [switch]$SkipXcodeVersionCheck
    )

    if (!$IsMacOS) { throw 'The iOS device build requires macOS and Xcode.' }
    $root = $script:IlomiloPortRoot
    if (!$DotNet) {
        $localDotNet = Join-Path $root 'out/tooling/dotnet/dotnet'
        $DotNet = if (Test-Path -LiteralPath $localDotNet) { $localDotNet } else { 'dotnet' }
    }
    $DotNet = (Get-Command $DotNet -CommandType Application -ErrorAction Stop).Source

    $developerDir = $env:DEVELOPER_DIR
    $cliHome = $env:DOTNET_CLI_HOME
    Push-Location -LiteralPath $root
    try {
        & df -h . ([IO.Path]::GetTempPath())
        if ($LASTEXITCODE -ne 0) { throw 'Could not check free space for the iOS build.' }
        if (!$developerDir -and (Test-Path '/Applications/Xcode.app/Contents/Developer')) {
            $env:DEVELOPER_DIR = '/Applications/Xcode.app/Contents/Developer'
        }
        if (!$cliHome) { $env:DOTNET_CLI_HOME = Join-Path $root 'out/dotnet-home' }

        $buildArguments = @('build', 'src/Port.IosGame', '-c', 'Release', '-r', 'ios-arm64',
            '-p:RestoreLockedMode=true', '-p:EnableCodeSigning=false', '-p:BuildIpa=true')
        if ($NoRestore) { $buildArguments += '--no-restore' }
        if ($SkipXcodeVersionCheck) { $buildArguments += '-p:ValidateXcodeVersion=false' }
        & $DotNet @buildArguments
        if ($LASTEXITCODE -ne 0) { throw 'The iOS IPA build failed.' }
    } finally {
        $env:DEVELOPER_DIR = $developerDir
        $env:DOTNET_CLI_HOME = $cliHome
        Pop-Location
    }
}

function Show-IlomiloBuildFreeSpace {
    $paths = @($script:IlomiloPortRoot, [IO.Path]::GetTempPath())
    if ($IsWindows) {
        foreach ($path in $paths) {
            $drive = (Get-Item -LiteralPath $path -ErrorAction Stop).PSDrive
            Write-Host ('{0} - {1:N2} GiB free' -f $path, ($drive.Free / 1GB))
        }
    } else {
        & df -h @paths
        if ($LASTEXITCODE -ne 0) { throw 'Could not check free space for the build.' }
    }
}

function build-android {
    [CmdletBinding()]
    param(
        [ValidateSet('android-arm64', 'android-x64')][string]$Rid = 'android-arm64',
        [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
        [string]$DotNet,
        [string]$AndroidSdk = $env:ANDROID_HOME,
        [switch]$NoRestore
    )

    $root = $script:IlomiloPortRoot
    if (!$DotNet) {
        $localDotNet = if ($IsWindows) {
            Join-Path $root 'out/toolchains/dotnet/dotnet.exe'
        } else {
            Join-Path $root 'out/tooling/dotnet/dotnet'
        }
        $DotNet = if (Test-Path -LiteralPath $localDotNet) { $localDotNet } else { 'dotnet' }
    }
    $DotNet = (Get-Command $DotNet -CommandType Application -ErrorAction Stop).Source
    if (!$AndroidSdk -and $IsWindows) { $AndroidSdk = Join-Path $env:LOCALAPPDATA 'Android/Sdk' }

    Show-IlomiloBuildFreeSpace
    $key = Join-Path $root 'out/smoke/android/debug.keystore'
    Push-Location -LiteralPath $root
    try {
        $buildArguments = @('build', 'src/Port.AndroidPlayer', '-c', $Configuration, '-r', $Rid.ToLowerInvariant(),
            '-p:RestoreLockedMode=true', "-p:_ApkDebugKeyStore=$key")
        if ($AndroidSdk) { $buildArguments += "-p:AndroidSdkDirectory=$AndroidSdk" }
        if ($NoRestore) { $buildArguments += '--no-restore' }
        & $DotNet @buildArguments
        if ($LASTEXITCODE -ne 0) { throw 'The Android APK build failed.' }
        $apk = Join-Path $root "src/Port.AndroidPlayer/bin/$Configuration/net10.0-android36.0/$Rid/org.ilomilo.recompilation-Signed.apk"
        Write-Host "APK: $((Get-Item -LiteralPath $apk -ErrorAction Stop).FullName)"
    } finally {
        Pop-Location
    }
}

function build-android-x64 {
    [CmdletBinding()]
    param(
        [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
        [string]$DotNet,
        [string]$AndroidSdk,
        [switch]$NoRestore
    )

    build-android -Rid android-x64 @PSBoundParameters
}

function build-quest {
    [CmdletBinding()]
    param(
        [string]$DotNet,
        [string]$AndroidSdk,
        [string]$Ndk
    )

    if (!$IsWindows) { throw 'The Quest build script requires Windows and the Windows Android NDK.' }
    Show-IlomiloBuildFreeSpace
    & (Join-Path $script:IlomiloPortRoot 'scripts/build-quest.ps1') @PSBoundParameters
}
