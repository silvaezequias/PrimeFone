# Baixa a versao mais nova do PrimeFone no GitHub e abre o instalador.
# Uso (PowerShell):
#   irm https://raw.githubusercontent.com/silvaezequias/PrimeFone/main/instalar-online.ps1 | iex

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue'

$url = 'https://github.com/silvaezequias/PrimeFone/releases/latest/download/PrimeFone.zip'
$tmp = Join-Path $env:TEMP ('PrimeFone-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $tmp | Out-Null

Write-Host 'Baixando o PrimeFone...' -ForegroundColor Cyan
Invoke-WebRequest $url -OutFile "$tmp\PrimeFone.zip" -UseBasicParsing
Expand-Archive "$tmp\PrimeFone.zip" $tmp -Force

$instalador = Get-ChildItem $tmp -Recurse -Filter 'Instalar.cmd' | Select-Object -First 1
if (-not $instalador) { throw 'Instalar.cmd nao encontrado no pacote baixado.' }

Write-Host 'Abrindo o instalador (aceite o pedido de administrador)...' -ForegroundColor Cyan
Start-Process $instalador.FullName -Verb RunAs -Wait
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
