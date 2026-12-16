Add-Type -AssemblyName System.Drawing
$outDir = "E:\game-app\Assets\Art\Environment\Textures"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function Make-Banner($path, $char, [System.Drawing.Color]$bgTop, [System.Drawing.Color]$bgBot, [System.Drawing.Color]$gold, [System.Drawing.Color]$ink) {
    $w = 256; $h = 512
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit

    # Rich silk vertical gradient
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.Point(0,0)), (New-Object System.Drawing.Point(0,$h)), $bgTop, $bgBot)
    $g.FillRectangle($grad, 0, 0, $w, $h)

    # Subtle weathered silk crosshatch & dark grunge streaks
    $rng = New-Object System.Random(42)
    $penDark = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(26, 15, 10, 8), 1)
    for ($y = 0; $y -lt $h; $y += 4) { $g.DrawLine($penDark, 0, $y, $w, $y) }
    for ($i = 0; $i -lt 220; $i++) {
        $rx = $rng.Next(0, $w); $ry = $rng.Next(0, $h); $rw = $rng.Next(8, 52); $rh = $rng.Next(4, 22)
        $br = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb($rng.Next(6, 20), 20, 14, 10))
        $g.FillEllipse($br, $rx, $ry, $rw, $rh)
        $br.Dispose()
    }

    # Double antique embroidered gold border
    $pOut = New-Object System.Drawing.Pen($gold, 10)
    $pIn = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(220, $gold.R, $gold.G, $gold.B), 3)
    $g.DrawRectangle($pOut, 10, 12, $w - 20, $h - 24)
    $g.DrawRectangle($pIn, 24, 26, $w - 48, $h - 52)

    # Central dark-tinted silk roundel medallion
    $medBr = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(95, 12, 10, 8))
    $g.FillEllipse($medBr, 38, 120, 180, 180)
    $g.DrawEllipse($pOut, 38, 120, 180, 180)
    $g.DrawEllipse($pIn, 48, 130, 160, 160)

    # Bold Chinese calligraphy glyph (try KaiTi / LiSu / SimSun)
    $fontName = "KaiTi"
    $families = (New-Object System.Drawing.Text.InstalledFontCollection).Families | ForEach-Object { $_.Name }
    foreach ($cand in @("STKaiti", "KaiTi", "LiSu", "STXingkai", "FangSong", "SimSun", "Microsoft YaHei")) {
        if ($families -contains $cand) { $fontName = $cand; break }
    }
    $font = New-Object System.Drawing.Font($fontName, 92, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
    $rect = New-Object System.Drawing.RectangleF(38, 124, 180, 180)
    $shadowBr = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(140, 0, 0, 0))
    $g.DrawString($char, $font, $shadowBr, (New-Object System.Drawing.RectangleF(42, 128, 180, 180)), $sf)
    $inkBr = New-Object System.Drawing.SolidBrush($ink)
    $g.DrawString($char, $font, $inkBr, $rect, $sf)

    # Lower gold decorative bands
    $goldBr = New-Object System.Drawing.SolidBrush($gold)
    $g.FillRectangle($goldBr, 34, 388, $w - 68, 10)
    $g.FillRectangle($goldBr, 58, 412, $w - 116, 4)

    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "[Banner] Saved $path (font=$fontName, glyph=$char)"
}

Make-Banner "$outDir\Banner_Ally.png" ([char]0x6C49) ([System.Drawing.Color]::FromArgb(255,34,104,96)) ([System.Drawing.Color]::FromArgb(255,18,56,52)) ([System.Drawing.Color]::FromArgb(255,218,176,82)) ([System.Drawing.Color]::FromArgb(255,244,228,176))
Make-Banner "$outDir\Banner_Enemy.png" ([char]0x9B4F) ([System.Drawing.Color]::FromArgb(255,152,36,28)) ([System.Drawing.Color]::FromArgb(255,82,18,14)) ([System.Drawing.Color]::FromArgb(255,222,172,72)) ([System.Drawing.Color]::FromArgb(255,246,216,132))
