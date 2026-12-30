# Zips a package's source folder (Source\IntuiMetra\Packages\<name>) into "<name> <version>.impkg" beside it.
#   powershell -File make-package.ps1 Invoices
# Raise the version in its manifest.json first: a site doesn't install the same version over itself.
param([Parameter(Mandatory)][string]$Name)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$packages = Join-Path $PSScriptRoot '..\Packages' | Resolve-Path | Select-Object -ExpandProperty Path
$source = Join-Path $packages $Name
$manifest = Get-Content (Join-Path $source 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$target = Join-Path $packages "$Name $($manifest.version).impkg"
$file = [IO.File]::Create($target)
$zip = New-Object IO.Compression.ZipArchive($file, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($path in @('manifest.json') + @($manifest.items | ForEach-Object { $_.file })) {
        # Line feeds only: the flat view form knows its own SQL by the exact text.
        $text = [IO.File]::ReadAllText((Join-Path $source $path)).Replace("`r`n", "`n")
        $entry = $zip.CreateEntry($path)
        $entry.LastWriteTime = [DateTimeOffset]$manifest.created   # the same files always make the same package
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($text)
        $stream = $entry.Open()
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Dispose()
    }
} finally { $zip.Dispose(); $file.Dispose() }
Write-Output $target
