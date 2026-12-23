# Gera o instalador do PrimeFone em instalador\saida a partir do programa ja pronto.
# Uso: powershell -ExecutionPolicy Bypass -File instalador\gerar.ps1 -Programa <PrimeFone.exe> [-Teste]
# Precisa do NSIS 3 (https://nsis.sourceforge.io) ou da variavel MAKENSIS com o caminho do makensis.exe.
# -Teste gera uma copia com outro nome, que nao mexe no PrimeFone instalado.
param([string]$Programa = "$PSScriptRoot\..\dist\PrimeFone.exe", [switch]$Teste)
$ErrorActionPreference = 'Stop'
$Programa = (Resolve-Path $Programa).Path
$v = [version](Get-Item $Programa).VersionInfo.FileVersion
$versao = "$($v.Major).$($v.Minor).$($v.Build)"
$makensis = @($env:MAKENSIS, "${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $makensis) { throw 'NSIS nao encontrado.' }
$saida = Join-Path $PSScriptRoot 'saida'
New-Item -ItemType Directory -Force $saida | Out-Null
$icone = (Resolve-Path "$PSScriptRoot\..\PrimeFone\Assets\app.ico").Path
$t = if ($Teste) { 'Teste' } else { '' }
$opcoes = @("/DNOME=PrimeFone$t", "/DPASTA=PrimeFone$t", "/DEXE=PrimeFone$t.exe", "/DVERSAO=$versao", "/DPROGRAMA=$Programa", "/DICONE=$icone",
  "/DINICIO=PrimeFone$t", '/DINICIO_ARGS=--minimized', "/DSAIDA=$saida\PrimeFone$t-Setup-$versao.exe")
if (-not $Teste) { $opcoes += '/DADMIN' }
& $makensis /V2 /INPUTCHARSET UTF8 @opcoes (Join-Path $PSScriptRoot 'instalador.nsi')
if ($LASTEXITCODE -ne 0) { throw 'Falha ao gerar o instalador.' }
Get-Item "$saida\PrimeFone$t-Setup-$versao.exe" | Select-Object Name, Length
