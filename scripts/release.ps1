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

$packageVersion = if ($displayVersion.Trim() -match '^v?\d+\.\d+\.\d+(?:\.\d+)?$') { $displayVersion.Trim() } else { "" }

Write-Host "Mochi 发布构建 $displayVersion"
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
if ([string]::IsNullOrWhiteSpace($packageVersion)) {
    $versionPath = Join-Path $outFull "VERSION.txt"
    Set-Content -Path $versionPath -Value $displayVersion -Encoding ascii
    $shaPath = Join-Path $outFull "SHA256SUMS.txt"
    if (Test-Path $shaPath) {
        $existing = @(Get-Content $shaPath | Where-Object { $_ -notmatch '\s+VERSION\.txt$' })
        $hash = (Get-FileHash -Algorithm SHA256 -Path $versionPath).Hash.ToLowerInvariant()
        $existing += "$hash  VERSION.txt"
        Set-Content -Path $shaPath -Value $existing -Encoding ascii
    }
}
Write-Host "发布产物位于 $outFull"
