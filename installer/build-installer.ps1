$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
$version = '2.0.5'
$proj = Join-Path $root 'PropViewer\PropViewer.csproj'
$artifacts = Join-Path $PSScriptRoot 'artifacts'

Write-Host "Building PropViewer $version..."
& dotnet build -c Release $proj
if ($LASTEXITCODE -ne 0) { throw 'PropViewer build failed.' }

New-Item -ItemType Directory -Path $artifacts -Force | Out-Null

Write-Host 'Building NSIS setup...'
& makensis "/DVERSION=$version" (Join-Path $PSScriptRoot 'PropViewer-setup.nsi')
if ($LASTEXITCODE -ne 0) { throw 'NSIS build failed.' }

Write-Host 'Building portable zip...'
$src = Join-Path $root 'PropViewer\bin\Release\net48'
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('propviewer-portable-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
Get-ChildItem -Path $src -File | Where-Object {
    $_.Extension -ne '.pdb' -and $_.Name -ne 'app.ico' -and $_.Name -ne 'logo.png' -and
    $_.Name -ne 'System.Resources.Extensions.xml' -and $_.Name -ne 'settings.json' -and $_.Name -ne 'error.log'
} | Copy-Item -Destination $stage
Copy-Item -Path (Join-Path $src 'Shaders') -Destination $stage -Recurse
$zip = Join-Path $artifacts "PropViewer_${version}_x64-portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

Get-ChildItem $artifacts | Select-Object Name, Length
