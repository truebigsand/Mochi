param(
    [string]$Version = "",
    [string]$OutputDir = (Join-Path $PSScriptRoot "out"),
    [string]$CertificatePath = "",
    [string]$CertificatePassword = "",
    [string]$CertificateSubject = "CN=truebigsand",
    [switch]$Unsigned,
    [switch]$SkipZip,
    [switch]$SkipMsix
)

$ErrorActionPreference = "Stop"
$displayVersion = $Version
if ([string]::IsNullOrWhiteSpace($displayVersion)) {
    $displayVersion = (& git -C (Split-Path -Parent $PSScriptRoot) describe --tags --always 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($displayVersion)) { $displayVersion = "1.0.0.0" }
}

$packageVersion = if ($displayVersion.Trim() -match '^v?\d+\.\d+\.\d+(?:\.\d+)?$') { $displayVersion.Trim() } else { "1.0.0.0" }

Write-Host "Mochi 发布构建（版本：$packageVersion，来源：$displayVersion）"
$arguments = @{
    OutputDir          = $OutputDir
    CertificateSubject = $CertificateSubject
    Version            = $packageVersion
}
if (-not [string]::IsNullOrWhiteSpace($CertificatePath)) { $arguments.CertificatePath = $CertificatePath }
if (-not [string]::IsNullOrWhiteSpace($CertificatePassword)) { $arguments.CertificatePassword = $CertificatePassword }
if ($Unsigned) { $arguments.Unsigned = $true }
if ($SkipZip) { $arguments.SkipZip = $true }
if ($SkipMsix) { $arguments.SkipMsix = $true }

& (Join-Path $PSScriptRoot "package.ps1") @arguments
$outFull = [System.IO.Path]::GetFullPath($OutputDir)
Write-Host "发布产物位于 $outFull"
