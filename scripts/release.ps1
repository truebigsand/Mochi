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
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = (& git -C (Split-Path -Parent $PSScriptRoot) describe --tags --always 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($Version)) { $Version = "dev" }
}

Write-Host "Mochi 发布构建 $Version"
$arguments = @{
    OutputDir          = $OutputDir
    CertificateSubject = $CertificateSubject
    Version            = $Version
}
if (-not [string]::IsNullOrWhiteSpace($CertificatePath)) { $arguments.CertificatePath = $CertificatePath }
if (-not [string]::IsNullOrWhiteSpace($CertificatePassword)) { $arguments.CertificatePassword = $CertificatePassword }
if ($Unsigned) { $arguments.Unsigned = $true }
if ($SkipZip) { $arguments.SkipZip = $true }
if ($SkipMsix) { $arguments.SkipMsix = $true }

& (Join-Path $PSScriptRoot "package.ps1") @arguments
$outFull = [System.IO.Path]::GetFullPath($OutputDir)
Set-Content -Path (Join-Path $outFull "VERSION.txt") -Value $Version
Write-Host "发布产物位于 $outFull"
