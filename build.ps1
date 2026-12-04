param([switch]$Test)
$ErrorActionPreference = 'Stop'
$taskRoot = $PSScriptRoot
$taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $taskCompiler)) { $taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $taskCompiler)) { throw '未找到 .NET Framework C# 编译器。' }
$taskOutput = Join-Path $taskRoot 'dist'
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
$taskSources = @(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'src') -Filter '*.cs' -File | ForEach-Object FullName)
$taskExe = Join-Path $taskOutput 'ShakeCursor.exe'
$taskIcon = Join-Path $taskOutput 'ShakeCursor.ico'
& (Join-Path $taskRoot 'tools\New-AppIcon.ps1') -OutputPath $taskIcon
& $taskCompiler /nologo /target:winexe /platform:anycpu /optimize+ /warn:4 /utf8output "/out:$taskExe" "/win32manifest:$taskRoot\app.manifest" "/win32icon:$taskIcon" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll $taskSources
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
Write-Output "已生成：$taskExe"
if ($Test) {
    $taskReport = Join-Path $taskOutput 'test-results.txt'
    $taskProcess = Start-Process -FilePath $taskExe -ArgumentList @('--self-test', "`"$taskReport`"") -WindowStyle Hidden -Wait -PassThru
    if (Test-Path -LiteralPath $taskReport) { Get-Content -LiteralPath $taskReport -Encoding UTF8 }
    if ($taskProcess.ExitCode -ne 0) { throw '自动测试失败。' }
}
