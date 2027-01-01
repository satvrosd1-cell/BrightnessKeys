# Makes KeyFlyout start with Windows, from this folder.
# To undo: press Win+R, open shell:startup and delete KeyFlyout.lnk.
$exe = Join-Path $PSScriptRoot 'KeyFlyout.exe'
if (-not (Test-Path $exe)) { throw 'Run build.ps1 first.' }
$lnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'KeyFlyout.lnk'
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$s.TargetPath = $exe
$s.WorkingDirectory = $PSScriptRoot
$s.Description = 'On-screen display and brightness keys'
$s.Save()
Start-Process $exe -WorkingDirectory $PSScriptRoot
"KeyFlyout is running and starts with Windows."
