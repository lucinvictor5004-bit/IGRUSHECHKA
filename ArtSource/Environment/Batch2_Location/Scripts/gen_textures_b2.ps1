Add-Type -AssemblyName System.Drawing

$baseDir = "B:\f\freeclodecode\project\ZAO_Posledniy_Ulov\ArtSource\Environment\Batch2_Location"
$texDir = Join-Path $baseDir "Textures"
New-Item -ItemType Directory -Force -Path $texDir | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $baseDir "Renders") | Out-Null

function Save-Sign($file, $w, $h, $bgTop, $bgBot, $borderCol, $line1, $line2, $textCol, $fSize1, $fSize2) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0, 0)),
        (New-Object System.Drawing.Point(0, $h)),
        $bgTop, $bgBot
    )
    $g.FillRectangle($grad, 0, 0, $w, $h)

    $pen = New-Object System.Drawing.Pen($borderCol, 14)
    $g.DrawRectangle($pen, 7, 7, $w - 14, $h - 14)

    # Rust speckles
    $rnd = New-Object System.Random($w + $h)
    for ($i = 0; $i -lt 50; $i++) {
        $rb = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(70, 140, 70, 43))
        $g.FillEllipse($rb, $rnd.Next(0, $w), $rnd.Next(0, $h), $rnd.Next(8, 36), $rnd.Next(6, 22))
        $rb.Dispose()
    }

    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

    $f1 = New-Object System.Drawing.Font("Arial", $fSize1, [System.Drawing.FontStyle]::Bold)
    $f2 = New-Object System.Drawing.Font("Arial", $fSize2, [System.Drawing.FontStyle]::Bold)
    $tb = New-Object System.Drawing.SolidBrush($textCol)
    $sh = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(140, 15, 18, 22))

    if ($line2 -ne "") {
        $g.DrawString($line1, $f1, $sh, ($w / 2) + 4, ($h * 0.36) + 4, $sf)
        $g.DrawString($line1, $f1, $tb, ($w / 2), ($h * 0.36), $sf)
        $g.DrawString($line2, $f2, $sh, ($w / 2) + 3, ($h * 0.72) + 3, $sf)
        $g.DrawString($line2, $f2, $tb, ($w / 2), ($h * 0.72), $sf)
    } else {
        $g.DrawString($line1, $f1, $sh, ($w / 2) + 4, ($h * 0.5) + 4, $sf)
        $g.DrawString($line1, $f1, $tb, ($w / 2), ($h * 0.5), $sf)
    }

    $out = Join-Path $texDir $file
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    $f1.Dispose(); $f2.Dispose(); $tb.Dispose(); $sh.Dispose(); $pen.Dispose(); $grad.Dispose(); $g.Dispose(); $bmp.Dispose()
    Write-Output "Saved $out"
}

# 1. Gate Sign: ЗАО «ПОСЛЕДНИЙ УЛОВ»
Save-Sign "Gate_Sign_ZAO.png" 1024 256 `
    ([System.Drawing.Color]::FromArgb(255, 42, 48, 56)) `
    ([System.Drawing.Color]::FromArgb(255, 24, 28, 34)) `
    ([System.Drawing.Color]::FromArgb(255, 255, 107, 26)) `
    "ЗАО «ПОСЛЕДНИЙ УЛОВ»" "ТЕХНИЧЕСКИЙ ПРИЧАЛ №12 • ВХОД ПО ПРОПУСКАМ" `
    ([System.Drawing.Color]::FromArgb(255, 239, 236, 230)) 54 22

# 2. Booth Sign: БУДКА-1 / МАГАЗИН ЗАО-СНАБ
Save-Sign "Booth_Sign.png" 1024 256 `
    ([System.Drawing.Color]::FromArgb(255, 245, 112, 34)) `
    ([System.Drawing.Color]::FromArgb(255, 198, 76, 16)) `
    ([System.Drawing.Color]::FromArgb(255, 35, 39, 46)) `
    "БУДКА-1" "МАГАЗИН «ЗАО-СНАБ» • ДИСПЕТЧЕР" `
    ([System.Drawing.Color]::FromArgb(255, 239, 236, 230)) 64 28

# 3. Scale Display: КВОТА / ПРИЁМКА
Save-Sign "Scale_Display.png" 512 256 `
    ([System.Drawing.Color]::FromArgb(255, 16, 36, 32)) `
    ([System.Drawing.Color]::FromArgb(255, 10, 22, 20)) `
    ([System.Drawing.Color]::FromArgb(255, 57, 240, 216)) `
    "КВОТА: 120.0 КГ" "ВЕСЫ ПРИЁМКИ • ГОТОВ" `
    ([System.Drawing.Color]::FromArgb(255, 99, 212, 113)) 38 22

# 4. Boss 1C Monitor screen
Save-Sign "Boss_1C_Monitor.png" 512 384 `
    ([System.Drawing.Color]::FromArgb(255, 22, 62, 140)) `
    ([System.Drawing.Color]::FromArgb(255, 14, 36, 88)) `
    ([System.Drawing.Color]::FromArgb(255, 242, 201, 36)) `
    "1С: БОЛОТО 7.7" "БАЛАНС: СПИСАНИЕ" `
    ([System.Drawing.Color]::FromArgb(255, 242, 201, 36)) 40 28

# 5. Hazard Stripes (Yellow-Black)
$hw = 512; $hh = 128
$hbmp = New-Object System.Drawing.Bitmap($hw, $hh)
$hg = [System.Drawing.Graphics]::FromImage($hbmp)
$hg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$hg.Clear([System.Drawing.Color]::FromArgb(255, 242, 201, 36))
$blk = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 32, 36, 42))
for ($sx = -128; $sx -lt $hw + 128; $sx += 96) {
    $pts = @(
        (New-Object System.Drawing.Point($sx, $hh)),
        (New-Object System.Drawing.Point($sx + 48, $hh)),
        (New-Object System.Drawing.Point($sx + 112, 0)),
        (New-Object System.Drawing.Point($sx + 64, 0))
    )
    $hg.FillPolygon($blk, $pts)
}
$hout = Join-Path $texDir "Hazard_Stripes.png"
$hbmp.Save($hout, [System.Drawing.Imaging.ImageFormat]::Png)
$blk.Dispose(); $hg.Dispose(); $hbmp.Dispose()
Write-Output "Saved $hout"
