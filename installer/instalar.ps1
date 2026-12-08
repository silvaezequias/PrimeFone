# Instala ou remove o PrimeFone neste computador. Rode pelo Instalar.cmd / Desinstalar.cmd.
param([switch]$Remover)

$ErrorActionPreference = 'Stop'
$here      = Split-Path -Parent $MyInvocation.MyCommand.Path
$destino   = Join-Path $env:ProgramFiles 'PrimeFone'
$exe       = Join-Path $destino 'PrimeFone.exe'
$menu      = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\PrimeFone.lnk'
$desktop   = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'PrimeFone.lnk'
$certFile  = Join-Path $here 'PrimeFone-certificado.cer'

function Fechar-PrimeFone {
    Get-Process PrimeFone -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800
}

try {
    if ($Remover) {
        Fechar-PrimeFone
        Remove-Item $menu, $desktop -ErrorAction SilentlyContinue
        Remove-Item $destino -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host 'PrimeFone removido. As configuracoes de cada usuario ficam em %APPDATA%\PrimeFone.' -ForegroundColor Green
        return
    }

    Write-Host 'Instalando o PrimeFone...' -ForegroundColor Cyan

    # 1. Certificado da empresa: faz o Windows confiar na assinatura do PrimeFone.
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $certFile
    foreach ($loja in 'Root', 'TrustedPublisher') {
        $store = New-Object System.Security.Cryptography.X509Certificates.X509Store $loja, 'LocalMachine'
        $store.Open('ReadWrite'); $store.Add($cert); $store.Close()
    }
    Write-Host '  Certificado instalado.'

    # 2. Programa
    Fechar-PrimeFone
    New-Item -ItemType Directory -Force $destino | Out-Null
    Copy-Item (Join-Path $here 'PrimeFone.exe') $exe -Force
    Unblock-File $exe
    $assinatura = Get-AuthenticodeSignature $exe
    if ($assinatura.Status -ne 'Valid') { throw "Assinatura do PrimeFone.exe invalida: $($assinatura.StatusMessage)" }
    Write-Host '  Programa copiado e assinatura conferida.'

    # 3. Atalhos (menu Iniciar e area de trabalho)
    $shell = New-Object -ComObject WScript.Shell
    foreach ($lnk in $menu, $desktop) {
        $s = $shell.CreateShortcut($lnk); $s.TargetPath = $exe; $s.WorkingDirectory = $destino; $s.Save()
    }
    Write-Host '  Atalhos criados.'

    # 4. Abre o PrimeFone como usuario normal (nao como administrador).
    Start-Process explorer.exe $exe
    Write-Host ''
    Write-Host 'Pronto! Entre com o ramal e a senha SIP.' -ForegroundColor Green
}
catch {
    Write-Host ''
    Write-Host "Erro: $($_.Exception.Message)" -ForegroundColor Red
}
