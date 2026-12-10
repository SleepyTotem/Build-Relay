$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$destination = Join-Path $PWD 'LarpCity'
if (Test-Path -LiteralPath $destination) { throw "Existing LarpCity runtime is incomplete. Restore the LarpCity Windows AMD FULL package there before updating." }
$headers = @{ 'User-Agent' = 'BuildRelay'; Accept = 'application/vnd.github+json' }
$release = Invoke-RestMethod 'https://api.github.com/repos/larpcity/larp/releases/latest' -Headers $headers
$asset = $release.assets | Where-Object { $_.name -match '^larp-.*-windows-amd-FULL\.zip$' } | Select-Object -First 1
if (!$asset -or $asset.digest -notmatch '^sha256:[a-f0-9]{64}$') { throw 'Could not find a checksummed Windows AMD runtime release.' }
$stage = Join-Path $PWD ('.larp-install-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $archive = Join-Path $stage 'package.zip'
    Write-Output ("Downloading {0} ({1:N1} MB)" -f $asset.name, ($asset.size / 1MB))
    $client = New-Object Net.WebClient
    try { $client.Headers['User-Agent']='BuildRelay'; $client.DownloadFile($asset.browser_download_url,$archive) } finally { $client.Dispose() }
    if (('sha256:' + (Get-FileHash -LiteralPath $archive).Hash) -ne $asset.digest) { throw 'AMD runtime package checksum mismatch.' }
    Write-Output 'Extracting verified Windows AMD runtime and launchers'
    $package = Join-Path $stage 'Larp'
    Expand-Archive -LiteralPath $archive -DestinationPath $stage
    foreach ($file in 'configure.cmd','bin\launch.ps1','series-x.cmd','series-s.cmd','bin\larp.exe','bin\fsr','bin\shader-replace','bin\D3D12','bin\dlss') {
        if (!(Test-Path -LiteralPath (Join-Path $package $file))) { throw "AMD package missing $file" }
    }
    $game = Join-Path $PWD 'game'
    if (Test-Path -LiteralPath (Join-Path $game 'game_scarlett_master.exe')) {
        Set-Content -LiteralPath (Join-Path $package 'game-dir.txt') -Encoding utf8 -Value $game
    }
    $legacy = Join-Path $PWD 'Larp-AMD'
    if (!(Test-Path -LiteralPath $legacy)) { $legacy = Join-Path $PWD 'Larp' }
    foreach ($name in 'data','game-dir.txt','bindings.ini','options.ini','controls.ini','settings.ini') {
        $previous = Join-Path $legacy $name
        if (Test-Path -LiteralPath $previous) {
            Copy-Item -LiteralPath $previous -Destination (Join-Path $package $name) -Recurse -Force
        }
    }
    [IO.Directory]::Move($package,$destination)
} finally {
    $absolute=[IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($absolute) -eq $PWD.Path -and [IO.Path]::GetFileName($absolute) -match '^\.larp-install-[a-f0-9]{32}$') { Remove-Item -LiteralPath $absolute -Recurse -Force }
}
