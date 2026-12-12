param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $refs = "/r:System.Web.Extensions.dll,System.Windows.Forms.dll,System.Xaml.dll,$fx\WPF\PresentationCore.dll,$fx\WPF\PresentationFramework.dll,$fx\WPF\WindowsBase.dll"
    $opts = @('/nologo','/codepage:65001','/platform:x64','/optimize+',$refs,'/res:Main.xaml,ui','/win32icon:app.ico')
    New-Item -ItemType Directory -Force -Path bin | Out-Null
    & "$fx\csc.exe" @opts /target:winexe /out:bin\SaveRewind.exe Storage.cs Program.cs
    if ($LASTEXITCODE) { throw 'Build failed' }
    if ($Test) {
        & "$fx\csc.exe" @opts /target:exe /define:TEST /main:SaveRewind.Tests /out:bin\Verify.exe Storage.cs Program.cs Tests.cs
        if ($LASTEXITCODE) { throw 'Test build failed' }
        & .\bin\Verify.exe
        if ($LASTEXITCODE) { throw 'Tests failed' }
    }
} finally { Pop-Location }
