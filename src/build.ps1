# 自由收纳 1.0 编译脚本（无需 .NET SDK / Visual Studio）
$base = Split-Path -Parent $PSScriptRoot
$fw   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
Get-Process -Name '自由收纳' -ErrorAction SilentlyContinue | Stop-Process -Force
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 `
  /out:"$base\bin\自由收纳.exe" /win32icon:"$base\icon\free.ico" /win32manifest:"$base\src\app.manifest" `
  /r:"$fw\WPF\PresentationFramework.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\WindowsBase.dll" `
  /r:"$fw\System.Xaml.dll" /r:"$fw\System.dll" /r:"$fw\System.Core.dll" `
  /r:"$fw\System.Drawing.dll" /r:"$fw\System.Windows.Forms.dll" `
  "$base\src\BarsV6.cs"
if ($LASTEXITCODE -eq 0) { Write-Output ('OK -> ' + (Get-Item "$base\bin\自由收纳.exe").Length + ' bytes') }