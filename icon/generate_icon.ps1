Add-Type -AssemblyName System.Drawing

$sizes = @(16, 32, 48, 256)

function Create-IconFromPng {
    <#
    .SYNOPSIS
    PNGファイルからマルチサイズのICOファイルを生成します。
    #>
    param(
        [string]$PngPath,
        [string]$OutputIcoPath
    )

    if (-not (Test-Path $PngPath)) {
        Write-Host ('ERROR: PNG file not found: ' + $PngPath) -ForegroundColor Red
        return $false
    }

    Write-Host ('Processing: ' + $PngPath + ' -> ' + $OutputIcoPath)

    $sourceImage = $null
    $baseBitmap = $null
    $resizedBitmaps = @()
    $icoFileStream = $null
    $binaryWriter = $null

    try {
        $sourceImage = [System.Drawing.Image]::FromFile($PngPath)
        $baseBitmap = New-Object System.Drawing.Bitmap($sourceImage)
        
        $pngDataCache = @{}

        foreach ($size in $sizes) {
            $resizedBitmap = New-Object System.Drawing.Bitmap($size, $size)
            $resizedBitmaps += $resizedBitmap
            
            $graphics = [System.Drawing.Graphics]::FromImage($resizedBitmap)
            try {
                $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.Clear([System.Drawing.Color]::Transparent)
                $graphics.DrawImage($baseBitmap, 0, 0, $size, $size)
            }
            finally {
                if ($null -ne $graphics) { $graphics.Dispose() }
            }

            $memoryStream = New-Object System.IO.MemoryStream
            try {
                $resizedBitmap.Save($memoryStream, [System.Drawing.Imaging.ImageFormat]::Png)
                $pngDataCache[$size] = $memoryStream.ToArray()
            }
            finally {
                if ($null -ne $memoryStream) { $memoryStream.Dispose() }
            }
        }

        $icoFileStream = [System.IO.File]::Create($OutputIcoPath)
        $binaryWriter = New-Object System.IO.BinaryWriter($icoFileStream)

        $binaryWriter.Write([byte]0); $binaryWriter.Write([byte]0)
        $binaryWriter.Write([byte]1); $binaryWriter.Write([byte]0)
        $binaryWriter.Write([System.Int16]$sizes.Count)

        $dataOffset = 6 + (16 * $sizes.Count)
        foreach ($size in $sizes) {
            $pngData = $pngDataCache[$size]
            $dim = if ($size -eq 256) { [byte]0 } else { [byte]$size }

            $binaryWriter.Write($dim); $binaryWriter.Write($dim)
            $binaryWriter.Write([byte]0); $binaryWriter.Write([byte]0)
            $binaryWriter.Write([System.Int16]1); $binaryWriter.Write([System.Int16]32)
            $binaryWriter.Write([System.Int32]$pngData.Length)
            $binaryWriter.Write([System.Int32]$dataOffset)
            
            $dataOffset += $pngData.Length
        }

        foreach ($size in $sizes) {
            $binaryWriter.Write($pngDataCache[$size])
        }

        Write-Host ('Successfully created: ' + $OutputIcoPath + ' with sizes: ' + ($sizes -join ', ')) -ForegroundColor Green
        return $true
    }
    catch {
        Write-Host ('ERROR: ' + $_.Exception.Message) -ForegroundColor Red
        return $false
    }
    finally {
        if ($null -ne $binaryWriter) { $binaryWriter.Close() }
        if ($null -ne $icoFileStream) { $icoFileStream.Close() }
        foreach ($bmp in $resizedBitmaps) {
            if ($null -ne $bmp) { $bmp.Dispose() }
        }
        if ($null -ne $baseBitmap) { $baseBitmap.Dispose() }
        if ($null -ne $sourceImage) { $sourceImage.Dispose() }
    }
}

$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }

if (-not $scriptDir) {
    Write-Host 'ERROR: Script directory could not be determined.' -ForegroundColor Red
    exit 1
}

$appIconPath = Join-Path -Path $scriptDir -ChildPath 'app_icon.png'
$appIcoPath = Join-Path -Path $scriptDir -ChildPath 'app.ico'

$allSuccess = $true

if (Test-Path $appIconPath) {
    $success = Create-IconFromPng -PngPath $appIconPath -OutputIcoPath $appIcoPath
    if (-not $success) { $allSuccess = $false }
} else {
    Write-Host ('ERROR: app_icon.png not found: ' + $appIconPath) -ForegroundColor Red
    $allSuccess = $false
}

if ($allSuccess) {
    Write-Host ''
    Write-Host 'Icon generation completed successfully!' -ForegroundColor Green
} else {
    Write-Host ''
    Write-Host 'Icon generation failed.' -ForegroundColor Red
    exit 1
}
