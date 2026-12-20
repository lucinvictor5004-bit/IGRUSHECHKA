Add-Type -AssemblyName System.Drawing

$texDir = "B:\f\freeclodecode\project\ZAO_Posledniy_Ulov\ArtSource\Environment\Batch1_Core\Textures"
New-Item -ItemType Directory -Force -Path $texDir | Out-Null

function Make-RoosterBoxTexture {
    $w = 1024; $h = 768
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    # Base hand-painted cardboard gradient (Top-Down gradient per STYLEGUIDE)
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0, 0)),
        (New-Object System.Drawing.Point(0, $h)),
        [System.Drawing.Color]::FromArgb(255, 186, 146, 98),
        [System.Drawing.Color]::FromArgb(255, 134, 98, 60)
    )
    $g.FillRectangle($grad, $rect)

    # Subtle stylized cardboard corrugation stripes (soft hand-painted)
    $rnd = New-Object System.Random(42)
    for ($y = 0; $y -lt $h; $y += 14) {
        $alpha = $rnd.Next(8, 20)
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($alpha, 90, 60, 32), 5)
        $g.DrawLine($pen, 0, $y, $w, $y)
        $pen.Dispose()
    }

    # Soft hand-painted smudges & wear
    for ($i = 0; $i -lt 35; $i++) {
        $bx = $rnd.Next(-40, $w)
        $by = $rnd.Next(-40, $h)
        $bw = $rnd.Next(60, 220)
        $bh = $rnd.Next(30, 120)
        $isDark = ($i % 2 -eq 0)
        $c = if ($isDark) { [System.Drawing.Color]::FromArgb(16, 75, 48, 24) } else { [System.Drawing.Color]::FromArgb(16, 220, 185, 135) }
        $br = New-Object System.Drawing.SolidBrush($c)
        $g.FillEllipse($br, $bx, $by, $bw, $bh)
        $br.Dispose()
    }

    # Edge wear / AO frame
    $aoPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(65, 68, 44, 22), 28)
    $g.DrawRectangle($aoPen, 0, 0, $w, $h)
    $aoPen.Dispose()

    # Packing tape strip across top edge
    $tapeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(155, 205, 165, 92))
    $g.FillRectangle($tapeBrush, 0, 0, $w, 68)
    $tapePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90, 245, 225, 175), 3)
    $g.DrawLine($tapePen, 0, 68, $w, 68)
    $tapeBrush.Dispose()
    $tapePen.Dispose()

    # Hand-drawn black marker text (slightly tilted for authentic hand-written look)
    $markerColor = [System.Drawing.Color]::FromArgb(240, 24, 22, 26)
    $markerBrush = New-Object System.Drawing.SolidBrush($markerColor)
    $markerShadow = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(45, 40, 30, 20))

    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

    # Font: Comic Sans MS Bold or Segoe Print or Arial Bold (thick marker feel)
    $font1 = New-Object System.Drawing.Font("Comic Sans MS", 66, [System.Drawing.FontStyle]::Bold)
    $font2 = New-Object System.Drawing.Font("Comic Sans MS", 62, [System.Drawing.FontStyle]::Bold)
    $font3 = New-Object System.Drawing.Font("Comic Sans MS", 68, [System.Drawing.FontStyle]::Bold)

    $g.TranslateTransform($w / 2, $h / 2)
    $g.RotateTransform(-1.6)
    $g.TranslateTransform(-$w / 2, -$h / 2)

    # Line 1: ПЕТУХИ НА ПЛЕМЯ
    $g.DrawString("ПЕТУХИ НА ПЛЕМЯ", $font1, $markerShadow, ($w / 2) + 4, 214, $sf)
    $g.DrawString("ПЕТУХИ НА ПЛЕМЯ", $font1, $markerBrush, ($w / 2), 210, $sf)

    # Underline doodle under line 1
    $uPen = New-Object System.Drawing.Pen($markerColor, 9)
    $uPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $uPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawBezier($uPen, 110, 272, 360, 262, 660, 278, 910, 266)

    # Line 2: 5,5 МЕСЯЦЕВ
    $g.DrawString("5,5 МЕСЯЦЕВ", $font2, $markerShadow, ($w / 2) + 4, 384, $sf)
    $g.DrawString("5,5 МЕСЯЦЕВ", $font2, $markerBrush, ($w / 2), 380, $sf)

    # Line 3: ЦЕНА = 1000 РУБ.
    $g.DrawString("ЦЕНА = 1000 РУБ.", $font3, $markerShadow, ($w / 2) + 4, 548, $sf)
    $g.DrawString("ЦЕНА = 1000 РУБ.", $font3, $markerBrush, ($w / 2), 544, $sf)

    # Double underline under price
    $uPen2 = New-Object System.Drawing.Pen($markerColor, 7)
    $uPen2.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $uPen2.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawBezier($uPen2, 160, 614, 420, 608, 650, 620, 860, 610)
    $g.DrawBezier($uPen2, 190, 632, 430, 626, 640, 636, 830, 628)

    $uPen.Dispose(); $uPen2.Dispose()
    $font1.Dispose(); $font2.Dispose(); $font3.Dispose()
    $markerBrush.Dispose(); $markerShadow.Dispose()
    $grad.Dispose(); $g.Dispose()

    $outPath = Join-Path $texDir "RoosterBox_Front.png"
    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output "Saved $outPath"
}

function Make-FolderInkassoTexture {
    $w = 512; $h = 640
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    # Yellow folder (#F2C924 -> warm ochre gradient)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0, 0)),
        (New-Object System.Drawing.Point(0, $h)),
        [System.Drawing.Color]::FromArgb(255, 245, 206, 56),
        [System.Drawing.Color]::FromArgb(255, 212, 162, 28)
    )
    $g.FillRectangle($grad, 0, 0, $w, $h)

    # Dark border frame
    $framePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(220, 42, 34, 28), 6)
    $g.DrawRectangle($framePen, 34, 34, $w - 68, $h - 68)
    $framePen2 = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(180, 42, 34, 28), 2)
    $g.DrawRectangle($framePen2, 44, 44, $w - 88, $h - 88)

    # Red stamp box "ИНКАССО"
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

    $redColor = [System.Drawing.Color]::FromArgb(235, 205, 36, 44)
    $redPen = New-Object System.Drawing.Pen($redColor, 8)
    $redBrush = New-Object System.Drawing.SolidBrush($redColor)
    $darkBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 35, 32, 38))

    $fTitle = New-Object System.Drawing.Font("Arial", 22, [System.Drawing.FontStyle]::Bold)
    $g.DrawString("ФНС БОЛОТА №3", $fTitle, $darkBrush, $w / 2, 105, $sf)

    $g.TranslateTransform($w / 2, 260)
    $g.RotateTransform(-6)
    $g.DrawRectangle($redPen, -195, -55, 390, 110)
    $fStamp = New-Object System.Drawing.Font("Arial", 48, [System.Drawing.FontStyle]::Bold)
    $g.DrawString("ИНКАССО", $fStamp, $redBrush, 0, 2, $sf)
    $g.ResetTransform()

    # Horizontal bureaucratic lines
    $linePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(160, 50, 44, 38), 3)
    for ($ly = 400; $ly -le 520; $ly += 38) {
        $g.DrawLine($linePen, 75, $ly, $w - 75, $ly)
    }

    $fSub = New-Object System.Drawing.Font("Arial", 20, [System.Drawing.FontStyle]::Bold)
    $g.DrawString("ДЕЛО №404 / ПЕНЯ 15%", $fSub, $darkBrush, $w / 2, 565, $sf)

    # Blue circular ink stamp mark in bottom-right
    $bluePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(175, 28, 86, 196), 5)
    $g.DrawEllipse($bluePen, 320, 415, 110, 110)
    $g.DrawEllipse($bluePen, 332, 427, 86, 86)

    $bluePen.Dispose(); $linePen.Dispose(); $redPen.Dispose(); $redBrush.Dispose()
    $darkBrush.Dispose(); $framePen.Dispose(); $framePen2.Dispose()
    $fTitle.Dispose(); $fStamp.Dispose(); $fSub.Dispose(); $grad.Dispose(); $g.Dispose()

    $outPath = Join-Path $texDir "Folder_Inkasso.png"
    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output "Saved $outPath"
}

function Make-BoatSignTexture {
    $w = 1024; $h = 256
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    # Signal orange ZAO stripe (#FF6B1A) with weathered edges
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0, 0)),
        (New-Object System.Drawing.Point(0, $h)),
        [System.Drawing.Color]::FromArgb(255, 255, 118, 36),
        [System.Drawing.Color]::FromArgb(255, 212, 82, 18)
    )
    $g.FillRectangle($grad, 0, 0, $w, $h)

    # Dark graphite top/bottom trim
    $trimBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 35, 39, 46))
    $g.FillRectangle($trimBrush, 0, 0, $w, 24)
    $g.FillRectangle($trimBrush, 0, $h - 24, $w, 24)

    # Text "ЗАО ПОСЛЕДНИЙ УЛОВ"
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center

    $font = New-Object System.Drawing.Font("Arial", 54, [System.Drawing.FontStyle]::Bold)
    $textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 239, 236, 230))
    $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(140, 35, 39, 46))
    $g.DrawString("ЗАО «ПОСЛЕДНИЙ УЛОВ»", $font, $shadowBrush, ($w / 2) + 4, ($h / 2) + 4, $sf)
    $g.DrawString("ЗАО «ПОСЛЕДНИЙ УЛОВ»", $font, $textBrush, $w / 2, $h / 2, $sf)

    # Paint chips / rust scuffs
    $rnd = New-Object System.Random(108)
    for ($i = 0; $i -lt 45; $i++) {
        $rx = $rnd.Next(0, $w)
        $ry = $rnd.Next(0, $h)
        $rw = $rnd.Next(8, 34)
        $rh = $rnd.Next(6, 20)
        $rb = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(95, 140, 70, 43))
        $g.FillEllipse($rb, $rx, $ry, $rw, $rh)
        $rb.Dispose()
    }

    $font.Dispose(); $textBrush.Dispose(); $shadowBrush.Dispose(); $trimBrush.Dispose(); $grad.Dispose(); $g.Dispose()
    $outPath = Join-Path $texDir "Boat_ZAO_Sign.png"
    $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output "Saved $outPath"
}

Make-RoosterBoxTexture
Make-FolderInkassoTexture
Make-BoatSignTexture
