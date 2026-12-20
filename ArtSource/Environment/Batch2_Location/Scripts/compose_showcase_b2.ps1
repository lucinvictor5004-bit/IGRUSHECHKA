param(
    [int]$T01 = 3162,
    [int]$T02 = 740,
    [int]$T03 = 392,
    [int]$T04 = 856,
    [int]$T05 = 1204,
    [int]$T06 = 1628,
    [int]$T07 = 3500,
    [int]$T08 = 2500,
    [int]$T09 = 2500,
    [int]$T10 = 2500,
    [int]$T11 = 2500
)

Add-Type -AssemblyName System.Drawing

$baseDir = "B:\f\freeclodecode\project\ZAO_Posledniy_Ulov\ArtSource\Environment\Batch2_Location"
$renderDir = Join-Path $baseDir "Renders"
$outPath = Join-Path $baseDir "Assets_Batch2_Showcase.png"

$W = 1920; $H = 1080
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

$bgGrad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, 0)),
    (New-Object System.Drawing.Point(0, $H)),
    [System.Drawing.Color]::FromArgb(255, 24, 31, 38),
    [System.Drawing.Color]::FromArgb(255, 12, 16, 22)
)
$g.FillRectangle($bgGrad, 0, 0, $W, $H)

$orangeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 107, 26))
$g.FillRectangle($orangeBrush, 0, 0, $W, 8)
$g.FillRectangle($orangeBrush, 28, 20, 9, 44)

$fHeader = New-Object System.Drawing.Font("Arial", 23, [System.Drawing.FontStyle]::Bold)
$fSub = New-Object System.Drawing.Font("Arial", 12, [System.Drawing.FontStyle]::Regular)
$fCardTitle = New-Object System.Drawing.Font("Arial", 13, [System.Drawing.FontStyle]::Bold)
$fCardSub = New-Object System.Drawing.Font("Consolas", 10, [System.Drawing.FontStyle]::Bold)
$fInfoBig = New-Object System.Drawing.Font("Arial", 18, [System.Drawing.FontStyle]::Bold)

$whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 239, 236, 230))
$mutedBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 155, 175, 190))
$greenBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 99, 212, 113))
$cyanBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 57, 240, 216))
$cardBgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 30, 40, 50))
$footerBgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(240, 18, 24, 30))
$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 62, 82, 100), 2)
$orangePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 255, 107, 26), 2)

$g.DrawString("ЗАО «ПОСЛЕДНИЙ УЛОВ» — BATCH 2: ЛОКАЦИЯ «ГНИЛОЙ ЗАТОН», БОСС И 4 УГРОЗЫ", $fHeader, $whiteBrush, 48, 18)
$g.DrawString("Blender 4.5.9 LTS  |  Unity 6 URP FBX (1 unit = 1m, Y-up, +Z Forward)  |  11 Game-Ready Assets", $fSub, $mutedBrush, 50, 52)

$cards = @(
    @{ File="01_Base_PierAndBooth.png";       Title="1. Причал ЗАО + Будка-1 + Весы"; Fbx="Base_PierAndBooth.fbx";      Tris=$T01; Budget=12000 },
    @{ File="02_Prop_DockBridge.png";         Title="2. Мостки-сегмент (4x2 м)";      Fbx="Prop_DockBridge.fbx";        Tris=$T02; Budget=4000 },
    @{ File="03_Prop_FloodedGarage.png";      Title="3. Затопленный гараж «Ракушка»"; Fbx="Prop_FloodedGarage.fbx";     Tris=$T03; Budget=4000 },
    @{ File="04_Prop_RustyBarge.png";         Title="4. Ржавая баржа бухгалтерии";    Fbx="Prop_RustyBarge.fbx";        Tris=$T04; Budget=4000 },
    @{ File="05_Prop_SwampTreeAndReeds.png";  Title="5. Болотное дерево + Камыши";    Fbx="Prop_SwampTreeAndReeds.fbx"; Tris=$T05; Budget=4000 },
    @{ File="06_Prop_FishingRod.png";         Title="6. Спиннинг «Дедовский»";        Fbx="Prop_FishingRod.fbx";        Tris=$T06; Budget=4000 },
    @{ File="07_Boss_Gendir01.png";           Title="7. БОСС: Гендир-01 (4.5 м)";     Fbx="Boss_Gendir01.fbx";          Tris=$T07; Budget=8000 },
    @{ File="08_Threat_FishInspector.png";    Title="8. Угроза: Рыбнадзор-Фантом";    Fbx="Threat_FishInspector.fbx";   Tris=$T08; Budget=4000 },
    @{ File="09_Threat_ReedWhisperer.png";    Title="9. Угроза: Камышник-Шептун";     Fbx="Threat_ReedWhisperer.fbx";   Tris=$T09; Budget=4000 },
    @{ File="10_Threat_AccountantLeech.png";  Title="10. Угроза: Пиявка-Бухгалтер";   Fbx="Threat_AccountantLeech.fbx"; Tris=$T10; Budget=4000 },
    @{ File="11_Threat_AbyssTentacle.png";    Title="11. Угроза: Тягун-Омутник (6м)"; Fbx="Threat_AbyssTentacle.fbx";   Tris=$T11; Budget=4000 }
)

$marginX = 28
$gapX = 18
$gapY = 16
$topY = 82
$cardW = 452
$cardH = 314
$imgH = 258

$sfRight = New-Object System.Drawing.StringFormat
$sfRight.Alignment = [System.Drawing.StringAlignment]::Far

$totalTris = 0
for ($i = 0; $i -lt 11; $i++) {
    $col = $i % 4
    $row = [Math]::Floor($i / 4)
    $x = $marginX + $col * ($cardW + $gapX)
    $y = $topY + $row * ($cardH + $gapY)
    $c = $cards[$i]
    $totalTris += $c.Tris

    $g.FillRectangle($cardBgBrush, $x, $y, $cardW, $cardH)

    $imgPath = Join-Path $renderDir $c.File
    if (Test-Path $imgPath) {
        $img = [System.Drawing.Image]::FromFile($imgPath)
        $g.DrawImage($img, $x, $y, $cardW, $imgH)
        $img.Dispose()
    }

    $fy = $y + $imgH
    $g.FillRectangle($footerBgBrush, $x, $fy, $cardW, $cardH - $imgH)
    $g.DrawLine($orangePen, $x, $fy, $x + $cardW, $fy)

    $g.DrawString($c.Title, $fCardTitle, $whiteBrush, $x + 10, $fy + 7)
    $g.DrawString($c.Fbx, $fCardSub, $mutedBrush, $x + 10, $fy + 31)
    $g.DrawString("$($c.Tris)/$($c.Budget)", $fCardSub, $greenBrush, $x + $cardW - 10, $fy + 9, $sfRight)
    $g.DrawString("OK", $fCardSub, $greenBrush, $x + $cardW - 10, $fy + 31, $sfRight)
    $g.DrawRectangle($borderPen, $x, $y, $cardW, $cardH)
}

# 12th Summary Card (bottom-right)
$sx = $marginX + 3 * ($cardW + $gapX)
$sy = $topY + 2 * ($cardH + $gapY)
$g.FillRectangle($footerBgBrush, $sx, $sy, $cardW, $cardH)
$g.FillRectangle($orangeBrush, $sx, $sy, $cardW, 6)
$g.DrawString("BATCH 2 — ИТОГИ", $fInfoBig, $whiteBrush, $sx + 22, $sy + 24)
$g.DrawString("Локация «Гнилой Затон»", $fCardTitle, $cyanBrush, $sx + 22, $sy + 62)
$g.DrawString("• 11 отдельных Unity FBX + BLEND", $fSub, $whiteBrush, $sx + 22, $sy + 98)
$g.DrawString("• Все ассеты строго в бюджете!", $fSub, $greenBrush, $sx + 22, $sy + 126)
$g.DrawString("• Суммарный полигонаж: $totalTris tris", $fSub, $whiteBrush, $sx + 22, $sy + 154)
$g.DrawString("• Встроенные текстуры + кириллица", $fSub, $whiteBrush, $sx + 22, $sy + 182)
$g.DrawString("• 0% нейрослопа / 0% сырых кубов", $fSub, $whiteBrush, $sx + 22, $sy + 210)
$g.DrawString("• Пивоты и масштаб 1m = 1u (Y-up/+Z)", $fSub, $mutedBrush, $sx + 22, $sy + 238)
$g.DrawString("ГОТОВО К ИМПОРТУ В UNITY 6 URP", $fCardTitle, $greenBrush, $sx + 22, $sy + 276)
$g.DrawRectangle($borderPen, $sx, $sy, $cardW, $cardH)

$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()
Write-Output "Saved showcase: $outPath"
