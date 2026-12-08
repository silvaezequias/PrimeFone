# Publica uma versao nova do PrimeFone no GitHub.
#
#   powershell -ExecutionPolicy Bypass -File release.ps1 -Versao 1.2.0
#
# Antes: escreva as novidades da versao no CHANGELOG.md, numa secao "## [1.2.0] - AAAA-MM-DD".
# O script: ajusta a versao no projeto, compila e assina (precisa do certificado PrimeFone
# deste computador), monta o PrimeFone.zip, faz commit + tag vX.Y.Z, envia ao GitHub e cria a Release.
# Precisa de: .NET 8 SDK e git. O GitHub CLI (gh) e opcional: com ele a Release e criada sozinha.

param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Versao,
    [switch]$SemPublicar   # so gera o zip em dist\, sem commit/tag/release
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$tag  = "v$Versao"
Set-Location $root

function Run($cmd) { & $cmd[0] $cmd[1..($cmd.Length - 1)]; if ($LASTEXITCODE -ne 0) { throw "Falhou: $($cmd -join ' ')" } }

# 1. Conferencias
$notas = (Get-Content CHANGELOG.md -Raw -Encoding UTF8) -split '(?m)^## ' |
    Where-Object { $_ -match "^\[$([regex]::Escape($Versao))\]" } | Select-Object -First 1
if (-not $notas) { throw "Escreva a secao '## [$Versao]' no CHANGELOG.md antes de publicar." }
$notas = ($notas -split "`n", 2)[1].Trim()

if (-not $SemPublicar) {
    if (git tag --list $tag) { throw "A tag $tag ja existe." }
    if ((git branch --show-current) -ne 'main') { throw 'Publique a partir da branch main.' }
}
# Com o GitHub CLI logado a Release sai sozinha; sem ele, o script abre a pagina da Release no navegador.
$temGh = [bool](Get-Command gh -ErrorAction SilentlyContinue)
if ($temGh) { gh auth status *> $null; $temGh = $LASTEXITCODE -eq 0 }

# 2. Versao no projeto
$csproj = Join-Path $root 'PrimeFone\PrimeFone.csproj'
$xml = [IO.File]::ReadAllText($csproj)
$xml = [regex]::Replace($xml, '<Version>[^<]*</Version>', "<Version>$Versao</Version>")
[IO.File]::WriteAllText($csproj, $xml, (New-Object Text.UTF8Encoding $false))

# 3. Compila e assina
& (Join-Path $root 'PrimeFone\build.ps1')

# 4. Pacote: PrimeFone.zip com a pasta PrimeFone\ (programa + instalador)
$dist   = Join-Path $root 'dist'
$pacote = Join-Path $dist 'pacote\PrimeFone'
Remove-Item (Join-Path $dist 'pacote') -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $pacote | Out-Null
Copy-Item (Join-Path $dist 'PrimeFone.exe') $pacote
Copy-Item (Join-Path $root 'installer\*') $pacote
$zip = Join-Path $dist 'PrimeFone.zip'
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive $pacote $zip
Write-Host "Pacote: $zip" -ForegroundColor Green
if ($SemPublicar) { return }

# 5. Commit, tag e Release
Run @('git', 'add', '-A')
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) { Run @('git', 'commit', '-m', "Versao $Versao") }
Run @('git', 'tag', '-a', $tag, '-m', "PrimeFone $Versao")
Run @('git', 'push', 'origin', 'main', '--follow-tags')

$notasArquivo = Join-Path $dist 'notas.md'
[IO.File]::WriteAllText($notasArquivo, $notas, (New-Object Text.UTF8Encoding $false))
if ($temGh) {
    Run @('gh', 'release', 'create', $tag, $zip, '--title', "PrimeFone $Versao", '--notes-file', $notasArquivo, '--latest')
    Write-Host "Release $tag publicada." -ForegroundColor Green
    return
}

# Sem gh: abre a Release ja preenchida; falta so arrastar o PrimeFone.zip e clicar em Publish.
Set-Clipboard -Value $notas
$titulo = [uri]::EscapeDataString("PrimeFone $Versao")
Start-Process "https://github.com/silvaezequias/PrimeFone/releases/new?tag=$tag&title=$titulo"
Start-Process explorer.exe "/select,`"$zip`""
Write-Host ''
Write-Host "Tag $tag enviada. No navegador:" -ForegroundColor Green
Write-Host '  1. Cole as notas (Ctrl+V) - ja estao na area de transferencia.'
Write-Host '  2. Arraste o PrimeFone.zip (pasta aberta) para a area de anexos.'
Write-Host '  3. Clique em "Publish release".'
