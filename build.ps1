param([string]$OutputName = 'SolidWorks-Uninstaller.exe')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    & "$fx\csc.exe" /nologo /target:winexe /codepage:65001 /platform:x64 /optimize+ "/out:$OutputName" /win32manifest:app.manifest /resource:Window.xaml,Window.xaml /reference:System.ServiceProcess.dll /reference:System.Xaml.dll "/reference:$fx\WPF\PresentationCore.dll" "/reference:$fx\WPF\PresentationFramework.dll" "/reference:$fx\WPF\WindowsBase.dll" Cleanup.cs Desktop.cs
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $LASTEXITCODE" }
} finally {
    Pop-Location
}
