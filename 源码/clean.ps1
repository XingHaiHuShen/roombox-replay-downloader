[CmdletBinding(SupportsShouldProcess = $true)]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName Microsoft.VisualBasic.Core
$sourceRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
foreach ($cacheName in @('bin', 'obj', 'release')) {
    $cacheTarget = Join-Path $sourceRoot $cacheName
    if (-not (Test-Path -LiteralPath $cacheTarget)) { continue }
    $resolvedCache = (Resolve-Path -LiteralPath $cacheTarget).Path
    if ([IO.Path]::GetDirectoryName($resolvedCache) -ne $sourceRoot) {
        throw "Cleanup target escaped the source directory: $resolvedCache"
    }
    if ((Get-Item -LiteralPath $resolvedCache -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Cleanup target is a reparse point: $resolvedCache"
    }
    if ($PSCmdlet.ShouldProcess($resolvedCache, 'Permanently delete generated build cache; recycle remaining contents if deletion fails')) {
        try {
            Remove-Item -LiteralPath $resolvedCache -Recurse -Force -ErrorAction Stop
        }
        catch {
            if (-not (Test-Path -LiteralPath $resolvedCache)) { continue }
            Write-Warning "永久删除失败，尝试将剩余构建缓存移入回收站：$resolvedCache"
            try {
                [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory(
                    $resolvedCache,
                    [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
                    [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin,
                    [Microsoft.VisualBasic.FileIO.UICancelOption]::ThrowException)
            }
            catch {
                throw "永久删除和移入回收站均失败，剩余内容保留于 ${resolvedCache}：$($_.Exception.Message)"
            }
        }
    }
}
