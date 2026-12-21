param(
    [ValidatePattern('^\d{1,5}\.\d{1,5}\.\d{1,5}$')]
    [string] $Version = '0.0.0'
)

$ErrorActionPreference="Stop"
$dir = Join-Path $env:windir "Microsoft.NET\Framework64\v4.0.30319"
$numericVersion = [version]$Version
if (@($numericVersion.Major, $numericVersion.Minor, $numericVersion.Build) | Where-Object { $_ -gt 65534 }) {
    throw 'Windows version components must be between 0 and 65534.'
}
$versionSource = Join-Path ([IO.Path]::GetTempPath()) ("OpenIPTV-" + [guid]::NewGuid() + ".cs")
Push-Location $PSScriptRoot
try {
    @"
using System.Reflection;
[assembly: AssemblyTitle("OpenIPTV")]
[assembly: AssemblyProduct("OpenIPTV")]
[assembly: AssemblyVersion("$numericVersion.0")]
[assembly: AssemblyFileVersion("$numericVersion.0")]
[assembly: AssemblyInformationalVersion("$numericVersion")]
"@ | Set-Content -LiteralPath $versionSource -Encoding UTF8
    & "$dir\csc.exe" /nologo /target:winexe /platform:x64 /resource:main.xaml /resource:logo.png /out:OpenIPTV.exe "/lib:$dir\WPF" /r:System.Security.dll,System.Windows.Forms.dll,System.Drawing.dll,PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,WindowsFormsIntegration.dll,System.Xaml.dll,System.Web.dll,System.Web.Extensions.dll,System.Runtime.Serialization.dll app.cs gallery.cs metadata.cs watching.cs tracks.cs languages.cs subtitles.cs appearance.cs home.cs security.cs guide.cs $versionSource
    if ($LASTEXITCODE) {throw "OpenIPTV build failed"}
} finally {
    if (Test-Path -LiteralPath $versionSource) { Remove-Item -LiteralPath $versionSource }
    Pop-Location
}
