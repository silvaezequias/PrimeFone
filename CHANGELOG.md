# Novidades

Formato: [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/), versões [SemVer](https://semver.org/lang/pt-BR/).

## [1.2.0] - 2026-12-23

### Mudou
- Visual novo, preto e branco, igual ao dos outros apps da empresa, com temas claro e escuro. O PrimeFone segue o tema do Windows ao abrir.
- Logo novo.
- Botões maiores e com nome: **Ligar**, **Desligar**, **Atender**, **Recusar**, **Mudo** e **Teclado**.
- O que está ligado (**+55**, **Atender automático**, **Não perturbe**, **Mudo**) aparece preenchido.
- Nos **Registros**, as chamadas perdidas aparecem em negrito e com o ícone preenchido.

### Adicionado
- Instalador `PrimeFone-Setup-1.2.0.exe`, usado pelo NextApps.

## [1.1.0] - 2026-12-08

### Corrigido
- Chamada presa: depois que o outro lado desligava, o PrimeFone ficava "em chamada" e recusava novas ligações ("user agent already has a call"). Agora cada ligação usa uma sessão nova.

### Adicionado
- Botão **+55** no teclado: coloca o 55 sozinho e reconhece quando ele já foi digitado (também troca o 0 do DDD; 0800/0300 ficam como estão). Mostra o número que será discado.
- Aba **Registros**: filtros Todas / Perdidas / Efetuadas / Recebidas, agrupados por dia, com duração e motivo de falha. Clique duplo liga de volta; botão direito copia o número; botão Limpar.
- Indicador de chamada sempre visível: status "Em chamada" no topo e na bandeja; dá para minimizar a tela da chamada e voltar por uma barra verde.
- Botões **Atender automático** e **Não perturbe** ao lado do botão de ligar.

## [1.0.0] - 2026-12-08

### Adicionado
- Primeira versão: ramal Nvoip por SIP/TCP, ligar e receber, mudo, teclado durante a chamada, atendimento automático da discagem do painel, bandeja e início com o Windows.
- Instalador com certificado interno da empresa.
