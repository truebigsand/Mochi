param(
    [string]$OutputDir = (Join-Path $PSScriptRoot "out"),
    [string]$CertificatePath = "",
    [string]$CertificatePassword = "",
    [string]$CertificateSubject = "CN=truebigsand",
    [string]$Version = "",
    [switch]$Unsigned,
    [switch]$SkipZip,
    [switch]$SkipMsix
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repo "src\Mochi.App\Mochi.App.csproj"
$manifestPath = Join-Path $repo "src\Mochi.App\Package.appxmanifest"
$outFull = [System.IO.Path]::GetFullPath($OutputDir)
New-Item -ItemType Directory -Force -Path $outFull | Out-Null
$artifacts = [System.Collections.Generic.List[string]]::new()

function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') 失败（exit $LASTEXITCODE）" }
}

function Resolve-PackageVersion {
    param([string]$InputVersion)
    if ([string]::IsNullOrWhiteSpace($InputVersion)) {
        return @{ Display = "1.0.0.0"; Numeric = "1.0.0.0" }
    }

    $trimmed = $InputVersion.Trim()
    if ($trimmed -notmatch '^v?(\d+)\.(\d+)\.(\d+)(?:\.(\d+))?$') {
        throw "版本号格式无效：$InputVersion（应为 x.y.z 或 x.y.z.w，可带前缀 v）"
    }

    $revision = if ($Matches[4]) { $Matches[4] } else { "0" }
    $numeric = "$($Matches[1]).$($Matches[2]).$($Matches[3]).$revision"
    return @{ Display = $trimmed; Numeric = $numeric }
}

function Resolve-SignTool {
    $candidates = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
        Sort-Object -Descending -Property {
            if ($_.FullName -match '\\bin\\(\d+\.\d+\.\d+\.\d+)\\') { [version]$Matches[1] } else { [version]"0.0.0.0" }
        }
    return $candidates | Select-Object -First 1
}

function Load-CertificateForExport {
    param([string]$Path, [string]$Password)
    $loaderType = [type]::GetType("System.Security.Cryptography.X509Certificates.X509CertificateLoader, System.Security.Cryptography", $false)
    if ($null -ne $loaderType) {
        return [System.Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile($Path, $Password)
    }

    return [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($Path, $Password)
}

$resolvedVersion = Resolve-PackageVersion $Version
$displayVersion = $resolvedVersion.Display
$msixVersion = $resolvedVersion.Numeric
Write-Host "== 目标版本：$displayVersion（MSIX：$msixVersion）"

$originalManifestBytes = [System.IO.File]::ReadAllBytes($manifestPath)
$manifestModified = $false
try {
    $manifestXml = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8)
    $updatedXml = [regex]::Replace(
        $manifestXml,
        '(<Identity\b[^>]*\bVersion=")[^"]+(")',
        { param($m) "$($m.Groups[1].Value)$msixVersion$($m.Groups[2].Value)" },
        1)
    if ($updatedXml -ne $manifestXml) {
        [System.IO.File]::WriteAllText($manifestPath, $updatedXml, [System.Text.UTF8Encoding]::new($false))
        $manifestModified = $true
    }

    if (-not $SkipZip) {
        Write-Host "== 构建绿色版（self-contained，无打包）..."
        $expectedDir = Join-Path $repo "src\Mochi.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64"
        if (Test-Path $expectedDir) { Remove-Item -Recurse -Force $expectedDir }
        Invoke-DotNet @("build", $appProject, "-c", "Release", "-p:Platform=x64", "-p:WindowsPackageType=None",
            "-p:Version=$msixVersion", "-p:DebugType=None", "-p:DebugSymbols=false")
        # WinUI 的 PRI 与 XBF 由 build 生成；dotnet publish 会漏掉它们，所以直接复制 build 输出目录。
        if ((Test-Path (Join-Path $expectedDir "Mochi.exe")) -and (Test-Path (Join-Path $expectedDir "Mochi.pri"))) {
            $builtDir = $expectedDir
        }
        else {
            $buildRoot = Join-Path $repo "src\Mochi.App\bin\x64\Release"
            $builtExe = Get-ChildItem $buildRoot -Recurse -Filter Mochi.exe -File -ErrorAction SilentlyContinue |
                Where-Object { Test-Path (Join-Path $_.DirectoryName "Mochi.pri") } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($null -eq $builtExe) { throw "没有找到可打包的绿色版输出（$expectedDir）" }
            $builtDir = $builtExe.DirectoryName
        }

        $publishDir = Join-Path $outFull "publish"
        if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
        Copy-Item -Recurse -Path $builtDir -Destination $publishDir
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
            "-p:Version=$msixVersion", "-p:AppxPackageSigningEnabled=false", "-p:AppxSymbolPackageEnabled=false",
            "-p:WindowsAppSDKSelfContained=true", "-p:SelfContained=true", "-p:PublishTrimmed=false")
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
            elseif ([string]::IsNullOrWhiteSpace($CertificatePassword) -and -not [string]::IsNullOrWhiteSpace($env:MOCHI_PFX_PASSWORD)) {
                $CertificatePassword = $env:MOCHI_PFX_PASSWORD
            }

            $signtool = Resolve-SignTool
            if ($null -eq $signtool) { throw "找不到 signtool.exe，请安装 Windows SDK，或使用 -Unsigned" }

            $cerPath = Join-Path $outFull "Mochi-Dev.cer"
            $tempCertificate = $null
            $publicCert = $null
            try {
                if ([string]::IsNullOrWhiteSpace($CertificatePath)) {
                    Write-Host "未提供签名证书，生成一次性开发证书（$CertificateSubject）..."
                    $tempCertificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject $CertificateSubject -KeyUsage DigitalSignature -CertStoreLocation "Cert:\CurrentUser\My" -FriendlyName "Mochi Package" -NotAfter (Get-Date).AddYears(2) -KeyExportPolicy NonExportable
                    & $signtool.FullName sign /fd SHA256 /s My /sha1 $tempCertificate.Thumbprint $msixPath
                    if ($LASTEXITCODE -ne 0) { throw "signtool 签名失败（exit $LASTEXITCODE）" }
                    [System.IO.File]::WriteAllBytes($cerPath, $tempCertificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
                }
                else {
                    if (-not (Test-Path $CertificatePath)) { throw "找不到签名证书：$CertificatePath" }
                    $signArgs = @("sign", "/fd", "SHA256", "/f", $CertificatePath)
                    if (-not [string]::IsNullOrEmpty($CertificatePassword)) {
                        $signArgs += @("/p", $CertificatePassword)
                    }

                    $signArgs += $msixPath
                    & $signtool.FullName @signArgs
                    if ($LASTEXITCODE -ne 0) { throw "signtool 签名失败（exit $LASTEXITCODE）" }
                    $publicCert = Load-CertificateForExport -Path $CertificatePath -Password $CertificatePassword
                    [System.IO.File]::WriteAllBytes($cerPath, $publicCert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
                }

                & $signtool.FullName verify /pa /all $msixPath | Out-Null
                if ($LASTEXITCODE -eq 0) {
                    Write-Host "签名校验：通过（系统信任链有效）"
                }
                else {
                    $sig = Get-AuthenticodeSignature -FilePath $msixPath
                    if ($sig.Status -eq "NotSigned" -or $sig.Status -eq "HashMismatch") {
                        throw "MSIX 签名校验失败：$($sig.Status) - $($sig.StatusMessage)"
                    }
                    Write-Host "签名校验：已签名（状态：$($sig.Status)，自签名证书需导入后方可被系统信任）"
                }
            }
            finally {
                if ($null -ne $publicCert) { $publicCert.Dispose() }
                if ($null -ne $tempCertificate) {
                    $thumbprint = $tempCertificate.Thumbprint
                    $tempCertificate.Dispose()
                    if (-not [string]::IsNullOrEmpty($thumbprint)) {
                        Remove-Item "Cert:\CurrentUser\My\$thumbprint" -ErrorAction SilentlyContinue
                    }
                }
            }

            $artifacts.Add($msixPath)
            $artifacts.Add($cerPath)
            Write-Host "MSIX 已签名：$msixPath"
            Write-Host "配套公开证书：$cerPath"
        }
    }
}
finally {
    if ($manifestModified) {
        [System.IO.File]::WriteAllBytes($manifestPath, $originalManifestBytes)
    }
}

$versionPath = Join-Path $outFull "VERSION.txt"
Set-Content -Path $versionPath -Value $displayVersion -Encoding ascii
$artifacts.Add($versionPath)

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
