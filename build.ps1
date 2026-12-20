$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    $refs = 'WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes' |
        ForEach-Object { "/reference:$framework\WPF\$_.dll" }
    New-Item -ItemType Directory -Force -Path bin | Out-Null
    & "$PSScriptRoot\icon.ps1"
    & "$framework\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:bin\BangHe.exe /win32icon:bin\BangHe.ico @refs /reference:System.Xaml.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /resource:Main.xaml /resource:Mark.xaml /resource:Mascot.xaml /resource:Bonk.gif /resource:Bonk.wav Program.cs Watch.cs ChatTab.cs BaseballBat.cs AnimationLibrary.cs
    if ($LASTEXITCODE) { throw 'Build failed' }
    Get-Item bin\BangHe.exe | Select-Object FullName, Length
} finally {
    Pop-Location
}
