param([string]$Tag = '')

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    [xml]$layout = Get-Content -LiteralPath Main.xaml -Raw -Encoding UTF8
    if ($layout.Window.Title -notmatch 'BangHe\s+(\d+\.\d+\.\d+)$') {
        throw 'Missing app version in Main.xaml'
    }
    $version = $Matches[1]
    if (!$layout.SelectSingleNode("//*[@Text='V $version']")) {
        throw 'The version label and window title do not match'
    }
    if (!$Tag) { $Tag = "v$version" }
    if ($Tag -cne "v$version") { throw "Expected tag v$version, got $Tag" }

    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\build.ps1
    if ($LASTEXITCODE -ne 0) { throw 'Windows build failed' }

    $folder = New-Item -ItemType Directory -Force -Path bin\dist
    $name = "BangHe-$Tag-win-x64.exe"
    $asset = Join-Path $folder.FullName $name
    Copy-Item -LiteralPath bin\BangHe.exe -Destination $asset
    $test = Start-Process -FilePath $asset -ArgumentList '--smoke' -WindowStyle Hidden -WorkingDirectory $folder.FullName -PassThru
    if (!$test.WaitForExit(60000)) {
        $test.Kill()
        throw 'Smoke test timed out'
    }
    if ($test.ExitCode -ne 0) { throw "Smoke test failed ($($test.ExitCode))" }

    $checksum = (Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash.ToLowerInvariant()
    "$checksum  $name" | Set-Content -LiteralPath (Join-Path $folder.FullName 'SHA256SUMS.txt') -Encoding ascii
    Write-Output "Smoke test passed for $name, SHA256 $checksum"
} finally {
    Pop-Location
}
