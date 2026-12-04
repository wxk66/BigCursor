param([Parameter(Mandatory = $true)][string]$OutputPath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not ('ShakeCursorIconNative' -as [type])) {
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class ShakeCursorIconNative { [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr handle); }'
}
$taskBitmap = New-Object System.Drawing.Bitmap 64,64
$taskGraphics = [System.Drawing.Graphics]::FromImage($taskBitmap)
$taskGraphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$taskBackground = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(38,92,164))
$taskWhite = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
$taskPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(147,192,246)),3
$taskHandle = [IntPtr]::Zero
try {
    $taskGraphics.Clear([System.Drawing.Color]::Transparent)
    $taskGraphics.FillEllipse($taskBackground,1,1,62,62)
    $taskPoints = [System.Drawing.PointF[]]@([System.Drawing.PointF]::new(20,14),[System.Drawing.PointF]::new(20,45),[System.Drawing.PointF]::new(28,38),[System.Drawing.PointF]::new(35,51),[System.Drawing.PointF]::new(41,47),[System.Drawing.PointF]::new(34,34),[System.Drawing.PointF]::new(46,34))
    $taskGraphics.FillPolygon($taskWhite,$taskPoints)
    $taskGraphics.DrawArc($taskPen,7,9,50,46,190,35)
    $taskGraphics.DrawArc($taskPen,7,9,50,46,5,35)
    $taskHandle = $taskBitmap.GetHicon()
    $taskIcon = [System.Drawing.Icon]::FromHandle($taskHandle)
    $taskStream = [System.IO.File]::Create($OutputPath)
    try { $taskIcon.Save($taskStream) } finally { $taskStream.Dispose(); $taskIcon.Dispose() }
} finally {
    if ($taskHandle -ne [IntPtr]::Zero) { [ShakeCursorIconNative]::DestroyIcon($taskHandle) | Out-Null }
    $taskGraphics.Dispose(); $taskBitmap.Dispose(); $taskBackground.Dispose(); $taskWhite.Dispose(); $taskPen.Dispose()
}
