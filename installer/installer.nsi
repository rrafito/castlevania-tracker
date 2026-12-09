; Instalador de CV Belmont's Curse Databook (NSIS 3, por usuario, sin admin)
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "Sections.nsh"

Var GameDir

!define APPNAME "Castlevania Tracker"
!define PREVNAME "CV Belmont's Curse Tracker"
!define OLDNAME "CV Belmont's Curse Databook"
!define APPKEY "CVBelmontsCurseDatabook"
!define VERSION "1.1.10"
!define EXE "CVTracker.exe"
!define OLDEXE "CVDatabook.exe"
!define STAGE "stage"

Name "${APPNAME}"
OutFile "out\Castlevania-Tracker-Setup-${VERSION}.exe"
InstallDir "$LOCALAPPDATA\Programs\CV Belmont's Curse Tracker"
InstallDirRegKey HKCU "Software\${APPKEY}" "InstallDir"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText "${APPNAME} ${VERSION}"

VIProductVersion "1.1.10.0"
VIAddVersionKey "ProductName" "${APPNAME}"
VIAddVersionKey "FileDescription" "Instalador de ${APPNAME}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Contenido del juego: sus dueños. Guía: atma.gg"

!define MUI_ICON "${STAGE}\app.ico"
!define MUI_UNICON "${STAGE}\app.ico"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_SMALLDESC
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Abrir el tracker ahora"
!define MUI_FINISHPAGE_SHOWREADME "$INSTDIR\mod\INSTALAR-MOD.txt"
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Ver cómo instalar el mod de ubicación en vivo"
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
; carpeta del juego (solo si se marcó copiar el mod)
!define MUI_PAGE_HEADER_TEXT "Carpeta del juego"
!define MUI_PAGE_HEADER_SUBTEXT "¿Dónde está instalado Castlevania: Belmont's Curse?"
!define MUI_DIRECTORYPAGE_TEXT_TOP "Escoge la carpeta del juego (la que tiene el .exe del juego y la carpeta BepInEx). El mod CVLiveTracker.dll se copiará en BepInEx\plugins y reemplazará la versión anterior.$\r$\n$\r$\nSi no tienes BepInEx instalado todavía, desmarca esa opción en la pantalla anterior."
!define MUI_DIRECTORYPAGE_TEXT_DESTINATION "Carpeta del juego"
!define MUI_DIRECTORYPAGE_VARIABLE $GameDir
!define MUI_PAGE_CUSTOMFUNCTION_PRE GamePagePre
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE GamePageLeave
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Spanish"

Function CloseRunning
  nsExec::Exec 'taskkill /IM "${EXE}" /F'
  Pop $0
  nsExec::Exec 'taskkill /IM "${OLDEXE}" /F'
  Pop $0
  Sleep 400
FunctionEnd

Function un.CloseRunning
  nsExec::Exec 'taskkill /IM "${EXE}" /F'
  Pop $0
  Sleep 400
FunctionEnd

Section "Databook (requerido)" SecMain
  SectionIn RO
  Call CloseRunning
  SetOutPath "$INSTDIR"
  ; reemplaza la versión anterior del sitio sin dejar archivos viejos
  RMDir /r "$INSTDIR\site"
  File "${STAGE}\${EXE}"
  File /nonfatal "${STAGE}\WebView2Loader.dll"
  ; limpia la versión anterior (Databook con navegador)
  Delete "$INSTDIR\${OLDEXE}"
  Delete "$DESKTOP\${OLDNAME}.lnk"
  RMDir /r "$SMPROGRAMS\${OLDNAME}"
  Delete "$DESKTOP\${PREVNAME}.lnk"
  RMDir /r "$SMPROGRAMS\${PREVNAME}"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${APPKEY}"
  File "${STAGE}\app.ico"
  File "${STAGE}\LEEME.txt"
  SetOutPath "$INSTDIR\site"
  File /r "${STAGE}\site\*.*"
  SetOutPath "$INSTDIR\mod"
  File /r "${STAGE}\mod\*.*"
  SetOutPath "$INSTDIR"

  CreateDirectory "$SMPROGRAMS\${APPNAME}"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\app.ico"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Instalar mod de ubicación en vivo.lnk" "$INSTDIR\mod\INSTALAR-MOD.txt"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Léeme.lnk" "$INSTDIR\LEEME.txt"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Desinstalar.lnk" "$INSTDIR\Uninstall.exe"

  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\${APPKEY}" "InstallDir" "$INSTDIR"
  !define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPKEY}"
  WriteRegStr HKCU "${UNKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNKEY}" "Publisher" "CV Databook (uso personal)"
  WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\app.ico"
  WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNKEY}" "EstimatedSize" "$0"
SectionEnd

Section "Acceso directo en el escritorio" SecDesktop
  CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\app.ico"
SectionEnd



Section "Copiar el mod al juego (si ya tiene BepInEx)" SecMod
  ${If} $GameDir == ""
    DetailPrint "No se escogió la carpeta del juego: copia el mod a mano (ver mod\INSTALAR-MOD.txt)."
    Goto done
  ${EndIf}
  CreateDirectory "$GameDir\BepInEx\plugins"
  ClearErrors
  CopyFiles /SILENT "$INSTDIR\mod\CVLiveTracker.dll" "$GameDir\BepInEx\plugins"
  ${If} ${Errors}
    DetailPrint "No se pudo copiar el mod (¿el juego está abierto?). Cierra el juego y vuelve a instalar."
    MessageBox MB_ICONEXCLAMATION "No se pudo copiar el mod a:$\r$\n$GameDir\BepInEx\plugins$\r$\n$\r$\nCierra el juego y vuelve a correr el instalador."
  ${Else}
    DetailPrint "Mod copiado a $GameDir\BepInEx\plugins"
    WriteRegStr HKCU "Software\${APPKEY}" "GameDir" "$GameDir"
  ${EndIf}
  done:
SectionEnd

; ---------- carpeta del juego ----------
Function .onInit
  ; 1) la que escogiste la vez pasada
  ReadRegStr $GameDir HKCU "Software\${APPKEY}" "GameDir"
  ${If} $GameDir != ""
  ${AndIf} ${FileExists} "$GameDir\BepInEx\*.*"
    Return
  ${EndIf}
  StrCpy $GameDir ""
  ; 2) la biblioteca principal de Steam
  ReadRegStr $0 HKCU "Software\Valve\Steam" "SteamPath"
  ${If} $0 != ""
    FindFirst $1 $2 "$0\steamapps\common\Castlevania*"
    ${DoWhile} $2 != ""
      ${If} ${FileExists} "$0\steamapps\common\$2\BepInEx\*.*"
        StrCpy $GameDir "$0\steamapps\common\$2"
        ${Break}
      ${EndIf}
      FindNext $1 $2
    ${Loop}
    FindClose $1
  ${EndIf}
FunctionEnd

Function GamePagePre
  ${IfNot} ${SectionIsSelected} ${SecMod}
    Abort ; no se muestra si no vas a copiar el mod
  ${EndIf}
FunctionEnd

Function GamePageLeave
  ; si escogiste BepInEx o plugins por error, se sube a la carpeta del juego
  ${GetFileName} "$GameDir" $0
  ${If} $0 == "plugins"
    ${GetParent} "$GameDir" $GameDir
    ${GetFileName} "$GameDir" $0
  ${EndIf}
  ${If} $0 == "BepInEx"
    ${GetParent} "$GameDir" $GameDir
  ${EndIf}
  ${IfNot} ${FileExists} "$GameDir\GameAssembly.dll"
    MessageBox MB_ICONEXCLAMATION "Esa carpeta no parece ser la del juego (no tiene GameAssembly.dll).$\r$\n$\r$\nEscoge la carpeta donde está el .exe de Castlevania: Belmont's Curse."
    Abort
  ${EndIf}
  ${IfNot} ${FileExists} "$GameDir\BepInEx\*.*"
    MessageBox MB_ICONEXCLAMATION|MB_YESNO "Esa carpeta no tiene BepInEx instalado, así que el mod no va a cargar todavía.$\r$\n$\r$\n¿Copiar el mod de todas formas?" IDYES +2
    Abort
  ${EndIf}
FunctionEnd

LangString DESC_Main ${LANG_SPANISH} "El programa, la guía completa y los archivos del mod."
LangString DESC_Desktop ${LANG_SPANISH} "Crea un acceso directo en el escritorio."
LangString DESC_Mod ${LANG_SPANISH} "Copia CVLiveTracker.dll a BepInEx\plugins del juego. Te deja escoger la carpeta del juego (sirve si está en D:, otra biblioteca de Steam, etc.)."
!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} $(DESC_Main)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} $(DESC_Desktop)
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMod} $(DESC_Mod)
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  Call un.CloseRunning
  Delete "$DESKTOP\${APPNAME}.lnk"
  RMDir /r "$SMPROGRAMS\${APPNAME}"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${APPKEY}"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPKEY}"
  DeleteRegKey HKCU "Software\${APPKEY}"
  RMDir /r "$INSTDIR\site"
  RMDir /r "$INSTDIR\mod"
  Delete "$INSTDIR\${EXE}"
  Delete "$INSTDIR\WebView2Loader.dll"
  Delete "$INSTDIR\${OLDEXE}"
  Delete "$INSTDIR\app.ico"
  Delete "$INSTDIR\LEEME.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  ; el mod copiado al juego y tu progreso del navegador no se tocan
SectionEnd
