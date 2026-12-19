param(
    [string]$Version = "",
    [string]$OutputDir = (Join-Path $PSScriptRoot "out"),
    [string]$CertificatePath = "",
    [string]$CertificatePassword = "",
    [switch]$Unsigned
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = (& git -C (Split-Path -Parent $PSScriptRoot) describe --tags --always 2>$null)
    if ([string]::IsNullOrWhiteSpace($Version)) { $Version = "dev" }
}
Write-Host "Mochi 发布构建 $Version"
$arguments = @{ OutputDir = $OutputDir }
if (-not [string]::IsNullOrWhiteSpace($CertificatePath)) { $arguments.CertificatePath = $CertificatePath }
if (-not [string]::IsNullOrWhiteSpace($CertificatePassword)) { $arguments.CertificatePassword = $CertificatePassword }
if ($Unsigned) { $arguments.Unsigned = $true }
& (Join-Path $PSScriptRoot "package.ps1") @arguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$outFull = [System.IO.Path]::GetFullPath($OutputDir)
Set-Content -Path (Join-Path $outFull "VERSION.txt") -Value $Version -Encoding ascii
Write-Host "发布产物位于 $outFull"
