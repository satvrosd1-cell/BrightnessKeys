# Makes BrightnessKeys start with Windows, from this folder.
# To undo: press Win+R, open shell:startup and delete BrightnessKeys.lnk.
$exe = Join-Path $PSScriptRoot 'BrightnessKeys.exe'
if (-not (Test-Path $exe)) { throw 'Run build.ps1 first.' }
$lnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'BrightnessKeys.lnk'
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$s.TargetPath = $exe
$s.WorkingDirectory = $PSScriptRoot
$s.Description = 'Brightness keys and on-screen display'
$s.Save()
Start-Process $exe -WorkingDirectory $PSScriptRoot
"BrightnessKeys is running and starts with Windows."
