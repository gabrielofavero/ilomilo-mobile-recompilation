[CmdletBinding()]
param(
    [string]$DotNet,
    [string]$AndroidSdk = $env:ANDROID_HOME,
    [string]$Ndk = $env:ANDROID_NDK_HOME
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$DotNet) {
    $localDotNet = Join-Path $root 'out/toolchains/dotnet/dotnet.exe'
    $DotNet = if (Test-Path $localDotNet) { $localDotNet } else { 'dotnet' }
}
if (!$AndroidSdk) { $AndroidSdk = Join-Path $env:LOCALAPPDATA 'Android/Sdk' }
if (!$Ndk) { $Ndk = Join-Path $root 'out/toolchains/android-ndk-r30' }
$compiler = Join-Path $Ndk 'toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe'
if (!(Test-Path $compiler)) { throw "Set ANDROID_NDK_HOME to the Windows Android NDK. Missing $compiler" }
$cpp = Join-Path (Split-Path $compiler -Parent) 'clang++.exe'

$loaderVersion = '1.1.63'
$loaderArtifact = "openxr_loader_for_android-$loaderVersion.aar"
$cache = Join-Path $root 'out/deps/cache'
$work = Join-Path $root 'out/android-quest'
$native = Join-Path $work 'arm64-v8a'
New-Item -ItemType Directory -Force -Path $cache,$native | Out-Null
function Get-PinnedDependency([string]$Name, [string]$Source, [string]$Sha256) {
    $path = Join-Path $cache $Name
    if (!(Test-Path $path)) { Invoke-WebRequest $Source -OutFile $path }
    if ((Get-FileHash $path -Algorithm SHA256).Hash -ne $Sha256) {
        throw "$Name failed SHA-256 verification. Replace $path with the pinned download."
    }
    return $path
}

$loaderBase = 'https://repo.maven.apache.org/maven2/org/khronos/openxr/openxr_loader_for_android'
$loader = Get-PinnedDependency $loaderArtifact "$loaderBase/$loaderVersion/$loaderArtifact" `
    '622419D2F6741C3443A3BEB4779AF0764318EDD01830DE967F24C741EBCDED73'
$cgltf = Get-PinnedDependency 'cgltf-v1.15.h' 'https://raw.githubusercontent.com/jkuhlmann/cgltf/v1.15/cgltf.h' `
    'E378A21C084BF1F288BB799DE827BB26906EFB024255F1ECF1705EA13F11C6EC'
$basisArchive = Get-PinnedDependency 'basis-universal-v2_1_0r.tar.gz' `
    'https://codeload.github.com/BinomialLLC/basis_universal/tar.gz/refs/tags/v2_1_0r' `
    '0CD45AD268C0F048847F0BD3F2E22C160CA3AB8E9E11E49C354EBA80CFC169E3'

& tar.exe -xf $loader -C $work 'prefab/modules/headers/include/openxr' 'jni/arm64-v8a/libopenxr_loader.so' 'META-INF/LICENSE'
if ($LASTEXITCODE) { throw 'Could not unpack the OpenXR loader.' }
Copy-Item (Join-Path $work 'jni/arm64-v8a/libopenxr_loader.so') $native -Force
Copy-Item (Join-Path $work 'META-INF/LICENSE') (Join-Path $native 'OpenXR-LICENSE') -Force
Get-Content $cgltf -Tail 20 | Set-Content (Join-Path $native 'cgltf-LICENSE')

$basisFolder = 'basis_universal-2_1_0r'
$basis = Join-Path $work $basisFolder
& tar.exe -xf $basisArchive -C $work "$basisFolder/transcoder" "$basisFolder/zstd" "$basisFolder/LICENSE" "$basisFolder/NOTICE"
if ($LASTEXITCODE) { throw 'Could not unpack the Basis Universal transcoder.' }
Get-Content (Join-Path $basis 'LICENSE'), (Join-Path $basis 'NOTICE'), (Join-Path $basis 'zstd/LICENSE') |
    Set-Content (Join-Path $native 'Basis-LICENSE')

$project = Join-Path $root 'src/Port.AndroidPlayer'
$headers = Join-Path $work 'prefab/modules/headers/include'
$compileFlags = @('--target=aarch64-linux-android24', '-O2', '-fPIC', '-fvisibility=hidden', '-ffunction-sections', '-fdata-sections')
$objects = foreach ($source in @('openxr.c', 'quest_input.c', 'quest_models.c')) {
    $object = Join-Path $work ([IO.Path]::ChangeExtension($source, '.o'))
    & $compiler @compileFlags -std=c17 -Wall -Wextra -Werror "-I$headers" -isystem $cache `
        -c (Join-Path $project "Quest/$source") -o $object
    if ($LASTEXITCODE) { throw "Could not compile $source." }
    $object
}
$zstd = Join-Path $work 'zstddeclib.o'
& $compiler @compileFlags -c (Join-Path $basis 'zstd/zstddeclib.c') -o $zstd
if ($LASTEXITCODE) { throw 'Could not compile the Zstandard decoder.' }
$transcoder = Join-Path $work 'basisu_transcoder.o'
& $cpp @compileFlags -std=c++17 -c (Join-Path $basis 'transcoder/basisu_transcoder.cpp') -o $transcoder
if ($LASTEXITCODE) { throw 'Could not compile the Basis Universal transcoder.' }
$texture = Join-Path $work 'quest_model_texture.o'
& $cpp @compileFlags -std=c++17 -Wall -Wextra -Werror -isystem (Join-Path $basis 'transcoder') `
    -c (Join-Path $project 'Quest/quest_model_texture.cpp') -o $texture
if ($LASTEXITCODE) { throw 'Could not compile the Quest texture uploader.' }
& $cpp --target=aarch64-linux-android24 -shared -static-libstdc++ `
    '-Wl,--no-undefined' '-Wl,-z,max-page-size=16384' '-Wl,--gc-sections' "-L$native" `
    @objects $zstd $transcoder $texture -lopenxr_loader -lEGL -lGLESv3 -llog -lm `
    -o (Join-Path $native 'libIlomiloQuest.so')
if ($LASTEXITCODE) { throw 'Could not compile the Quest OpenXR backend.' }

$key = Join-Path $root 'out/smoke/android/debug.keystore'
Push-Location $root
try {
    & $DotNet build $project -c Release -r android-arm64 -p:IlomiloQuest=true -p:RestoreLockedMode=true `
        "-p:AndroidSdkDirectory=$AndroidSdk" "-p:_ApkDebugKeyStore=$key"
    if ($LASTEXITCODE) { throw 'The Quest APK build failed.' }
} finally {
    Pop-Location
}

$apk = Join-Path $project 'bin/quest/Release/net10.0-android36.0/android-arm64/org.ilomilo.mobile.quest-Signed.apk'
$tools = Join-Path $AndroidSdk 'build-tools/36.1.0'
& (Join-Path $tools 'apksigner.bat') verify --verbose $apk
if ($LASTEXITCODE) { throw 'The Quest APK did not pass signature verification.' }
& (Join-Path $tools 'zipalign.exe') -c -P 16 4 $apk
if ($LASTEXITCODE) { throw 'The Quest APK did not pass ZIP alignment verification.' }

$aapt = Join-Path $tools 'aapt2.exe'
$badging = & $aapt dump badging $apk
if ($LASTEXITCODE) { throw 'Could not read the Quest APK metadata.' }
$launchers = @($badging -match '^launchable-activity:')
if ($launchers.Count -ne 1 -or $launchers[0] -notmatch "name='org\.ilomilo\.mobile\.quest\.QuestActivity'") {
    throw 'The Quest APK must have one launcher entry for the immersive activity.'
}
if (!($badging -match "^\s*uses-feature-not-required: name='com\.oculus\.feature\.RENDER_MODEL'") -or
    !($badging -match "^uses-permission: name='com\.oculus\.permission\.RENDER_MODEL'")) {
    throw 'The Quest APK is missing the Horizon OS controller model feature or permission.'
}
$manifest = & $aapt dump xmltree --file AndroidManifest.xml $apk
if ($LASTEXITCODE -or !($manifest -match '"com\.oculus\.intent\.category\.VR"') -or
    !($manifest -match '"org\.khronos\.openxr\.intent\.category\.IMMERSIVE_HMD"')) {
    throw 'The Quest APK is missing an immersive launch category.'
}
Get-FileHash $apk -Algorithm SHA256
Write-Host "APK: $((Get-Item -LiteralPath $apk -ErrorAction Stop).FullName)"
