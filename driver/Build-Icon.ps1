#requires -Version 5.1
# The Hub mark is a folded C enclosing one warm simulation cell.
# Render each shell size from geometry, including a heavier 16px variant.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
function Write-HubFace($graphics,[string]$color,[int[]]$points) {
    $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($color))
    try {
        $polygon=for($i=0;$i -lt $points.Length;$i+=2){[Drawing.Point]::new($points[$i],$points[$i+1])}
        $graphics.FillPolygon($brush,[Drawing.Point[]]$polygon)
    } finally {$brush.Dispose()}
}
function New-HubTile([int]$size) {
    $tile=[Drawing.Bitmap]::new($size*4,$size*4)
    $g=[Drawing.Graphics]::FromImage($tile)
    try {
        $g.ScaleTransform($tile.Width/100.0,$tile.Height/100.0)
        $g.SmoothingMode='AntiAlias'
        Write-HubFace $g '#137BF2' @(7,26,50,1,93,26,74,38,50,24,27,37,27,63,50,76,74,62,93,74,50,99,7,74)
        Write-HubFace $g '#45D9EE' @(7,26,50,1,93,26,74,38,50,24,27,38)
        Write-HubFace $g '#3263E9' @(7,74,27,62,50,76,74,62,93,74,50,99)
        if($size -le 20){ Write-HubFace $g '#FFB42C' @(38,42,53,33,68,42,68,58,53,67,38,58) }
        else { Write-HubFace $g '#FFB42C' @(39,42,53,34,67,42,67,58,53,66,39,58) }
        $small=[Drawing.Bitmap]::new($size,$size)
        $draw=[Drawing.Graphics]::FromImage($small)
        $stream=[IO.MemoryStream]::new()
        try {
            $draw.InterpolationMode='HighQualityBicubic'
            $draw.PixelOffsetMode='Half'
            $draw.DrawImage($tile,0,0,$size,$size)
            # Framework Icon.ToBitmap reads small 32-bit entries as DIBs.
            # Use bottom-up BGRA plus the DWORD-aligned AND mask at every size.
            $writer=[IO.BinaryWriter]::new($stream)
            try {
                $writer.Write([int]40);$writer.Write([int]$size);$writer.Write([int]($size*2))
                $writer.Write([uint16]1);$writer.Write([uint16]32)
                $writer.Write([byte[]]::new(24))
                $line=[byte[]]::new($size*4)
                $rect=[Drawing.Rectangle]::new(0,0,$size,$size)
                $bits=$small.LockBits($rect,'ReadOnly','Format32bppArgb')
                try {
                    for($y=$size-1;$y -ge 0;$y--) {
                        [Runtime.InteropServices.Marshal]::Copy([IntPtr]::Add($bits.Scan0,$bits.Stride*$y),$line,0,$line.Length)
                        $writer.Write($line)
                    }
                } finally {$small.UnlockBits($bits)}
                $writer.Write([byte[]]::new([int]([math]::Ceiling($size/32.0)*4*$size)))
                return ,$stream.ToArray()
            } finally {$writer.Dispose()}
        } finally {$draw.Dispose();$small.Dispose();$stream.Dispose()}
    } finally {$g.Dispose();$tile.Dispose()}
}
$sizes=16,20,24,32,40,48,64,96,128,256
$data=[IO.MemoryStream]::new()
$out=[IO.BinaryWriter]::new($data)
try {
    $out.Write([uint16]0);$out.Write([uint16]1);$out.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    $images=foreach($size in $sizes) {
        $bytes=New-HubTile $size
        $out.Write([byte]($size%256));$out.Write([byte]($size%256));$out.Write([uint16]0)
        $out.Write([uint16]1);$out.Write([uint16]32);$out.Write([int]$bytes.Length);$out.Write([int]$offset)
        $offset+=$bytes.Length
        ,$bytes
    }
    foreach($bytes in $images){$out.Write([byte[]]$bytes)}
    [IO.File]::WriteAllBytes((Join-Path (Split-Path -Parent $PSScriptRoot) 'assets\hub.ico'),$data.ToArray())
} finally {$out.Dispose();$data.Dispose()}
