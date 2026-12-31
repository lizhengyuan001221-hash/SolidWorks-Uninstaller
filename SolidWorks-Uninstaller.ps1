# Compatibility entry point. All logic is compiled into the desktop app.
$desktopApp = Join-Path $PSScriptRoot 'SolidWorks-Uninstaller.exe'
Start-Process -FilePath $desktopApp
