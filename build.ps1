param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    . ./dependencies.ps1
    cargo build --locked --manifest-path core/Cargo.toml --release
    if ($LASTEXITCODE) { throw 'Rust build failed' }
    $standalone = $SelfContained.IsPresent.ToString().ToLowerInvariant()
    dotnet publish app/MonoTube.csproj -c Release -r win-x64 --self-contained $standalone -o out -p:RestoreLockedMode=true
    if ($LASTEXITCODE) { throw 'WPF publish failed' }
    & ./out/yt-dlp.exe --ignore-config --version
    if ($LASTEXITCODE) { throw 'yt-dlp unavailable' }
    & ./out/deno.exe --version
    if ($LASTEXITCODE) { throw 'Deno unavailable' }
    $check = Start-Process ./out/MonoTube.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode) { throw "Dependency test failed ($($check.ExitCode))" }
    Write-Host 'MonoTube: WPF, Rust ABI, libmpv and WebView2 OK'
} finally {
    Pop-Location
}
