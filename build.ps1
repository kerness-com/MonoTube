param([switch]$SelfContained, [switch]$ProbeBuild)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    . ./dependencies.ps1
    $output = if ($ProbeBuild) { 'out/probe' } else { 'out' }
    cargo test --locked --manifest-path core/Cargo.toml --release
    if ($LASTEXITCODE) { throw 'Rust tests failed' }
    cargo build --locked --manifest-path core/Cargo.toml --release
    if ($LASTEXITCODE) { throw 'Rust build failed' }
    $standalone = $SelfContained.IsPresent.ToString().ToLowerInvariant()
    dotnet publish app/MonoTube.csproj -c Release -r win-x64 --self-contained $standalone -o $output -p:RestoreLockedMode=true
    if ($LASTEXITCODE) { throw 'WPF publish failed' }
    & "./$output/yt-dlp/yt-dlp.exe" --ignore-config --no-plugin-dirs --version
    if ($LASTEXITCODE) { throw 'yt-dlp unavailable' }
    & "./$output/deno.exe" --version
    if ($LASTEXITCODE) { throw 'Deno unavailable' }
    $check = Start-Process "./$output/MonoTube.exe" -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode) { throw "Dependency test failed ($($check.ExitCode))" }
    Write-Host 'MonoTube: WPF, Rust ABI, libmpv and WebView2 OK'
} finally {
    Pop-Location
}
