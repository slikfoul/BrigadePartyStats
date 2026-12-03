$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'bin\Release\net6.0\BrigadePartyStats.dll'
$manifestPath = Join-Path $PSScriptRoot 'packaging\manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($manifest.website_url)) {
    throw 'Set website_url in the package manifest before building the ZIP.'
}
$version = $manifest.version_number
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion -ne "$version.0") {
    throw 'DLL version does not match the package manifest.'
}

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$archivePath = Join-Path $dist "Slikfoul-$($manifest.name)-$version.zip"
$files = @($dll, $manifestPath, (Join-Path $PSScriptRoot 'README.md'), (Join-Path $PSScriptRoot 'packaging\icon.png'))
Compress-Archive -LiteralPath $files -DestinationPath $archivePath -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    if (Compare-Object ($files | Split-Path -Leaf) $archive.Entries.FullName) {
        throw 'Unexpected ZIP contents.'
    }
    $stream = $archive.GetEntry('BrigadePartyStats.dll').Open()
    try {
        if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $dll).Hash) {
            throw 'The DLL in the archive differs from the build.'
        }
    } finally { $stream.Dispose() }
} finally { $archive.Dispose() }

Get-Item -LiteralPath $archivePath | Select-Object FullName, Length
