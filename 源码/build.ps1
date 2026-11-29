[CmdletBinding()]
param([string]$OutputPath)
$ErrorActionPreference = 'Stop'
if (-not $OutputPath) { $OutputPath = Join-Path (Split-Path $PSScriptRoot -Parent) '云教室回放下载器.exe' }
$release = Join-Path $PSScriptRoot 'release'
& dotnet publish (Join-Path $PSScriptRoot 'Downloader.csproj') -c Release -r win-x64 --self-contained false -o $release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$built = Join-Path $release '云教室回放下载器.exe'
if ([IO.Path]::GetFullPath($built) -ne [IO.Path]::GetFullPath($OutputPath)) { Copy-Item -LiteralPath $built -Destination $OutputPath -Force }
Get-Item -LiteralPath $OutputPath | Select-Object FullName, Length
