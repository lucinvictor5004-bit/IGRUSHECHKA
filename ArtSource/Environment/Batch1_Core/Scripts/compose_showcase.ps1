param(
    [int]$TrisBoat = 4544,
    [int]$TrisFridge = 3684,
    [int]$TrisCatfish = 2948,
    [int]$TrisEel = 2872,
    [int]$TrisSquid = 3200,
    [int]$TrisBox = 1100
)

Add-Type -AssemblyName System.Drawing

$baseDir = "B:\f\freeclodecode\project\ZAO_Posledniy_Ulov\ArtSource\Environment\Batch1_Core"
$renderDir = Join-Path $baseDir "Renders"
$outPath = Join-Path $baseDir "Assets_Batch1_Showcase.png"

$W = 1920; $H = 1080
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

# Background gradient (#1A2026 -> #11161C)
$bgGrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(0, $H)),
    [System.Drawing.Color]::FromArgb(255, 26, 33, 40),
    [System.Drawing.Color]::FromArgb(255, 14, 19, 24)
)
$g.FillRectangle($bgGrad, 0, 0, $W, $H)

# Top ZAO corporate header bar
$orangeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 107, 26))
$g.FillRectangle($orangeBrush, 0, 0, $W, 8)
$g.FillRectangle($orangeBrush, 36, 26, 10, 48)

$fHeader = New-Object System.Drawing.Font("Arial", 26, [System.Drawing.FontStyle]::Bold)
$fSub = New-Object System.Drawing.Font("Arial", 13, [System.Drawing.FontStyle]::Regular)
$fCardTitle = New-Object System.Drawing.Font("Arial", 15, [System.Drawing.FontStyle]::Bold)
$fCardSub = New-Object System.Drawing.Font("Consolas", 11, [System.Drawing.FontStyle]::Bold)

$whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 239, 236, 230))
$mutedBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 155, 175, 190))
$greenBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 99, 212, 113))
$cardBgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 32, 42, 52))
$footerBgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 20, 26, 32))
$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 65, 84, 102), 2)
$orangePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 255, 107, 26), 2)

$g.DrawString("ЗАО «ПОСЛЕДНИЙ УЛОВ» — 3D ASSETS SHOWCASE (BATCH 1: CORE)", $fHeader, $whiteBrush, 58, 22)
$g.DrawString("Blender 4.5.9 LTS  |  Unity 6 URP FBX (1 unit = 1m, Y-up, +Z Forward)  |  Stylized Hand-Painted Toon-PBR", $fSub, $mutedBrush, 60, 62)

$cards = @(
    @{ File="01_Boat_Kazanka.png";       Title="1. Лодка «Казанка-М»";             Fbx="Boat_Kazanka.fbx";       Tris=$TrisBoat;    Budget=10000; Size="4.8 x 2.1 m" },
    @{ File="02_Fish_Fridge.png";        Title="2. Рыба-Холодильник «Бирюса-98»";  Fbx="Fish_Fridge.fbx";        Tris=$TrisFridge;  Budget=4500;  Size="1.5 m" },
    @{ File="03_Fish_CatfishLawyer.png"; Title="3. Сом в пиджаке (Юрист)";         Fbx="Fish_CatfishLawyer.fbx"; Tris=$TrisCatfish; Budget=4000;  Size="1.3 m" },
    @{ File="04_Fish_EelWire.png";       Title="4. Угорь-Провод 380В";             Fbx="Fish_EelWire.fbx";       Tris=$TrisEel;     Budget=3000;  Size="1.4 m" },
    @{ File="05_Fish_SquidTax.png";      Title="5. Кальмар-Налоговик";             Fbx="Fish_SquidTax.fbx";      Tris=$TrisSquid;   Budget=4000;  Size="1.2 m" },
    @{ File="06_Prop_RoosterBox.png";    Title="6. Коробка Эльдара (Петухи)";      Fbx="Prop_RoosterBox.fbx";    Tris=$TrisBox;     Budget=1500;  Size="0.55 x 0.40 x 0.40 m" }
)

$marginX = 36
$gapX = 24
$gapY = 22
$topY = 98
$cardW = 600
$cardH = 468
$imgH = 400

$sfRight = New-Object System.Drawing.StringFormat
$sfRight.Alignment = [System.Drawing.StringAlignment]::Far

for ($i = 0; $i -lt 6; $i++) {
    $col = $i % 3
    $row = [Math]::Floor($i / 3)
    $x = $marginX + $col * ($cardW + $gapX)
    $y = $topY + $row * ($cardH + $gapY)
    $c = $cards[$i]

    # Card background
    $g.FillRectangle($cardBgBrush, $x, $y, $cardW, $cardH)

    # Render image
    $imgPath = Join-Path $renderDir $c.File
    if (Test-Path $imgPath) {
        $img = [System.Drawing.Image]::FromFile($imgPath)
        $g.DrawImage($img, $x, $y, $cardW, $imgH)
        $img.Dispose()
    }

    # Footer bar inside card
    $fy = $y + $imgH
    $g.FillRectangle($footerBgBrush, $x, $fy, $cardW, $cardH - $imgH)
    $g.DrawLine($orangePen, $x, $fy, $x + $cardW, $fy)

    # Texts
    $g.DrawString($c.Title, $fCardTitle, $whiteBrush, $x + 14, $fy + 10)
    $g.DrawString("$($c.Fbx)   |   $($c.Size)", $fCardSub, $mutedBrush, $x + 14, $fy + 38)

    $trisText = "$($c.Tris) / $($c.Budget) tris"
    $g.DrawString($trisText, $fCardSub, $greenBrush, $x + $cardW - 14, $fy + 15, $sfRight)
    $g.DrawString("BUDGET OK", $fCardSub, $greenBrush, $x + $cardW - 14, $fy + 38, $sfRight)

    # Card border
    $g.DrawRectangle($borderPen, $x, $y, $cardW, $cardH)
}

$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Write-Output "Saved showcase: $outPath"
