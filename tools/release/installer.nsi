; Installer of Сполох (Spolokh) (Windows, NSIS 3). Built by build.sh:
;   makensis -INPUTCHARSET UTF8 -DVERSION=0.1.0 -DSOURCE=<folder of the game> -DOUTPUT=<setup.exe> installer.nsi
; For one user, so Windows asks for no administrator. Looks like the game: parchment and wood (art/, made by art.py).

Unicode true
SetCompressor /SOLID lzma
ManifestSupportedOS all

!define NAME "Сполох"
; Folders in Latin letters: some programs still stumble over others.
!define FOLDER "Spolokh"
!define REMOVAL "Видалити гру «${NAME}»" ; its shortcut in the Start menu
!define EXE "Spolokh.exe"
!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\Spolokh"
!define PARCHMENT E3D2A8
!define INK 35251A
!define WOODTEXT F4E8CB
!define WOOD 6F4D30

Name "${NAME}"
OutFile "${OUTPUT}"
RequestExecutionLevel user
; Choosing another folder, NSIS adds the last part itself: the game always has a folder of its own.
InstallDir "$LOCALAPPDATA\Programs\${FOLDER}"
InstallDirRegKey HKCU "${UNINSTALL}" "InstallLocation"
BrandingText "${NAME} ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${NAME}"
VIAddVersionKey "FileDescription" "${NAME} — установник"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" ""

!include MUI2.nsh
!include Sections.nsh
!include FileFunc.nsh
!include x64.nsh
!include WinVer.nsh

!define MUI_ICON "art/game.ico"
!define MUI_UNICON "art/game.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "art/side.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "art/side.bmp"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "art/header.bmp"
!define MUI_HEADERIMAGE_UNBITMAP "art/header.bmp"
!define MUI_BGCOLOR ${PARCHMENT}
!define MUI_TEXTCOLOR ${INK}
!define MUI_INSTFILESPAGE_COLORS "${INK} ${PARCHMENT}"
!define MUI_INSTFILESPAGE_PROGRESSBAR "smooth"
!define MUI_CUSTOMFUNCTION_GUIINIT Dress
!define MUI_CUSTOMFUNCTION_UNGUIINIT un.Dress
!define MUI_COMPONENTSPAGE_SMALLDESC
!define MUI_ABORTWARNING
!define MUI_ABORTWARNING_TEXT "Гру ще не встановлено. Справді вийти?"

!define MUI_WELCOMEPAGE_TITLE "Ласкаво просимо до гри «${NAME}»"
!define MUI_WELCOMEPAGE_TEXT "Вісім людей, склад, криниця й кілька днів їжі. Решту зведете самі.$\r$\n$\r$\nУстановник поставить гру версії ${VERSION} на цей комп'ютер. Права адміністратора не потрібні.$\r$\n$\r$\nЯкщо гра вже встановлена, вона оновиться, а збереження лишаться.$\r$\n$\r$\nНатисніть «Далі», щоб почати."
!insertmacro MUI_PAGE_WELCOME

!define MUI_PAGE_CUSTOMFUNCTION_SHOW DressPage
!define MUI_PAGE_HEADER_TEXT "Що встановити"
!define MUI_PAGE_HEADER_SUBTEXT "Сама гра та ярлики до неї."
!insertmacro MUI_PAGE_COMPONENTS

!define MUI_PAGE_CUSTOMFUNCTION_SHOW DressPage
!define MUI_PAGE_HEADER_TEXT "Де стоятиме поселення"
!define MUI_PAGE_HEADER_SUBTEXT "Тека, у яку встановити гру."
!insertmacro MUI_PAGE_DIRECTORY

!define MUI_PAGE_CUSTOMFUNCTION_SHOW DressPage
!define MUI_PAGE_HEADER_TEXT "Триває будівництво"
!define MUI_PAGE_HEADER_SUBTEXT "Файли гри розкладаються по місцях."
!define MUI_INSTFILESPAGE_FINISHHEADER_TEXT "Збудовано"
!define MUI_INSTFILESPAGE_FINISHHEADER_SUBTEXT "Гру встановлено."
!insertmacro MUI_PAGE_INSTFILES

!define MUI_FINISHPAGE_TITLE "Поселення чекає"
!define MUI_FINISHPAGE_TEXT "Гру «${NAME}» встановлено.$\r$\n$\r$\nПорада на перший рік: засійте поля навесні й порахуйте їжу до наступного врожаю. Зима не питає, чи ви готові."
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Запустити гру"
!insertmacro MUI_PAGE_FINISH

!define MUI_PAGE_CUSTOMFUNCTION_SHOW un.DressPage
!insertmacro MUI_UNPAGE_CONFIRM
!define MUI_PAGE_CUSTOMFUNCTION_SHOW un.DressPage
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "Ukrainian"

; ---------- Looks ----------

!macro DRESS un
Function ${un}Dress
  SetCtlColors $HWNDPARENT ${INK} ${PARCHMENT}
  ; The line of text by the buttons.
  GetDlgItem $0 $HWNDPARENT 1028
  SetCtlColors $0 ${WOOD} ${PARCHMENT}
  GetDlgItem $0 $HWNDPARENT 1256
  SetCtlColors $0 ${WOOD} ${PARCHMENT}
FunctionEnd

; The page inside the window and all that is written on it.
Function ${un}DressPage
  FindWindow $1 "#32770" "" $HWNDPARENT
  SetCtlColors $1 ${INK} ${PARCHMENT}
  StrCpy $0 0
  loop:
    FindWindow $0 "" "" $1 $0
    StrCmp $0 0 done
    System::Call 'user32::GetClassName(p r0, t .r2, i 64)'
    StrCmp $2 "Static" paint
    StrCmp $2 "Edit" paint
    StrCmp $2 "Button" frame loop
  frame:
    ; Frames of groups only: the push buttons stay those of Windows.
    System::Call 'user32::GetWindowLong(p r0, i -16) i .r3'
    IntOp $3 $3 & 0xF
    IntCmp $3 7 0 loop loop
    System::Call 'uxtheme::SetWindowTheme(p r0, w " ", w " ")'
  paint:
    SetCtlColors $0 ${INK} ${PARCHMENT}
    Goto loop
  done:
FunctionEnd
!macroend
!insertmacro DRESS ""
!insertmacro DRESS "un."

; ---------- Install ----------

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "Грі потрібна 64-розрядна Windows." /SD IDOK
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "Грі потрібна Windows 10 або новіша." /SD IDOK
    Abort
  ${EndIf}
FunctionEnd

; Only what this installer puts there: a file of the player's own in that folder stays.
!macro REMOVE_FILES
  RMDir /r "$INSTDIR\data"
  RMDir /r "$INSTDIR\data_MedievalSettlement_windows_x86_64"
  RMDir /r "$INSTDIR\licenses"
  Delete "$INSTDIR\Spolokh.pck"
  Delete "$INSTDIR\README.txt"
!macroend

; A running game holds its executable: neither replace nor remove half of it.
!macro WAIT_FOR_GAME un
Function ${un}WaitForGame
  again:
  IfFileExists "$INSTDIR\${EXE}" 0 free
  ClearErrors
  FileOpen $0 "$INSTDIR\${EXE}" a
  IfErrors 0 close
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Гра зараз запущена. Збережіться, закрийте її й натисніть «Повторити»." /SD IDCANCEL IDRETRY again
  Abort "Гра запущена, установник нічого не змінив."
  close:
  FileClose $0
  free:
FunctionEnd
!macroend
!insertmacro WAIT_FOR_GAME ""
!insertmacro WAIT_FOR_GAME "un."

Section "Гра" SecGame
  SectionIn RO
  Call WaitForGame
  !insertmacro REMOVE_FILES
  SetOutPath "$INSTDIR"
  File /r "${SOURCE}/*"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  CreateShortcut "$SMPROGRAMS\${NAME}.lnk" "$INSTDIR\${EXE}"
  CreateShortcut "$SMPROGRAMS\${REMOVAL}.lnk" "$INSTDIR\uninstall.exe"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "${NAME}"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\${EXE}"
  WriteRegStr HKCU "${UNINSTALL}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTALL}" "EstimatedSize" "$0"
SectionEnd

Section "Ярлик на робочому столі" SecDesktop
  CreateShortcut "$DESKTOP\${NAME}.lnk" "$INSTDIR\${EXE}"
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecGame} "Гра та ярлики у меню «Пуск»: запустити й видалити."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Щоб швидко повертатися до свого села."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; ---------- Uninstall ----------

Section "Uninstall"
  Call un.WaitForGame
  !insertmacro REMOVE_FILES
  Delete "$INSTDIR\${EXE}"
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR" ; only when empty
  Delete "$SMPROGRAMS\${NAME}.lnk"
  Delete "$SMPROGRAMS\${REMOVAL}.lnk"
  Delete "$DESKTOP\${NAME}.lnk"
  DeleteRegKey HKCU "${UNINSTALL}"
  ; The player's villages are not ours to throw away: asked, and "no" unless they say so.
  IfFileExists "$APPDATA\${FOLDER}\*.*" 0 kept
  MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "Видалити також збережені поселення й налаштування?$\r$\nПовернути їх буде неможливо." /SD IDNO IDNO kept
  RMDir /r "$APPDATA\${FOLDER}"
  kept:
SectionEnd
