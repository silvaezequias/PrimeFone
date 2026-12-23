<div align="center">

<img src="PrimeFone/Assets/preview.png" width="72" alt="PrimeFone">

# PrimeFone

Telefone (softphone) minimalista para os ramais **Nvoip** da Prime Formulas, para Windows 10/11.

[![Baixar PrimeFone](https://img.shields.io/badge/Baixar-PrimeFone.zip-000000?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/silvaezequias/PrimeFone/releases/latest/download/PrimeFone.zip)
&nbsp;
[![Versão](https://img.shields.io/github/v/release/silvaezequias/PrimeFone?style=for-the-badge&label=vers%C3%A3o&color=5E5E5E)](https://github.com/silvaezequias/PrimeFone/releases/latest)

<img src="docs/teclado.png" width="260" alt="Teclado">&nbsp;&nbsp;<img src="docs/em-chamada.png" width="260" alt="Em chamada">&nbsp;&nbsp;<img src="docs/chamada.png" width="260" alt="Chamada">

</div>

## Instalar

**Opção 1: baixar o zip**

1. Clique em **Baixar PrimeFone.zip** acima.
2. Extraia o zip, abra a pasta `PrimeFone` e dê dois cliques em **`Instalar.cmd`** (aceite o pedido de administrador).
3. O PrimeFone abre sozinho: entre com o **ramal** e a **senha SIP** (painel Nvoip › Usuários).

**Opção 2: pelo NextApps.** Abra o [NextApps](https://github.com/silvaezequias/NextApps), procure **PrimeFone** e clique em **Instalar**.

**Opção 3: um comando.** Abra o PowerShell, cole e dê Enter. Ele baixa a versão mais nova e roda o `Instalar.cmd`:

```powershell
irm https://raw.githubusercontent.com/silvaezequias/PrimeFone/main/instalar-online.ps1 | iex
```

O instalador coloca o certificado da empresa (para o Windows confiar no programa), copia para `C:\Program Files\PrimeFone` e cria os atalhos. Para **atualizar**, rode o instalador da versão nova. Para **remover**, use `Desinstalar.cmd`.

> Só ligam os ramais que estão entre os **4 ativos** da assinatura Nvoip; fora deles as chamadas falham com "Indisponível". A Nvoip exige o **55** antes do número — o botão **+55** do teclado cuida disso.

## Recursos

- Ligar e receber pelo ramal Nvoip (SIP sobre TCP, áudio G.711).
- **+55** automático, que reconhece quando o 55 já foi digitado.
- **Registros** com filtros (perdidas, efetuadas, recebidas), agrupados por dia.
- Indicador de chamada sempre visível; a tela da chamada pode ser minimizada.
- **Atender automático** e **Não perturbe** no teclado.
- Atende sozinho a discagem feita pelo painel da Nvoip (click-to-call).
- Mudo, teclado (DTMF) durante a chamada, bandeja e início com o Windows.
- Temas claro e escuro, conforme o Windows.
- Senha guardada com criptografia do Windows (DPAPI), por usuário.

Problemas: **Ajustes › Abrir pasta de diagnóstico** e envie o `primefone.log` para a T.I.

## Desenvolvimento

Requisitos: Windows, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) e git.

```
PrimeFone/            código (WPF .NET 8, SIPSorcery, NAudio)
  build.ps1           compila e assina → dist\PrimeFone.exe
installer/            Instalar.cmd, Desinstalar.cmd, instalar.ps1, certificado público
release.ps1           publica uma versão nova (tag + Release no GitHub)
instalar-online.ps1   instalação por um comando
instalador/           gera o PrimeFone-Setup-X.Y.Z.exe, usado pelo NextApps
```

### Publicar uma versão

1. Escreva as novidades no [`CHANGELOG.md`](CHANGELOG.md), numa seção `## [X.Y.Z] - data`.
2. Rode:
   ```powershell
   powershell -ExecutionPolicy Bypass -File release.ps1 -Versao X.Y.Z
   ```
   O script ajusta a versão, compila, assina, monta o `PrimeFone.zip`, faz commit e tag `vX.Y.Z` e envia ao GitHub. Com o [GitHub CLI](https://cli.github.com/) logado, cria a Release sozinho; sem ele, abre a página da Release preenchida — é só arrastar o `PrimeFone.zip` e publicar. O link **Baixar** sempre aponta para a Release mais nova.

Versões seguem [SemVer](https://semver.org/lang/pt-BR/): correção → `1.1.1`, recurso novo → `1.2.0`.

A assinatura usa o certificado interno **"Prime Formulas - PrimeFone"**, que fica só no computador da T.I. (a chave privada não está neste repositório). Sem ele, o `build.ps1` compila mas não assina, e o instalador recusa o programa.

## Licença

[MIT](LICENSE)
