; NSIS installer for Prop Viewer (per-machine, custom display name and publisher, no file associations)
; Built with NSIS 3.x. Run build-installer.ps1 from this folder to produce the setup.

!define PRODUCT_NAME "PropViewer"          ; path + registry key: no "!"
!define DISPLAY_NAME "Prop Viewer 2.0.2"  ; UI and Programs & Features
!define PUBLISHER "!votekickAlex"
!ifndef VERSION
!define VERSION "2.0.2"
!endif
!define EXE_NAME "PropViewer.exe"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${PRODUCT_NAME}"

Name "${DISPLAY_NAME}"
OutFile "artifacts\PropViewer_${VERSION}_x64-setup.exe"
InstallDir "S:\soft\${PRODUCT_NAME}"
InstallDirRegKey HKLM "${UNINSTALL_KEY}" "InstallLocation"
RequestExecutionLevel admin
SetCompressor /SOLID LZMA
ShowInstDetails show
ShowUninstDetails show
BrandingText "${PUBLISHER}"

; Version Info shown in Windows file properties
VIProductVersion "${VERSION}.0"
VIFileVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Prop Viewer"
VIAddVersionKey "FileDescription" "Prop Viewer installer"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "${PUBLISHER}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}.0"
VIAddVersionKey "InternalName" "PropViewerSetup"
VIAddVersionKey "OriginalFilename" "PropViewer_${VERSION}_x64-setup.exe"

!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"

!define MUI_ICON "..\PropViewer\app.ico"
!define MUI_UNICON "..\PropViewer\app.ico"
!define MUI_ABORTWARNING

!insertmacro MUI_PAGE_WELCOME
Page custom oldInstallPage oldInstallPageLeave
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE_NAME}"
!define MUI_FINISHPAGE_RUN_TEXT "Launch PropViewer"
!define MUI_FINISHPAGE_SHOWREADME ""
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Create shortcut"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION CreateDesktopShortcut
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
UninstPage custom un.OptionsPage un.OptionsPageLeave
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

Var unDeleteData
Var unCheckbox
Var oldInstallDir
Var deleteOldData
Var oldCheckbox

Function .onInit
  SetRegView 64
  ReadRegStr $oldInstallDir HKLM "${UNINSTALL_KEY}" "InstallLocation"
  ${If} $oldInstallDir != ""
    ${IfNot} ${FileExists} "$oldInstallDir\uninstall.exe"
      StrCpy $oldInstallDir ""
    ${EndIf}
  ${EndIf}
FunctionEnd

; Shown only when an installed copy is found.
Function oldInstallPage
  ${If} $oldInstallDir == ""
    Abort
  ${EndIf}
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 0u 100% 20u "An installed copy of PropViewer was found here and will be replaced:"
  Pop $0
  ${NSD_CreateLabel} 0 20u 100% 12u "$oldInstallDir"
  Pop $0
  ${NSD_CreateCheckbox} 0 44u 100% 12u "Delete settings when removing the old version"
  Pop $oldCheckbox
  ${NSD_SetState} $oldCheckbox 0
  nsDialogs::Show
FunctionEnd

Function oldInstallPageLeave
  ${NSD_GetState} $oldCheckbox $deleteOldData
FunctionEnd

Function CreateDesktopShortcut
  CreateShortCut "$DESKTOP\${PRODUCT_NAME}.lnk" "$INSTDIR\${EXE_NAME}" "" "$INSTDIR\${EXE_NAME}" 0
FunctionEnd

Section "Install"
  SetOutPath "$INSTDIR"
  SetRegView 64          ; keep per-machine keys out of WOW6432Node

  ; Close a running copy before replacing its files (the installer runs as admin).
  nsExec::ExecToStack 'taskkill /F /IM ${EXE_NAME}'
  Pop $0
  Pop $1

  ; Write the new files first. Never delete the old DLLs before they are replaced:
  ; a running copy would otherwise try to load a file that no longer exists.
  File /r /x *.pdb /x app.ico /x logo.png /x System.Resources.Extensions.xml /x settings.json /x error.log /x output "..\PropViewer\bin\Release\net48\*"

  ; Clean up the old copy only after the new files are in place.
  ${If} $oldInstallDir != ""
    StrCmp $oldInstallDir $INSTDIR old_same_dir
    DetailPrint "Removing the old installation from $oldInstallDir..."
    ExecWait '"$oldInstallDir\uninstall.exe" /S' $0
    old_same_dir:
    ${If} $deleteOldData == "1"
      Delete "$INSTDIR\settings.json"
      Delete "$INSTDIR\error.log"
      RMDir /r "$INSTDIR\output"
      StrCmp $oldInstallDir $INSTDIR old_data_done
      Delete "$oldInstallDir\settings.json"
      Delete "$oldInstallDir\error.log"
      RMDir /r "$oldInstallDir\output"
      RMDir "$oldInstallDir"
      old_data_done:
    ${EndIf}
  ${EndIf}

  CreateDirectory "$SMPROGRAMS\${PRODUCT_NAME}"
  CreateShortCut "$SMPROGRAMS\${PRODUCT_NAME}\${PRODUCT_NAME}.lnk" "$INSTDIR\${EXE_NAME}" "" "$INSTDIR\${EXE_NAME}" 0

  WriteUninstaller "$INSTDIR\uninstall.exe"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayName" "${DISPLAY_NAME}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${EXE_NAME},0"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKLM "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoRepair" 1

SectionEnd

Function un.OptionsPage
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateCheckbox} 0 20u 100% 12u "Delete application data (settings.json, error.log, output)"
  Pop $unCheckbox
  ${NSD_SetState} $unCheckbox 0
  nsDialogs::Show
FunctionEnd

Function un.OptionsPageLeave
  ${NSD_GetState} $unCheckbox $unDeleteData
FunctionEnd

Section "Uninstall"
  SetRegView 64
  nsExec::ExecToStack 'taskkill /F /IM ${EXE_NAME}'
  Pop $0
  Pop $1

  ${If} $unDeleteData == "1"
    Delete "$INSTDIR\settings.json"
    Delete "$INSTDIR\error.log"
    RMDir /r "$INSTDIR\output"
  ${EndIf}

  ; Delete every installed file, but keep user data unless the checkbox was ticked.
  FindFirst $0 $1 "$INSTDIR\*.*"
  ${Do}
    ${If} $1 == ""
      ${ExitDo}
    ${EndIf}
    ${If} $1 != "settings.json"
    ${AndIf} $1 != "error.log"
      Delete "$INSTDIR\$1"
    ${EndIf}
    FindNext $0 $1
  ${Loop}
  FindClose $0
  RMDir /r "$INSTDIR\Shaders"
  RMDir "$INSTDIR"

  Delete "$SMPROGRAMS\${PRODUCT_NAME}\${PRODUCT_NAME}.lnk"
  RMDir "$SMPROGRAMS\${PRODUCT_NAME}"
  Delete "$DESKTOP\${PRODUCT_NAME}.lnk"

  DeleteRegKey HKLM "${UNINSTALL_KEY}"
SectionEnd
