param(
    [string]$OutputDir = (Join-Path $PSScriptRoot "out"),
    [string]$CertificatePath = "",
    [string]$CertificatePassword = "",
    [switch]$Unsigned,
    [switch]$SkipZip,
    [switch]$SkipMsix
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repo "src\Mochi.App\Mochi.App.csproj"
$outFull = [System.IO.Path]::GetFullPath($OutputDir)
New-Item -ItemType Directory -Force -Path $outFull | Out-Null
$artifacts = [System.Collections.Generic.List[string]]::new()

function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') 失败（exit $LASTEXITCODE）" }
}

if (-not $SkipZip) {
    Write-Host "== 构建绿色版（self-contained，无打包）..."
    Invoke-DotNet @("build", $appProject, "-c", "Release", "-p:Platform=x64", "-p:WindowsPackageType=None", "-p:EnableMsixTooling=false",
        "-p:WindowsAppSDKSelfContained=true", "-p:SelfContained=true", "-p:PublishTrimmed=false", "-p:DebugType=None", "-p:DebugSymbols=false")
    # WinUI 的 PRI 与 XBF 由 build 生成；dotnet publish 会漏掉它们，所以直接复制 build 输出目录。
    $buildRoot = Join-Path $repo "src\Mochi.App\bin\x64\Release"
    $builtExe = Get-ChildItem $buildRoot -Recurse -Filter Mochi.exe -File -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.DirectoryName "Mochi.pri") } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $builtExe) { throw "没有找到可打包的绿色版输出（$buildRoot）" }
    $publishDir = Join-Path $outFull "publish"
    if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
    Copy-Item -Recurse -Path $builtExe.DirectoryName -Destination $publishDir
    Get-ChildItem $publishDir -Filter *.pdb -File -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
    $zipPath = Join-Path $outFull "Mochi-win-x64.zip"
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
    $artifacts.Add($zipPath)
    Write-Host "绿色版：$zipPath"
}

if (-not $SkipMsix) {
    Write-Host "== 构建 MSIX..."
    $appPackages = Join-Path $repo "src\Mochi.App\AppPackages"
    if (Test-Path $appPackages) { Remove-Item -Recurse -Force $appPackages }
    Invoke-DotNet @("build", $appProject, "-c", "Release", "-p:Platform=x64", "-p:GenerateAppxPackageOnBuild=true",
        "-p:AppxPackageSigningEnabled=false", "-p:AppxSymbolPackageEnabled=false", "-p:WindowsAppSDKSelfContained=true", "-p:SelfContained=true", "-p:PublishTrimmed=false")
    $msixSource = Get-ChildItem $appPackages -Recurse -Filter *.msix -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $msixSource) { throw "没有找到生成的 MSIX（$appPackages）" }
    $msixPath = Join-Path $outFull "Mochi.msix"
    Copy-Item -Force $msixSource.FullName $msixPath

    if ($Unsigned) {
        Write-Host "未签名 MSIX：$msixPath（安装前需要签名并由系统信任证书）"
        $artifacts.Add($msixPath)
    }
    else {
        if ([string]::IsNullOrWhiteSpace($CertificatePath)) {
            $defaultPfx = Join-Path $PSScriptRoot "certs\Mochi-Dev.pfx"
            if ((Test-Path $defaultPfx) -and -not [string]::IsNullOrWhiteSpace($env:MOCHI_PFX_PASSWORD)) {
                $CertificatePath = $defaultPfx
                $CertificatePassword = $env:MOCHI_PFX_PASSWORD
            }
        }

        $tempCertificate = $null
        if ([string]::IsNullOrWhiteSpace($CertificatePath)) {
            Write-Host "未提供签名证书，生成一次性开发证书（CN=truebigsand）..."
            $password = [Guid]::NewGuid().ToString("N") + "!Aa1"
            $certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=truebigsand" -KeyUsage DigitalSignature -CertStoreLocation "Cert:\CurrentUser\My" -FriendlyName "Mochi Package" -NotAfter (Get-Date).AddYears(2) -KeyExportPolicy Exportable
            $secure = ConvertTo-SecureString -String $password -Force -AsPlainText
            $CertificatePath = Join-Path $outFull "Mochi-Dev.pfx"
            $tempCertificate = $certificate
            Export-PfxCertificate -Cert $certificate -FilePath $CertificatePath -Password $secure | Out-Null
            $CertificatePassword = $password
        }

        if (-not (Test-Path $CertificatePath)) { throw "找不到签名证书：$CertificatePath" }
        $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\x64\\signtool\.exe$" } | Sort-Object FullName -Descending | Select-Object -First 1
        if ($null -eq $signtool) { throw "找不到 signtool.exe，请安装 Windows SDK，或使用 -Unsigned" }
        & $signtool.FullName sign /fd SHA256 /f $CertificatePath /p $CertificatePassword $msixPath
        if ($LASTEXITCODE -ne 0) { throw "signtool 签名失败（exit $LASTEXITCODE）" }

        $publicCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($CertificatePath, $CertificatePassword)
        $cerPath = Join-Path $outFull "Mochi-Dev.cer"
        [System.IO.File]::WriteAllBytes($cerPath, $publicCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
        $publicCert.Dispose()
        $artifacts.Add($msixPath)
        $artifacts.Add($cerPath)
        if ($null -ne $tempCertificate) {
            Remove-Item -Force $CertificatePath -ErrorAction SilentlyContinue
            Remove-Item "Cert:\CurrentUser\My\$($tempCertificate.Thumbprint)" -ErrorAction SilentlyContinue
        }
        Write-Host "MSIX 已签名：$msixPath"
        Write-Host "配套公开证书：$cerPath"
    }
}

$hashLines = foreach ($artifact in $artifacts) {
    $hash = (Get-FileHash -Algorithm SHA256 -Path $artifact).Hash.ToLowerInvariant()
    "$hash  $(Split-Path -Leaf $artifact)"
}
if ($hashLines.Count -gt 0) {
    $shaPath = Join-Path $outFull "SHA256SUMS.txt"
    Set-Content -Path $shaPath -Value $hashLines -Encoding ascii
    Write-Host "校验文件：$shaPath"
}
Write-Host "输出目录：$outFull"