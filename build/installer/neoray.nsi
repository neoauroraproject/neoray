; Neoray installer (NSIS 3.08+). Built by build\release.ps1, which passes:
;   /DVERSION=x.y.z  /DSOURCE_DIR=<publish folder>  /DOUT_FILE=<installer path>
;   /DSIGN_CMD="<command with %1 for the file>"   (optional: signs the uninstaller too)
Unicode true
ManifestDPIAware true
RequestExecutionLevel admin
SetCompressor /SOLID lzma

!ifndef VERSION
  !define VERSION "0.0.0"
!endif
!ifndef SOURCE_DIR
  !error "Pass /DSOURCE_DIR=<dotnet publish output>"
!endif
!ifndef OUT_FILE
  !define OUT_FILE "Neoray-Setup-${VERSION}.exe"
!endif

!define APP      "Neoray"
!define EXE      "Neoray.exe"
!define COMPANY  "NeoStudio"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP}"

; The uninstaller is generated during the build; sign it before it is packed in.
!ifdef SIGN_CMD
  !uninstfinalize '${SIGN_CMD}'
!endif

!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"

Name "${APP}"
OutFile "${OUT_FILE}"
InstallDir "$PROGRAMFILES64\${APP}"
InstallDirRegKey HKLM "${UNINST_KEY}" "InstallLocation"
BrandingText "${APP} ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "CompanyName" "${COMPANY}"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "© ${COMPANY}"

!define MUI_ICON   "..\..\src\Neoray.App\Assets\app.ico"
!define MUI_UNICON "..\..\src\Neoray.App\Assets\app.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Launch ${APP}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "..\..\LICENSE"
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE EnsureOwnFolder
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
; Lets the user also wipe the database (servers, subscriptions, settings, usage) and cores.
!define MUI_COMPONENTSPAGE_TEXT_TOP "Neoray itself is always removed. Tick the box to also delete your servers, subscriptions, settings, usage history and downloaded cores."
!insertmacro MUI_UNPAGE_COMPONENTS
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

; Close a running copy (and its cores) so files are not locked.
!macro StopApp
  nsExec::Exec 'taskkill /F /IM "${EXE}" /T'
  Pop $0
  Sleep 600
!macroend

; Neoray is a self-contained .NET 9 x64 app: Windows 10 1607 (build 14393) or newer, x64,
; or Windows 11 on ARM (x64 emulation). Say so plainly instead of failing after install.
Function .onInit
  ${IfNot} ${AtLeastWin10}
  ${OrIfNot} ${AtLeastBuild} 14393
    MessageBox MB_ICONSTOP "${APP} needs Windows 10 (version 1607) or Windows 11.$\r$\n$\r$\nنئوری به ویندوز ۱۰ (نسخه‌ی ۱۶۰۷ به بعد) یا ویندوز ۱۱ نیاز دارد." /SD IDOK
    Abort
  ${EndIf}
  ${If} ${IsNativeARM64}
    ${IfNot} ${AtLeastBuild} 22000
      MessageBox MB_ICONSTOP "${APP} on ARM needs Windows 11.$\r$\n$\r$\nنئوری روی پردازنده‌ی ARM فقط با ویندوز ۱۱ اجرا می‌شود." /SD IDOK
      Abort
    ${EndIf}
  ${ElseIfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "${APP} needs 64-bit Windows.$\r$\n$\r$\nنئوری به ویندوز ۶۴ بیتی نیاز دارد." /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
FunctionEnd

; Install and uninstall wipe $INSTDIR, so it must be a folder of our own: always end it in \Neoray.
Function EnsureOwnFolder
  StrCpy $0 "$INSTDIR" "" -7
  ${If} $0 != "\${APP}"
    StrCpy $INSTDIR "$INSTDIR\${APP}"
  ${EndIf}
FunctionEnd

Function un.onInit
  SetRegView 64
  ; Never wipe a folder that isn't ours (e.g. a tampered InstallLocation).
  StrCpy $0 "$INSTDIR" "" -7
  ${If} $0 != "\${APP}"
  ${OrIfNot} ${FileExists} "$INSTDIR\${EXE}"
    MessageBox MB_ICONSTOP "Uninstall location looks wrong: $INSTDIR"
    Abort
  ${EndIf}
FunctionEnd

!macro RegisterScheme SCHEME LABEL
  WriteRegStr HKLM "Software\Classes\${SCHEME}" "" "URL:${LABEL}"
  WriteRegStr HKLM "Software\Classes\${SCHEME}" "URL Protocol" ""
  WriteRegStr HKLM "Software\Classes\${SCHEME}\DefaultIcon" "" "$INSTDIR\neoray.ico,0"
  WriteRegStr HKLM "Software\Classes\${SCHEME}\shell\open\command" "" '"$INSTDIR\${EXE}" "%1"'
!macroend

Section "Install"
  Call EnsureOwnFolder   ; also covers silent installs with /D=
  !insertmacro StopApp
  ; Upgrade: replace an existing Neoray install wholesale so files dropped by newer versions don't linger.
  ${If} ${FileExists} "$INSTDIR\${EXE}"
    RMDir /r "$INSTDIR"
  ${EndIf}
  SetOutPath "$INSTDIR"
  File /r "${SOURCE_DIR}\*.*"

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; Shortcuts use a separate .ico: Windows caches a shortcut's icon by path, and installs before
  ; 0.1.2 cached a blank one for Neoray.exe that a plain overwrite never refreshes.
  File "/oname=$INSTDIR\neoray.ico" "..\..\src\Neoray.App\Assets\app.ico"
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\neoray.ico" 0
  CreateShortCut "$DESKTOP\${APP}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\neoray.ico" 0
  ; Locked configs (.neoray) and neoray:// / hmray:// links open in Neoray. A running Neoray takes
  ; them over (see LaunchInbox), so double-clicking a file never starts a second copy.
  WriteRegStr HKLM "Software\Classes\.neoray" "" "Neoray.LockedConfig"
  WriteRegStr HKLM "Software\Classes\.neoray" "Content Type" "application/x-neoray-lock"
  WriteRegStr HKLM "Software\Classes\Neoray.LockedConfig" "" "Neoray locked config"
  WriteRegStr HKLM "Software\Classes\Neoray.LockedConfig\DefaultIcon" "" "$INSTDIR\neoray.ico,0"
  WriteRegStr HKLM "Software\Classes\Neoray.LockedConfig\shell\open\command" "" '"$INSTDIR\${EXE}" "%1"'
  !insertmacro RegisterScheme "neoray" "Neoray link"
  !insertmacro RegisterScheme "hmray" "HMRay link"
  ; SHCNE_ASSOCCHANGED: Start menu, desktop, taskbar and Explorer redraw icons and file types now.
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'

  WriteRegStr   HKLM "${UNINST_KEY}" "DisplayName" "${APP}"
  WriteRegStr   HKLM "${UNINST_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr   HKLM "${UNINST_KEY}" "Publisher" "${COMPANY}"
  WriteRegStr   HKLM "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\neoray.ico"
  WriteRegStr   HKLM "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr   HKLM "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr   HKLM "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoRepair" 1

  ; In-app update ("/S /UPDATE"): no wizard, so start the new version ourselves.
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/UPDATE" $R1
  ${IfNot} ${Errors}
    Exec '"$INSTDIR\${EXE}"'
  ${EndIf}
SectionEnd

Section "-un.Neoray" SecUnProgram
  !insertmacro StopApp
  ; "Start with Windows" logon task created by the app.
  nsExec::Exec 'schtasks /Delete /TN "Neoray" /F'
  Pop $0
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKLM "${UNINST_KEY}"
  DeleteRegKey HKLM "Software\Classes\.neoray"
  DeleteRegKey HKLM "Software\Classes\Neoray.LockedConfig"
  DeleteRegKey HKLM "Software\Classes\neoray"
  DeleteRegKey HKLM "Software\Classes\hmray"
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
  ; Settings, servers and downloaded cores in %LocalAppData%\Neoray stay unless the box below is ticked
  ; (a reinstall keeps them).
SectionEnd

Section /o "un.Delete all my Neoray data (servers, subscriptions, settings)" SecUnData
  SetShellVarContext current
  ; The data folder of the user who runs the uninstaller; never anything outside it.
  ${If} ${FileExists} "$LOCALAPPDATA\${APP}\*.*"
    RMDir /r "$LOCALAPPDATA\${APP}"
  ${EndIf}
SectionEnd

!insertmacro MUI_UNFUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecUnData} "Deletes %LocalAppData%\Neoray: the database with every server and subscription, settings, usage history, logs and cores. This cannot be undone."
!insertmacro MUI_UNFUNCTION_DESCRIPTION_END
