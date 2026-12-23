; Instalador do PrimeFone. Gere com: powershell -ExecutionPolicy Bypass -File instalador\gerar.ps1
; /S instala sem perguntas (usado pelo NextApps). Os dados de cada usuario nunca sao apagados.
Unicode true
!include LogicLib.nsh
!include FileFunc.nsh

!ifdef ADMIN
  RequestExecutionLevel admin
  InstallDir "$PROGRAMFILES64\${PASTA}"
  !define RAIZ HKLM
!else
  RequestExecutionLevel user
  InstallDir "$LOCALAPPDATA\Programs\${PASTA}"
  !define RAIZ HKCU
!endif
!define CHAVE "Software\Microsoft\Windows\CurrentVersion\Uninstall\${PASTA}"

Name "${NOME}"
OutFile "${SAIDA}"
Icon "${ICONE}"
UninstallIcon "${ICONE}"
SetCompressor /SOLID lzma
LoadLanguageFile "${NSISDIR}\Contrib\Language files\PortugueseBR.nlf"
VIProductVersion "${VERSAO}.0"
VIAddVersionKey "ProductName" "${NOME}"
VIAddVersionKey "FileDescription" "Instalador do ${NOME}"
VIAddVersionKey "FileVersion" "${VERSAO}"
VIAddVersionKey "ProductVersion" "${VERSAO}"
VIAddVersionKey "CompanyName" "Magistral Prime Fórmulas"
VIAddVersionKey "LegalCopyright" "Magistral Prime Fórmulas"
AutoCloseWindow true
ShowInstDetails nevershow
ShowUninstDetails nevershow
Page instfiles
UninstPage uninstConfirm
UninstPage instfiles

Var Aberto

!macro Contexto
  SetRegView 64
  !ifdef ADMIN
    SetShellVarContext all
  !else
    SetShellVarContext current
  !endif
!macroend

Section
  !insertmacro Contexto
  ; 0 = estava aberto e foi fechado; nesse caso e reaberto no fim.
  nsExec::Exec 'taskkill /F /IM "${EXE}"'
  Pop $Aberto
  SetOutPath "$INSTDIR"
  SetOverwrite try
  StrCpy $1 0
  ${Do}
    ClearErrors
    File "/oname=${EXE}" "${PROGRAMA}"
    ${IfNot} ${Errors}
      ${ExitDo}
    ${EndIf}
    IntOp $1 $1 + 1
    ${If} $1 > 20
      MessageBox MB_ICONSTOP "Não foi possível substituir o ${NOME}. Feche o programa e tente de novo." /SD IDOK
      SetErrorLevel 2
      Quit
    ${EndIf}
    Sleep 500
  ${Loop}
  WriteUninstaller "$INSTDIR\Desinstalar.exe"
  CreateShortCut "$SMPROGRAMS\${NOME}.lnk" "$INSTDIR\${EXE}"
  CreateShortCut "$DESKTOP\${NOME}.lnk" "$INSTDIR\${EXE}"
  WriteRegStr ${RAIZ} "${CHAVE}" "DisplayName" "${NOME}"
  WriteRegStr ${RAIZ} "${CHAVE}" "DisplayVersion" "${VERSAO}"
  WriteRegStr ${RAIZ} "${CHAVE}" "Publisher" "Magistral Prime Fórmulas"
  WriteRegStr ${RAIZ} "${CHAVE}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr ${RAIZ} "${CHAVE}" "InstallLocation" "$INSTDIR"
  WriteRegStr ${RAIZ} "${CHAVE}" "UninstallString" '"$INSTDIR\Desinstalar.exe"'
  WriteRegStr ${RAIZ} "${CHAVE}" "QuietUninstallString" '"$INSTDIR\Desinstalar.exe" /S'
  WriteRegDWORD ${RAIZ} "${CHAVE}" "NoModify" 1
  WriteRegDWORD ${RAIZ} "${CHAVE}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD ${RAIZ} "${CHAVE}" "EstimatedSize" $0
SectionEnd

; Abre pelo Explorer para o programa nao herdar a permissao de administrador.
Function .onInstSuccess
  ${If} ${Silent}
  ${AndIf} $Aberto != 0
    Return
  ${EndIf}
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${EXE}"'
FunctionEnd

Section "Uninstall"
  !insertmacro Contexto
  nsExec::Exec 'taskkill /F /IM "${EXE}"'
  Pop $0
  Sleep 800
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${INICIO}"
  ${If} $0 == '"$INSTDIR\${EXE}" ${INICIO_ARGS}'
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${INICIO}"
  ${EndIf}
  Delete "$INSTDIR\${EXE}"
  Delete "$INSTDIR\${EXE}.old"
  Delete "$INSTDIR\Desinstalar.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\${NOME}.lnk"
  Delete "$DESKTOP\${NOME}.lnk"
  DeleteRegKey ${RAIZ} "${CHAVE}"
SectionEnd
