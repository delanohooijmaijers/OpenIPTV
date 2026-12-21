param(
    [Parameter(Mandatory)]
    [string] $Path,
    [Parameter(Mandatory)]
    [string] $Version
)

$ErrorActionPreference = 'Stop'
$file = Get-Item -LiteralPath $Path
$signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
if ($signature.Status -ne 'Valid' -or $signature.SignatureType -ne 'Authenticode') {
    throw "OpenIPTV.exe requires a valid embedded Authenticode signature (status: $($signature.Status))."
}

$publisher = $signature.SignerCertificate.GetNameInfo(
    [System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName,
    $false
)
if ($publisher -cne 'SignPath Foundation') {
    throw "Unexpected signing publisher: $publisher"
}
if (-not $signature.TimeStamperCertificate) {
    throw 'OpenIPTV.exe requires a trusted timestamp.'
}
if ($file.VersionInfo.ProductName -cne 'OpenIPTV' -or $file.VersionInfo.ProductVersion -cne $Version) {
    throw "Signed executable metadata does not match OpenIPTV $Version."
}

Write-Host "Verified Authenticode publisher $publisher and product version $Version."
