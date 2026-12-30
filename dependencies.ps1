$tools = Join-Path $PSScriptRoot '.tools'
New-Item -ItemType Directory -Force $tools | Out-Null

function Get-VerifiedAsset($name, $url, $hash) {
    $file = Join-Path $tools $name
    if (!(Test-Path $file) -or (Get-FileHash $file).Hash -ne $hash) {
        curl.exe -fLsS --retry 2 --proto '=https' $url -o $file
        if ($LASTEXITCODE -or (Get-FileHash $file).Hash -ne $hash) {
            throw "Download or SHA256 check failed: $name"
        }
    }
}

function Expand-Asset($name, $folder, $check) {
    $dest = Join-Path $tools $folder
    if (!(Test-Path (Join-Path $dest $check))) {
        New-Item -ItemType Directory -Force $dest | Out-Null
        tar.exe -xf (Join-Path $tools $name) -C $dest
        if ($LASTEXITCODE) { throw "Extraction failed: $name" }
    }
}

Get-VerifiedAsset 'yt-dlp_win.zip' 'https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp_win.zip' '838224680e56894d2873fad6441c29a6f52641d96f7ecfd03dd3c799be53a9d7'
Expand-Asset yt-dlp_win.zip yt-dlp-2026.12.12 yt-dlp.exe
Get-VerifiedAsset 'deno.zip' 'https://github.com/denoland/deno/releases/download/v2.9.10/deno-x86_64-pc-windows-msvc.zip' 'a450f28de01bcad49005eb4a1963883e871c19a0a1f642292882e5d079f3482d'
Get-VerifiedAsset 'mpv.7z' 'https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261210/mpv-dev-x86_64-20261210-git-afd386480c.7z' '9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5'
Expand-Asset deno.zip deno deno.exe
Get-VerifiedAsset '7zr.exe' 'https://github.com/ip7z/7zip/releases/download/26.04/7zr.exe' '256FECA8E274E5DA655E2A284FABAFD9F554365EB164862089DACD4E8276D282'
if (!(Test-Path "$tools/mpv/libmpv-2.dll")) {
    & "$tools/7zr.exe" x -y "$tools/mpv.7z" "-o$tools/mpv"
    if ($LASTEXITCODE) { throw 'Cannot extract libmpv' }
}

# Rust ships its own MSVC-compatible linker. Supply import libraries locally
# on machines with only the base Visual Studio Build Tools installed.
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (!(Test-Path $vswhere) -or !(& $vswhere -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath) -or !(Test-Path "${env:ProgramFiles(x86)}\Windows Kits\10\Lib\*\um\x64\kernel32.lib")) {
    $crtHash = 'b42af543b1261f0fce5b88fb9fe876c1e3d7579cf768f37cbd676aa571942a07'
    Get-VerifiedAsset 'store.vsix' "https://download.visualstudio.microsoft.com/download/pr/aad09a18-fd5d-45d3-91e5-9fc87e932d9f/$crtHash/Microsoft.VC.14.52.CRT.x64.Store.base.vsix" $crtHash
    Get-VerifiedAsset 'sdk.zip' 'https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.cpp.x64/10.0.28000.3231/microsoft.windows.sdk.cpp.x64.10.0.28000.3231.nupkg' '283F33573D4A2208247400DEC0A62B287D7F35777B4CD039AC09500FFC12B020'
    Expand-Asset sdk.zip sdk c/um/x64/kernel32.lib
    Expand-Asset store.vsix crt 'Contents/VC/Tools/MSVC/*/lib/x64/msvcrt.lib'
    $crt = (Get-Item "$tools/crt/Contents/VC/Tools/MSVC/*/lib/x64/msvcrt.lib").DirectoryName
    $env:LIB = "$crt;$tools\sdk\c\um\x64;$tools\sdk\c\ucrt\x64"
    $env:CARGO_TARGET_X86_64_PC_WINDOWS_MSVC_LINKER = "$(rustc --print sysroot)\lib\rustlib\x86_64-pc-windows-msvc\bin\rust-lld.exe"
}
