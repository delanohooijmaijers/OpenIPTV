$ErrorActionPreference="Stop"
$dir = Join-Path $env:windir "Microsoft.NET\Framework64\v4.0.30319"
Push-Location $PSScriptRoot
try {
    & "$dir\csc.exe" /nologo /target:winexe /platform:x64 /resource:main.xaml /resource:logo.png /out:OpenIPTV.exe "/lib:$dir\WPF" /r:System.Security.dll,System.Windows.Forms.dll,System.Drawing.dll,PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,WindowsFormsIntegration.dll,System.Xaml.dll,System.Web.dll,System.Web.Extensions.dll,System.Runtime.Serialization.dll app.cs gallery.cs metadata.cs watching.cs tracks.cs languages.cs subtitles.cs appearance.cs home.cs security.cs
    if ($LASTEXITCODE) {throw "OpenIPTV build failed"}
} finally {Pop-Location}
