# Packs PNG renders into one .ico (PNG-compressed entries, read by Windows Vista and later).
# Usage: powershell -File pack-ico.ps1 -Pngs s-16.png,s-32.png,... -Out supagpo.ico
param(
    [Parameter(Mandatory = $true)][string[]]$Pngs,
    [Parameter(Mandatory = $true)][string]$Out
)

Add-Type -AssemblyName System.Drawing
$images = foreach ($path in $Pngs) {
    $full = (Resolve-Path $path).Path
    $bitmap = New-Object System.Drawing.Bitmap $full
    $size = $bitmap.Width
    if ($bitmap.Height -ne $size -or $size -gt 256) { throw "$path is $($bitmap.Width)x$($bitmap.Height); expected a square up to 256" }
    $bitmap.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = [System.IO.File]::ReadAllBytes($full) }
}
$images = $images | Sort-Object Size

$stream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $stream
$writer.Write([uint16]0)               # reserved
$writer.Write([uint16]1)               # type: icon
$writer.Write([uint16]$images.Count)

$offset = 6 + 16 * $images.Count
foreach ($image in $images) {
    $dimension = if ($image.Size -eq 256) { 0 } else { $image.Size }   # 0 means 256
    $writer.Write([byte]$dimension)    # width
    $writer.Write([byte]$dimension)    # height
    $writer.Write([byte]0)             # palette colours
    $writer.Write([byte]0)             # reserved
    $writer.Write([uint16]1)           # planes
    $writer.Write([uint16]32)          # bits per pixel
    $writer.Write([uint32]$image.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $image.Bytes.Length
}
foreach ($image in $images) { $writer.Write($image.Bytes) }

$writer.Flush()
[System.IO.File]::WriteAllBytes($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out), $stream.ToArray())
$writer.Dispose()
"Wrote $Out with sizes $(($images | ForEach-Object Size) -join ', ')"
