[CmdletBinding()]
param([Parameter(ValueFromRemainingArguments=$true)][string[]]$TestArguments)
$ErrorActionPreference = 'Stop'
& dotnet build (Join-Path $PSScriptRoot 'Downloader.Tests.csproj') -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
& (Join-Path $PSScriptRoot 'bin\Release\net10.0-windows\win-x64\Downloader.Tests.exe') @TestArguments
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }