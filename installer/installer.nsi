; Instalador de CV Belmont's Curse Databook (NSIS 3, por usuario, sin admin)
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

!define APPNAME "Castlevania Tracker"
!define PREVNAME "CV Belmont's Curse Tracker"
!define OLDNAME "CV Belmont's Curse Databook"
!define APPKEY "CVBelmontsCurseDatabook"
!define VERSION "1.1.3"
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

VIProductVersion "1.1.2.0"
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
  ; busca la carpeta del juego en la biblioteca principal de Steam
  ReadRegStr $0 HKCU "Software\Valve\Steam" "SteamPath"
  ${If} $0 == ""
    DetailPrint "Steam no encontrado: copia el mod a mano (ver mod\INSTALAR-MOD.txt)."
    Goto done
  ${EndIf}
  FindFirst $1 $2 "$0\steamapps\common\Castlevania*"
  loop:
    StrCmp $2 "" notfound
    ${If} ${FileExists} "$0\steamapps\common\$2\BepInEx\plugins\*.*"
      CopyFiles /SILENT "$INSTDIR\mod\CVLiveTracker.dll" "$0\steamapps\common\$2\BepInEx\plugins"
      DetailPrint "Mod copiado a $0\steamapps\common\$2\BepInEx\plugins"
      FindClose $1
      Goto done
    ${EndIf}
    FindNext $1 $2
    Goto loop
  notfound:
    FindClose $1
    DetailPrint "No encontré el juego con BepInEx instalado. Instala BepInEx y copia el mod a mano (ver mod\INSTALAR-MOD.txt)."
  done:
SectionEnd

LangString DESC_Main ${LANG_SPANISH} "El programa, la guía completa y los archivos del mod."
LangString DESC_Desktop ${LANG_SPANISH} "Crea un acceso directo en el escritorio."
LangString DESC_Mod ${LANG_SPANISH} "Si el juego ya tiene BepInEx 6 instalado, copia CVLiveTracker.dll a BepInEx\plugins."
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
