# 开发签名证书

- `Mochi-Dev.cer`：公开证书（`CN=truebigsand`，与 `src/Mochi.App/Package.appxmanifest` 的 Publisher 一致），可随本机构建的 MSIX 一起分发。
- `Mochi-Dev.pfx`：对应私钥，**不提交**（`.gitignore` 已忽略 `*.pfx`）。仅在本地保留，用于给 MSIX 签名。

`scripts/package.ps1` 在未显式指定证书时会生成一次性自签证书并在 `scripts/out/` 中输出配套的 `Mochi-Dev.cer`；指定 `-CertificatePath` / `-CertificatePassword`，或设置环境变量 `MOCHI_PFX_PASSWORD` 使用本目录的 PFX 时，会复用已有证书。

GitHub Release 工作流通过仓库 Secrets `MOCHI_PFX_BASE64`（PFX 文件 Base64）与 `MOCHI_PFX_PASSWORD` 配置签名；未配置时按计划产出未签名 MSIX 并在 Release 说明中标注。
