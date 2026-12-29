param(
    [Parameter(Mandatory, ParameterSetName='Portable')][string]$PreviousPortable,
    [Parameter(Mandatory, ParameterSetName='Installed')][string]$PreviousInstallation,
    [Parameter(Mandatory)][string]$PreviousFull,
    [Parameter(Mandatory)][string]$Updates
)
$ErrorActionPreference = 'Stop'
$updatesDir = (Resolve-Path -LiteralPath $Updates).Path
$target = @(Get-ChildItem -LiteralPath $updatesDir -Filter '*-full.*.nupkg.zip')
if ($target.Count -ne 1) { throw 'Use an isolated directory with exactly one target version' }
$expected = $target[0].Name -replace '^SingBoxGUI(?:\.Fdd)?-(.+)-full\..+$', '$1'
$testHost = Join-Path $PSScriptRoot 'GuiTests/bin/Debug/net11.0-windows'
foreach ($mode in 'full','delta') {
    $dir = Join-Path ([IO.Path]::GetTempPath()) "singbox upgrade $mode $([guid]::NewGuid())"
    if ($PreviousInstallation) {
        # Setup already caches its full nupkg. Start both cases without that cache
        # and seed the exact base below only for the delta case.
        $null = New-Item -ItemType Directory -Path $dir
        foreach ($entry in 'current', 'Update.exe', 'SingBoxGUI.exe') {
            Copy-Item -LiteralPath (Join-Path $PreviousInstallation $entry) -Destination $dir -Recurse
        }
    } else {
        [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $PreviousPortable).Path, $dir)
    }
    Write-Host "Testing $mode in $dir"
    $current = Join-Path $dir 'current'
    Copy-Item "$testHost/*" -Destination $current -Recurse
    if ($mode -eq 'delta') {
        $packages = New-Item -ItemType Directory -Force (Join-Path $dir 'packages')
        $base = [IO.Path]::GetFileName($PreviousFull) -replace '(?:\.[a-f0-9]{64}){1,2}\.nupkg\.zip$', '.nupkg'
        Copy-Item -LiteralPath $PreviousFull -Destination (Join-Path $packages $base)
    }
    Set-Content -LiteralPath (Join-Path $dir 'gui_config.json') -Value '{"auto_check_gui_update":false}' -NoNewline
    Set-Content -LiteralPath (Join-Path $dir 'config.json') -Value '{}' -NoNewline
    Set-Content -LiteralPath (Join-Path $dir 'sing-box.exe') -Value 'test sentinel' -NoNewline
    $exe = Join-Path $current 'main.exe'
    $app = $null
    try {
        & (Join-Path $current 'GuiTests.exe') --upgrade $updatesDir $mode
        if ($LASTEXITCODE) { throw "Update preparation failed with $LASTEXITCODE" }
        $timer = [Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 500
            $app = Get-Process -Name main -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Select-Object -First 1
            $ready = $app -and $app.MainWindowHandle -ne 0 -and $app.Responding -and $app.MainWindowTitle -eq 'sing-box Fluent Controller'
        } until ($ready -or $timer.Elapsed.TotalSeconds -gt 60)
        if (!$ready) { throw "Update did not restart a responsive GUI in $dir" }
        $manifest = [xml](Get-Content -Raw (Join-Path $current 'sq.version'))
        if ($manifest.package.metadata.version -ne $expected) { throw 'Installed version mismatch' }
        if ((Test-Path -LiteralPath (Join-Path $current 'main.dll')) -ne [bool]$PreviousInstallation) {
            throw 'Upgrade changed the deployment type'
        }
        if ((Get-Content -Raw (Join-Path $dir 'config.json')) -ne '{}' -or
            (Get-Content -Raw (Join-Path $dir 'sing-box.exe')) -ne 'test sentinel' -or
            !(Test-Path (Join-Path $dir 'gui_config.json'))) { throw 'User data changed during update' }
        Write-Host "PASS $mode update to $expected, GUI restart and data preservation"
    } finally {
        if ($app -and !$app.HasExited) {
            [void]$app.CloseMainWindow()
            if (!$app.WaitForExit(4000)) { $app.Kill() }
        }
        if ($app) { $app.Dispose() }
    }
}
