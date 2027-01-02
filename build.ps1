param([switch]$SelfContained, [switch]$ProbeBuild)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    . ./dependencies.ps1
    $output = ".tools/publish-$([guid]::NewGuid().ToString('N'))"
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
    $install = Join-Path $env:LOCALAPPDATA 'Programs/MonoTube'
    $exe = Join-Path $install 'MonoTube.exe'
    foreach ($process in @(Get-Process -Name MonoTube -ErrorAction SilentlyContinue)) {
        if ($process.HasExited) { continue }
        [void]$process.CloseMainWindow()
        if (!$process.WaitForExit(20000)) { throw 'MonoTube did not close safely' }
    }
    New-Item -ItemType Directory -Force -Path $install | Out-Null
    Copy-Item -Path "$output/*" -Destination $install -Recurse -Force
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'MonoTube.lnk'
    if (!(Test-Path -LiteralPath $shortcut)) {
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
        $link.TargetPath = $exe
        $link.WorkingDirectory = $install
        $link.Save()
    }
    Remove-Item -LiteralPath (Resolve-Path -LiteralPath $output).Path -Recurse -Force
    Write-Host "Installed $exe"
    Write-Host 'MonoTube: WPF, Rust ABI, libmpv and WebView2 OK'
} finally {
    Pop-Location
}
