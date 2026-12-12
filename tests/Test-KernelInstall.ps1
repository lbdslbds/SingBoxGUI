$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
$helperSource = Get-Content -LiteralPath (Join-Path $repoRoot 'sing-box/Services/KernelArchiveInstaller.cs') -Raw
$testWrapper = @'
public static class KernelInstallTestAccess
{
    public static void Install(string archive, string destination) => KernelArchiveInstaller.Install(archive, destination);
}
'@
Add-Type -TypeDefinition ($helperSource + [Environment]::NewLine + $testWrapper)

$testRoot = Join-Path $repoRoot ('build/kernel-install-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null

function New-TestArchive([string] $Name, [System.Collections.IDictionary] $Entries) {
    $path = Join-Path $testRoot $Name
    $archive = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $Entries.GetEnumerator()) {
            $zipEntry = $archive.CreateEntry($entry.Key)
            $writer = [IO.StreamWriter]::new($zipEntry.Open())
            try { $writer.Write([string] $entry.Value) } finally { $writer.Dispose() }
        }
    } finally { $archive.Dispose() }
    return $path
}

function Assert-Content([string] $Path, [string] $Expected) {
    if ([IO.File]::ReadAllText($Path) -cne $Expected) { throw "Unexpected contents at $Path" }
}

function Assert-Rejected([string] $Archive, [string] $Destination) {
    $rejected = $false
    try { [SingBoxConfigGUI.Services.KernelInstallTestAccess]::Install($Archive, $Destination) }
    catch { $rejected = $true }
    if (-not $rejected) { throw "Invalid archive was accepted: $Archive" }
    Assert-Content $Destination 'original-core'
}

$destination = Join-Path $testRoot 'custom/kernel-renamed.exe'
[IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
[IO.File]::WriteAllText($destination, 'original-core')
Assert-Rejected (New-TestArchive 'missing.zip' @{ 'README.txt' = 'no executable' }) $destination
Assert-Rejected (New-TestArchive 'empty.zip' @{ 'release/sing-box.exe' = '' }) $destination
Assert-Rejected (New-TestArchive 'ambiguous.zip' @{ 'one/sing-box.exe' = 'first'; 'two/SING-BOX.EXE' = 'second' }) $destination

$validArchive = New-TestArchive 'valid.zip' @{ 'release/sing-box.exe' = 'updated-core'; '../../escape.txt' = 'must not extract' }
[SingBoxConfigGUI.Services.KernelInstallTestAccess]::Install($validArchive, $destination)
Assert-Content $destination 'updated-core'
if (Test-Path -LiteralPath (Join-Path $testRoot 'custom/sing-box.exe')) { throw 'Custom executable name was ignored.' }
if (Test-Path -LiteralPath (Join-Path $repoRoot 'build/escape.txt')) { throw 'Unrelated archive path was extracted.' }
if (Get-ChildItem -LiteralPath (Split-Path -Parent $destination) -Filter '*.tmp') { throw 'Temporary extraction file was left behind.' }

$freshDestination = Join-Path $testRoot 'new-install/sing-box.exe'
[SingBoxConfigGUI.Services.KernelInstallTestAccess]::Install($validArchive, $freshDestination)
Assert-Content $freshDestination 'updated-core'
Write-Host 'Kernel installer tests passed: invalid archives preserve existing core, custom paths, fresh installation, selective extraction.'
