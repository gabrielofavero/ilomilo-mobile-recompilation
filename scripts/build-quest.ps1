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

$loaderVersion = '1.1.53'
$loaderArtifact = "openxr_loader_for_android-$loaderVersion.aar"
$cache = Join-Path $root 'out/deps/cache'
$loader = Join-Path $cache $loaderArtifact
$work = Join-Path $root 'out/android-quest'
$native = Join-Path $work 'arm64-v8a'
New-Item -ItemType Directory -Force -Path $cache,$native | Out-Null
if (!(Test-Path $loader)) {
    $loaderBase = 'https://repo.maven.apache.org/maven2/org/khronos/openxr/openxr_loader_for_android'
    Invoke-WebRequest "$loaderBase/$loaderVersion/$loaderArtifact" -OutFile $loader
}
if ((Get-FileHash $loader -Algorithm SHA256).Hash -ne '8495A9CB5F792D53EFFBEE25825557227DEE2192F15455FBD2214037D0D3B97C') {
    throw "OpenXR loader failed SHA-256 verification. Replace $loader with the pinned Maven Central artifact."
}

& tar.exe -xf $loader -C $work 'prefab/modules/headers/include/openxr' 'jni/arm64-v8a/libopenxr_loader.so' 'META-INF/LICENSE'
if ($LASTEXITCODE) { throw 'Could not unpack the OpenXR loader.' }
Copy-Item (Join-Path $work 'jni/arm64-v8a/libopenxr_loader.so') $native -Force
Copy-Item (Join-Path $work 'META-INF/LICENSE') (Join-Path $native 'OpenXR-LICENSE') -Force

$project = Join-Path $root 'src/Port.AndroidPlayer'
$headers = Join-Path $work 'prefab/modules/headers/include'
& $compiler --target=aarch64-linux-android24 -std=c17 -Wall -Wextra -Werror -O2 -shared -fPIC -fvisibility=hidden `
    '-Wl,--no-undefined' '-Wl,-z,max-page-size=16384' "-I$headers" "-L$native" `
    (Join-Path $project 'Quest/openxr.c') (Join-Path $project 'Quest/quest_input.c') -lopenxr_loader -lEGL -lGLESv3 -llog -lm `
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

$apk = Join-Path $project 'bin/quest/Release/net10.0-android36.0/android-arm64/ilomilo-quest-poc.apk'
$tools = Join-Path $AndroidSdk 'build-tools/36.1.0'
& (Join-Path $tools 'apksigner.bat') verify --verbose $apk
if ($LASTEXITCODE) { throw 'The Quest APK did not pass signature verification.' }
& (Join-Path $tools 'zipalign.exe') -c -P 16 4 $apk
if ($LASTEXITCODE) { throw 'The Quest APK did not pass ZIP alignment verification.' }

$aapt = Join-Path $tools 'aapt2.exe'
$badging = & $aapt dump badging $apk
if ($LASTEXITCODE) { throw 'Could not read the Quest APK metadata.' }
$launchers = @($badging -match '^launchable-activity:')
if ($launchers.Count -ne 1 -or $launchers[0] -notmatch "name='org\.ilomilo\.recompilation\.quest\.QuestActivity'") {
    throw 'The Quest APK must have one launcher entry for the immersive activity.'
}
$manifest = & $aapt dump xmltree --file AndroidManifest.xml $apk
if ($LASTEXITCODE -or !($manifest -match '"com\.oculus\.intent\.category\.VR"') -or
    !($manifest -match '"org\.khronos\.openxr\.intent\.category\.IMMERSIVE_HMD"')) {
    throw 'The Quest APK is missing an immersive launch category.'
}
Get-FileHash $apk -Algorithm SHA256
