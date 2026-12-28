# Builds BrightnessKeys.exe with the C# compiler that comes with Windows. Nothing to install.
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = 'BrightnessKeys.cs', 'Osd.cs', 'Volume.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
& $csc /nologo /optimize /target:winexe "/out:$(Join-Path $PSScriptRoot 'BrightnessKeys.exe')" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll $src
if ($LASTEXITCODE -eq 0) { 'Built BrightnessKeys.exe' }
