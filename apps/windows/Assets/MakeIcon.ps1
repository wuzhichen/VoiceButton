# Run with PowerShell 7 on Windows. Keep the historical shared ICO untouched.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$design=Join-Path $PSScriptRoot '../../../shared/design'
$art=(Get-Content -Raw -Encoding UTF8 (Join-Path $design 'tokens.json') | ConvertFrom-Json).icon
[xml]$svg=Get-Content -Raw -Encoding UTF8 (Join-Path $design $art.asset)
if($svg.svg.path[0].d -ne 'M64 18V30' -or $svg.svg.path[1].d -ne 'M44 49v6m10-13v20m10-28v36m10-28v20m10-13v6'){throw 'Review updated SVG paths'}
function New-RoundedPath($rect) {
    $p=[Drawing.Drawing2D.GraphicsPath]::new()
    $x=[int]$rect.x; $y=[int]$rect.y; $d=2*[int]$rect.rx
    $r=$x+[int]$rect.width-$d; $b=$y+[int]$rect.height-$d
    $p.AddArc($x,$y,$d,$d,180,90); $p.AddArc($r,$y,$d,$d,270,90)
    $p.AddArc($r,$b,$d,$d,0,90); $p.AddArc($x,$b,$d,$d,90,90)
    $p.CloseFigure(); return $p
}
$tile=New-RoundedPath $svg.svg.rect[0]
$mouse=New-RoundedPath $svg.svg.rect[1]
$bg=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($art.background))
$ink=[Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml($art.ink),7)
$wave=[Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml($art.wave),6.5)
$wave.StartCap=$wave.EndCap=[Drawing.Drawing2D.LineCap]::Round
$sizes=16,20,24,32,40,48,64,96,128,256
$images=@()
foreach($n in $sizes){
    $big=[Drawing.Bitmap]::new($n*4,$n*4)
    $g=[Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($n*4/$art.canvas,$n*4/$art.canvas)
    $g.FillPath($bg,$tile); $ink.Width=7; $g.DrawPath($ink,$mouse)
    $ink.Width=6; $g.DrawLine($ink,64,18,64,30)
    for($i=0;$i -lt 5;$i++){
        $x=$art.barCenters[$i]; $h=$art.halfHeights[$i]
        $g.DrawLine($wave,$x,(52-$h),$x,(52+$h))
    }
    $g.Dispose()
    $small=[Drawing.Bitmap]::new($n,$n)
    $g=[Drawing.Graphics]::FromImage($small)
    $g.InterpolationMode='HighQualityBicubic'; $g.PixelOffsetMode='HighQuality'
    $g.DrawImage($big,0,0,$n,$n); $g.Dispose()
    $stream=[IO.MemoryStream]::new()
    $small.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $images+=,($stream.ToArray())
    $stream.Dispose(); $small.Dispose(); $big.Dispose()
}
foreach($obj in $tile,$mouse,$ink,$bg,$wave){$obj.Dispose()}
$writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'VoiceButton.ico')))
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Length)
    $offset=6+16*$sizes.Length
    for($i=0;$i -lt $sizes.Length;$i++){
        $s=[byte]($sizes[$i]%256)
        $writer.Write([byte[]]@($s,$s,0,0)); $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([int]$images[$i].Length); $writer.Write([int]$offset)
        $offset+=$images[$i].Length
    }
    foreach($image in $images){$writer.Write([byte[]]$image)}
} finally {$writer.Dispose()}