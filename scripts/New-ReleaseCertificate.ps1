param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\.signing')
)

$ErrorActionPreference = 'Stop'
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$pfxPath = Join-Path $OutputDirectory 'BiliLite.Release.pfx'
if (Test-Path -LiteralPath $pfxPath) {
    throw "A signing certificate already exists at $pfxPath. Choose a different output directory to create another."
}

[xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\src\BiliLite.Packages\Package.appxmanifest')
$publisher = $manifest.Package.Identity.Publisher
$start = Get-Date
$certificate = New-SelfSignedCertificate -Type Custom -Subject $publisher `
    -FriendlyName 'BiliLite local release signing (17 years)' `
    -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -KeyUsage DigitalSignature -KeyExportPolicy Exportable `
    -CertStoreLocation 'Cert:\CurrentUser\My' -NotBefore $start -NotAfter $start.AddYears(17) `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}CA=false')

$randomBytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($randomBytes) } finally { $rng.Dispose() }
$password = ConvertTo-SecureString ([Convert]::ToBase64String($randomBytes)) -AsPlainText -Force
Export-PfxCertificate -Cert $certificate -FilePath $pfxPath -Password $password | Out-Null
Export-Certificate -Cert $certificate -FilePath (Join-Path $OutputDirectory 'BiliLite.Release.cer') | Out-Null
# DPAPI protects the exported password for the current Windows account.
$password | Export-Clixml -LiteralPath (Join-Path $OutputDirectory 'password.clixml')
@{
    Thumbprint = $certificate.Thumbprint
    Subject = $certificate.Subject
    NotBefore = $certificate.NotBefore.ToString('o')
    NotAfter = $certificate.NotAfter.ToString('o')
    PfxPath = $pfxPath
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'certificate.json') -Encoding UTF8
$certificate | Select-Object Subject, Thumbprint, NotBefore, NotAfter
