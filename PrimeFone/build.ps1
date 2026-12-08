# Gera dist\PrimeFone.exe assinado com o certificado interno da empresa.
# Uso: powershell -ExecutionPolicy Bypass -File build.ps1
# Precisa do .NET 8 SDK e do certificado "PrimeFone" em Cert:\CurrentUser\My (criado na primeira versao).

$ErrorActionPreference = 'Stop'
$src  = $PSScriptRoot
$dist = Join-Path (Split-Path $src -Parent) 'dist'
# O WPF falha com caminhos longos: compila numa pasta curta.
$tmp  = Join-Path $env:TEMP 'pfbuild'

Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
robocopy $src $tmp /E /XD bin obj /NFL /NDL /NJH /NJS | Out-Null

dotnet publish "$tmp\PrimeFone.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$tmp\out" -nologo
if ($LASTEXITCODE -ne 0) { throw 'Falha na compilacao.' }

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object Subject -like '*PrimeFone*' | Select-Object -First 1
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item "$tmp\out\PrimeFone.exe" "$dist\PrimeFone.exe" -Force
if (-not $cert) {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    throw "Certificado PrimeFone nao encontrado: $dist\PrimeFone.exe foi gerado SEM assinatura (o instalador vai recusar)."
}
Set-AuthenticodeSignature "$dist\PrimeFone.exe" -Certificate $cert -HashAlgorithm SHA256 `
    -TimestampServer 'http://timestamp.digicert.com' | Out-Null
$sig = Get-AuthenticodeSignature "$dist\PrimeFone.exe"
if (-not $sig.SignerCertificate) { throw 'O executavel nao foi assinado.' }
Export-Certificate -Cert $cert -FilePath "$dist\PrimeFone-certificado.cer" | Out-Null

Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "OK: $dist\PrimeFone.exe assinado por $($sig.SignerCertificate.Subject)" -ForegroundColor Green
