param(
    [string]$MSBuildPath,
    [ValidateSet('x64', 'x86', 'ARM', 'ARM64')]
    [string]$Platform = 'x64',
    [string]$SigningDirectory = (Join-Path $PSScriptRoot '..\.signing'),
    [string]$TargetPlatformVersion = '10.0.26100.0',
    [string]$BuildToolsOverlay,
    [string]$LocalNuGetFeed,
    [string]$OutputDirectory,
    [switch]$UseCachedWebPlayer
)

$ErrorActionPreference = 'Stop'
$localToolsFile = Join-Path $SigningDirectory 'build-tools.json'
if (Test-Path -LiteralPath $localToolsFile) {
    $localTools = Get-Content -LiteralPath $localToolsFile -Raw | ConvertFrom-Json
    if (-not $PSBoundParameters.ContainsKey('MSBuildPath') -and $localTools.MSBuildPath -and (Test-Path -LiteralPath $localTools.MSBuildPath)) {
        $MSBuildPath = $localTools.MSBuildPath
    }
    if (-not $PSBoundParameters.ContainsKey('BuildToolsOverlay') -and $localTools.BuildToolsOverlay -and (Test-Path -LiteralPath $localTools.BuildToolsOverlay)) {
        $BuildToolsOverlay = $localTools.BuildToolsOverlay
    }
    if (-not $PSBoundParameters.ContainsKey('LocalNuGetFeed') -and $localTools.LocalNuGetFeed -and (Test-Path -LiteralPath $localTools.LocalNuGetFeed)) {
        $LocalNuGetFeed = $localTools.LocalNuGetFeed
    }
}
if (-not $MSBuildPath) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $installation = & $vswhere -products '*' -requires Microsoft.VisualStudio.ComponentGroup.UWP.BuildTools -latest -property installationPath
    if (-not $installation) { throw 'Install the Universal Windows Platform build tools before building this project.' }
    $MSBuildPath = Join-Path $installation 'MSBuild\Current\Bin\MSBuild.exe'
}
$SigningDirectory = [System.IO.Path]::GetFullPath($SigningDirectory)
$metadata = Get-Content -LiteralPath (Join-Path $SigningDirectory 'certificate.json') -Raw | ConvertFrom-Json
$certificate = Get-Item -LiteralPath ('Cert:\CurrentUser\My\' + $metadata.Thumbprint) -ErrorAction SilentlyContinue
if (-not $certificate) {
    $password = Import-Clixml -LiteralPath (Join-Path $SigningDirectory 'password.clixml')
    $certificate = Import-PfxCertificate -FilePath $metadata.PfxPath -Password $password -CertStoreLocation 'Cert:\CurrentUser\My'
}
if (-not $certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date)) { throw 'The signing certificate is invalid or has no private key.' }

$project = Join-Path $PSScriptRoot '..\src\BiliLite.Packages\BiliLite.Packages.wapproj'
$solutionDirectory = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).Replace('\', '/') + '/'
$runtimeIdentifier = 'win10-' + $Platform.ToLowerInvariant()
if ($Platform -eq 'ARM' -or $Platform -eq 'ARM64') { $runtimeIdentifier += '-aot' }
$extraArguments = @()
if ($UseCachedWebPlayer) { $extraArguments += '/p:WebPlayerBuildArguments=-UseCachedAssets' }
if ($BuildToolsOverlay) {
    $extraArguments += "/p:MSBuildExtensionsPath=$BuildToolsOverlay"
    $extraArguments += '/p:VisualStudioVersion=17.0'
    $extraArguments += "/p:VSToolsPath=$BuildToolsOverlay\Microsoft\VisualStudio\v17.0"
    $extraArguments += "/p:WapProjPath=$BuildToolsOverlay\Microsoft\DesktopBridge"
    $referenceAssemblies = Join-Path (Split-Path $BuildToolsOverlay -Parent) 'UwpReferenceAssemblies'
    if (Test-Path -LiteralPath $referenceAssemblies) {
        $extraArguments += "/p:TargetFrameworkFallbackSearchPaths=$referenceAssemblies"
    }
    $extensionSdks = Join-Path (Split-Path $BuildToolsOverlay -Parent) 'WindowsKits\10'
    if (Test-Path -LiteralPath $extensionSdks) {
        $extraArguments += "/p:SDKExtensionDirectoryRoot=$extensionSdks"
    }
}
if ($LocalNuGetFeed) { $extraArguments += "/p:RestoreAdditionalProjectSources=$LocalNuGetFeed" }
& $MSBuildPath $project /restore /p:RestorePackagesConfig=true "/p:SolutionDir=$solutionDirectory" "/p:RuntimeIdentifiers=$runtimeIdentifier" /nologo /v:minimal "/p:Configuration=Release" "/p:Platform=$Platform" `
    "/p:TargetPlatformVersion=$TargetPlatformVersion" /p:AppxPackageSigningEnabled=true `
    "/p:PackageCertificateThumbprint=$($metadata.Thumbprint)" /p:PackageCertificateKeyFile= /p:UapAppxPackageBuildMode=SideloadOnly /p:AppxSymbolPackageEnabled=false /p:AppxPackageGenerateTestArtifacts=false @extraArguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

[xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\src\BiliLite.Packages\Package.appxmanifest') -Raw
$version = $manifest.Package.Identity.Version
$packageFolder = Join-Path $PSScriptRoot '..\src\BiliLite.Packages\AppPackages'
$package = Get-ChildItem -LiteralPath $packageFolder -Recurse -Filter "*_$($version)_$($Platform).msix" | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if (-not $package) { throw 'MSBuild completed without producing the requested MSIX.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Security
$archive = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
try {
    $signatureStream = $archive.GetEntry('AppxSignature.p7x').Open()
    $signatureBytes = New-Object System.IO.MemoryStream
    try { $signatureStream.CopyTo($signatureBytes) } finally { $signatureStream.Dispose() }
    $signed = $signatureBytes.ToArray()
    $cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
    $cms.Decode($signed[4..($signed.Length - 1)])
    $cms.CheckSignature($true)
    if ($cms.SignerInfos[0].Certificate.Thumbprint -ne $certificate.Thumbprint) { throw 'The MSIX signer does not match the release certificate.' }
} finally { $archive.Dispose() }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot "..\artifacts\Release\$version\$Platform" }
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$msixPath = Join-Path $OutputDirectory ("BiliLite_" + $version + "_" + $Platform + ".msix")
$cerPath = Join-Path $OutputDirectory 'BiliLite.Release.cer'
Copy-Item -LiteralPath $package.FullName -Destination $msixPath -Force
[System.IO.File]::WriteAllBytes($cerPath, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
Write-Host "Release MSIX: $msixPath"
Write-Host "Signing certificate: $cerPath"
exit 0
