param(
    [string]$Artifacts = (Join-Path $PSScriptRoot '../artifacts/v4'),
    [string]$Version = ([xml](Get-Content -Raw (Join-Path $PSScriptRoot '../sing-box/main.csproj'))).Project.PropertyGroup.Version
)
$ErrorActionPreference = 'Stop'
$scratch = Join-Path ([IO.Path]::GetTempPath()) "singbox-packages-$([guid]::NewGuid())"
$standardHash = $null
foreach ($bundled in @($false, $true)) {
    $suffix = if ($bundled) { '-with-assets' } else { '' }
    $name = "SingBoxGUI-$Version-win-x64$suffix"
    $zip = Get-Item -LiteralPath (Join-Path $Artifacts "$name.zip")
    $dir = Join-Path $scratch $name
    [IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, $dir)
    foreach ($file in 'main.exe','Update.exe','current/main.exe','current/sq.version','current/Microsoft.UI.Xaml.dll','current/icon.ico','current/send_ctrl_c.exe') {
        if ((Get-Item -LiteralPath (Join-Path $dir $file)).Length -eq 0) { throw "$name contains an empty $file" }
    }
    if (!(Test-Path -LiteralPath (Join-Path $dir '.portable'))) { throw 'Missing portable marker' }
    if (Get-ChildItem -LiteralPath $dir -Force -Recurse -File | Where-Object { $_.Name -match '\.(json|j2|session|db)$' }) {
        throw "$name includes private configuration or state"
    }
    foreach ($file in 'sing-box.exe','libcronet.dll') {
        $path = Join-Path $dir $file
        if ((Test-Path -LiteralPath $path -PathType Leaf) -ne $bundled) { throw "$name has incorrect contents for $file" }
        if ($bundled -and (Get-Item -LiteralPath $path).Length -eq 0) { throw "$name contains an empty $file" }
    }
    $exe = Join-Path $dir 'current/main.exe'
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($exe))
    try {
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "$name has no DOS header" }
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw "$name has no x64 PE executable" }
    } finally { $reader.Dispose() }
    $exeHash = (Get-FileHash -LiteralPath $exe).Hash
    if ($bundled -and $exeHash -ne $standardHash) { throw 'The packages contain different GUI executables' }
    $standardHash = $exeHash
    $app = $null
    # Launch the same portable entry point a user runs. Only inspect/close this test's child.
    Start-Process -FilePath (Join-Path $dir 'main.exe') -WorkingDirectory $dir -WindowStyle Hidden
    try {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 400
            $app = Get-Process -Name main -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Select-Object -First 1
            $ready = $app -and $app.MainWindowHandle -ne 0 -and $app.MainWindowTitle -eq 'sing-box Fluent Controller' -and $app.Responding
        } until ($ready -or $timer.Elapsed.TotalSeconds -ge 45)
        if ((Get-ChildItem -LiteralPath $dir -Recurse -Filter 'crash_*.log') -or !$ready) {
            throw "Startup failed for $name in $dir (title '$($app.MainWindowTitle)')"
        }
        Write-Host "Verified $name | $($zip.Length) bytes | x64 | $($app.MainWindowTitle)"
    } finally {
        if ($app -and !$app.HasExited) {
            [void]$app.CloseMainWindow()
            if (!$app.WaitForExit(4000)) { $app.Kill() }
        }
        if ($app) { $app.Dispose() }
    }
}
