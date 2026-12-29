param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$InstallDir
)
# This integration test installs the application on the disposable Windows runner.
$ErrorActionPreference = 'Stop'
$setup = Get-Item -LiteralPath $Installer
$dir = [IO.Path]::GetFullPath($InstallDir)
$log = "$dir-setup.log"
$install = Start-Process -FilePath $setup.FullName -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    '--silent', '--verbose', '--log', ('"{0}"' -f $log), '--installto', ('"{0}"' -f $dir)
)
if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log }
if ($install.ExitCode -ne 0) { throw "Setup failed with exit code $($install.ExitCode)" }

$current = Join-Path $dir 'current'
foreach ($file in 'SingBoxGUI.exe','Update.exe','current/main.exe','current/main.dll','current/main.deps.json',
    'current/main.runtimeconfig.json','current/Microsoft.UI.Xaml.dll','current/send_ctrl_c.exe') {
    if (!(Get-Item -LiteralPath (Join-Path $dir $file)).Length) { throw "Empty file $file" }
}
$metadata = ([xml](Get-Content -Raw -LiteralPath (Join-Path $current 'sq.version'))).package.metadata
if ($metadata.id -cne 'SingBoxGUI.Fdd' -or $metadata.runtimeDependencies -cnotmatch '^net11(?:\.0){0,2}-x64-runtime$') {
    throw "Wrong package ID or installer prerequisites: $($metadata.id) / $($metadata.runtimeDependencies)"
}
$runtime = (Get-Content -Raw -LiteralPath (Join-Path $current 'main.runtimeconfig.json') | ConvertFrom-Json).runtimeOptions
if ($runtime.framework.name -ne 'Microsoft.NETCore.App' -or $runtime.framework.version -ne '11.0.0') {
    throw 'Unexpected framework in main.runtimeconfig.json'
}
$allowed = @('main.deps.json','main.runtimeconfig.json') | ForEach-Object { Join-Path $current $_ }
foreach ($file in Get-ChildItem -LiteralPath $current -File -Force -Recurse) {
    if ($file.Name -in 'coreclr.dll','clrjit.dll','hostfxr.dll','hostpolicy.dll','System.Private.CoreLib.dll','sing-box.exe','libcronet.dll' -or
        ($file.Extension -in '.json','.jsonc','.j2','.session','.db' -and $file.FullName -notin $allowed)) {
        throw "Unexpected file in installed app: $($file.Name)"
    }
}

$exe = Join-Path $current 'main.exe'
$app = $null
Start-Process -FilePath (Join-Path $dir 'SingBoxGUI.exe') -WorkingDirectory $dir -WindowStyle Hidden
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 400
        $app = Get-Process -Name main -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Select-Object -First 1
        $ready = $app -and $app.MainWindowTitle -eq 'sing-box Fluent Controller' -and $app.Responding
    } until ($ready -or $timer.Elapsed.TotalSeconds -ge 45)
    if (!$ready -or (Get-ChildItem -LiteralPath $dir -Recurse -Filter 'crash_*.log')) {
        throw 'The installed GUI failed to start'
    }
    $clr = ($app.Modules | Where-Object ModuleName -eq 'coreclr.dll').FileName
    if (!$clr -or $clr -notmatch '\\shared\\Microsoft\.NETCore\.App\\11\.0\.\d+\\coreclr\.dll$') {
        throw "Expected the shared .NET 11 runtime, got '$clr'"
    }
    if (!(Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'SingBoxGUI/Data'))) {
        throw 'The installed app did not create its separate data directory'
    }
    Write-Host "PASS $($setup.Name) | $($setup.Length) bytes | $($metadata.runtimeDependencies) | $clr"
} finally {
    if ($app -and !$app.HasExited) {
        [void]$app.CloseMainWindow()
        if (!$app.WaitForExit(4000)) { $app.Kill() }
    }
    if ($app) { $app.Dispose() }
}
