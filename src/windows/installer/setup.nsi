; Register the app in the original user account. Only the fixed Program Files payload needs elevation.
Unicode true
!include "x64.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!define ID "CohereDictation"
!define LABEL "${APP}"
OutFile "${APP}-Setup-Windows-x64.exe"
!define REGKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${ID}"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"

Name "${LABEL}"
RequestExecutionLevel user
ManifestDPIAware true
Icon "app.ico"
UninstallIcon "app.ico"
InstallDir "$LOCALAPPDATA\Programs\${LABEL}"
InstallDirRegKey HKCU "${REGKEY}" "InstallLocation"
AllowRootDirInstall false
SetCompressor /SOLID lzma
SetCompressorDictSize 32
AutoCloseWindow true
ShowInstDetails nevershow
ShowUninstDetails nevershow
VIProductVersion "2026.12.25.25"
VIAddVersionKey "ProductName" "${LABEL}"
VIAddVersionKey "FileDescription" "${LABEL} Setup"
VIAddVersionKey "FileVersion" "2026.12.25.25"
VIAddVersionKey "LegalCopyright" "Third-party notices included."

!macro checkOpen
  FindWindow $0 "CohereDictationStatus"
  ${If} $0 != 0
    MessageBox MB_OK|MB_ICONINFORMATION "Quit the dictation app from the tray first." /SD IDOK
    SetErrorLevel 10
    Abort
  ${EndIf}
!macroend

; Runs before the first file changes, so a stop here leaves the copy as it
; was. A program that is still running cannot be opened for writing.
!macro checkFile name
  ${If} ${FileExists} "$INSTDIR\${name}"
    SetFileAttributes "$INSTDIR\${name}" NORMAL
    ClearErrors
    FileOpen $0 "$INSTDIR\${name}" a
    ${If} ${Errors}
      MessageBox MB_OK|MB_ICONINFORMATION "Some app files are in use. Close Chrome and other apps that use ${LABEL}, then try again.$\r$\nNothing was changed." /SD IDOK
      SetErrorLevel 11
      Abort
    ${EndIf}
    FileClose $0
  ${EndIf}
!macroend
!macro checkFiles
  !insertmacro checkFile "${APP}.exe"
  !insertmacro checkFile "Desktop\Studio.exe"
  !insertmacro checkFile "Desktop\Capture.exe"
  !insertmacro checkFile "Desktop\Hardware.exe"
  !insertmacro checkFile "Desktop\MeetBridge.exe"
  !insertmacro checkFile "transcribe.dll"
  !insertmacro checkFile "ggml.dll"
  !insertmacro checkFile "Writing\llama.dll"
  !insertmacro checkFile "Writing\ggml.dll"
!macroend

Var elevatedFiles
Var previous
Var desktopLink
Var mode
Var quiet
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "${APP} needs 64-bit Windows." /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext current
  ReadRegStr $previous HKCU "${REGKEY}" "InstallLocation"
  StrCpy $mode "--install"
  ; Respect an explicit /D destination, including the selected install folder.
  ${If} $previous != ""
  ${AndIf} $INSTDIR == "$LOCALAPPDATA\Programs\${LABEL}"
    ${GetParameters} $1
    ClearErrors
    ${GetOptions} $1 "/DESKTOP=" $2
    ${If} ${Errors}
      StrCpy $INSTDIR "$previous"
    ${EndIf}
  ${EndIf}
  ReadRegDWORD $desktopLink HKCU "${REGKEY}" "DesktopShortcut"
  ${If} $desktopLink != 1
    StrCpy $desktopLink 0
  ${EndIf}
  IfSilent apply
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "installer\Install.exe"
  File "installer\Install.exe.config"
  SetOutPath "$PLUGINSDIR\Fonts"
  File "installer\Fonts\*.ttf"
  SetOutPath "$TEMP"
  ClearErrors
  ExecWait '"$PLUGINSDIR\Install.exe" $mode "$EXEPATH" "$INSTDIR" "$desktopLink"' $0
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "Setup needs Microsoft .NET Framework 4.8."
    SetErrorLevel 3
  ${Else}
    SetErrorLevel $0
  ${EndIf}
  Quit
apply:
  ${GetParameters} $1
  ClearErrors
  ${GetOptions} $1 "/PROGRAMFILES=" $2
  ${IfNot} ${Errors}
  ${AndIf} $2 == "1"
    StrCpy $elevatedFiles 1
    ; Ignore user registry paths and /D in the elevated process.
    StrCpy $INSTDIR "$PROGRAMFILES64\${LABEL}"
  ${EndIf}
  ClearErrors
  ${GetOptions} $1 "/DESKTOP=" $2
  ${IfNot} ${Errors}
    ${If} $2 == "1"
      StrCpy $desktopLink 1
    ${ElseIf} $2 == "0"
      StrCpy $desktopLink 0
    ${EndIf}
  ${EndIf}
  !insertmacro checkOpen
FunctionEnd

Function un.onInit
  SetRegView 64
  SetShellVarContext current
  !insertmacro checkOpen
  StrCpy $quiet 1
  IfSilent remove
  StrCpy $quiet 0
  MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "Remove ${LABEL}?$\r$\nYour models and personal files will stay." IDYES remove
  Abort
remove:
  SetSilent silent
FunctionEnd

Section "${LABEL}"
  !insertmacro checkOpen
  ${If} $INSTDIR == "$PROGRAMFILES64\${LABEL}"
  ${AndIf} $elevatedFiles != 1
    ClearErrors
    ExecShellWait "runas" "$EXEPATH" "/S /PROGRAMFILES=1" SW_SHOWNORMAL $0
    ${If} ${Errors}
    ${OrIf} $0 != 0
    ${OrIfNot} ${FileExists} "$INSTDIR\${APP}.exe"
      ${If} $0 == 10
      ${OrIf} $0 == 11
      ${OrIf} $0 == 12
        SetErrorLevel $0
      ${Else}
        SetErrorLevel 13
      ${EndIf}
      Abort
    ${EndIf}
    Goto registerUser
  ${EndIf}
  !insertmacro checkFiles
  ${GetRoot} "$INSTDIR" $1
  ClearErrors
  ${DriveSpace} "$1\" "/D=F /S=M" $2
  ${IfNot} ${Errors}
  ${AndIf} $2 < 200
    MessageBox MB_OK|MB_ICONINFORMATION "Setup needs 200 MB of free space on $1. Nothing was changed." /SD IDOK
    SetErrorLevel 12
    Abort
  ${EndIf}
  SetOverwrite on
  ClearErrors
  !include "install.nsh"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  ${If} ${Errors}
    SetErrorLevel 4
    Abort
  ${EndIf}
  ${If} $elevatedFiles == 1
    Goto installed
  ${EndIf}
registerUser:
  ClearErrors
  CreateShortCut "$SMPROGRAMS\${LABEL}.lnk" "$INSTDIR\${APP}.exe"
  ReadRegDWORD $1 HKCU "${REGKEY}" "DesktopShortcut"
  ${If} $previous != ""
    ReadRegStr $2 HKCU "${REGKEY}" "DisplayName"
    ${If} $2 == "Exaro"
      Delete "$SMPROGRAMS\Exaro.lnk"
      ${If} $1 == 1
        Delete "$DESKTOP\Exaro.lnk"
      ${EndIf}
    ${ElseIf} $2 == "Cohere Dictation"
      Delete "$SMPROGRAMS\Cohere Dictation.lnk"
      ${If} $1 == 1
        Delete "$DESKTOP\Cohere Dictation.lnk"
      ${EndIf}
    ${EndIf}
    ReadRegStr $0 HKCU "${RUNKEY}" "CohereDictation"
    ${If} $0 == '"$previous\CohereDictation.exe" --startup'
    ${OrIf} $0 == '"$previous\Exaro.exe" --startup'
    ${OrIf} $0 == '"$previous\${APP}.exe" --startup'
      WriteRegStr HKCU "${RUNKEY}" "CohereDictation" '"$INSTDIR\${APP}.exe" --startup'
    ${ElseIf} $0 == '"$previous\CohereDictation.exe" --cpu --startup'
    ${OrIf} $0 == '"$previous\Exaro.exe" --cpu --startup'
    ${OrIf} $0 == '"$previous\${APP}.exe" --cpu --startup'
      WriteRegStr HKCU "${RUNKEY}" "CohereDictation" '"$INSTDIR\${APP}.exe" --cpu --startup'
    ${EndIf}
    ${If} $1 == 1
      Delete "$DESKTOP\${LABEL}.lnk"
    ${EndIf}
  ${EndIf}
  ${If} $desktopLink == 1
    CreateShortCut "$DESKTOP\${LABEL}.lnk" "$INSTDIR\${APP}.exe"
  ${EndIf}
  ClearErrors
  WriteRegDWORD HKCU "${REGKEY}" "DesktopShortcut" $desktopLink
  WriteRegStr HKCU "${REGKEY}" "DisplayName" "${LABEL}"
  WriteRegStr HKCU "${REGKEY}" "DisplayVersion" "2026.12.25.25"
  WriteRegStr HKCU "${REGKEY}" "DisplayIcon" "$INSTDIR\${APP}.exe"
  WriteRegStr HKCU "${REGKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${REGKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${REGKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${REGKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${REGKEY}" "NoRepair" 1
  ${If} ${Errors}
    SetErrorLevel 4
    Abort
  ${EndIf}
  ReadRegStr $0 HKCU "Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet" ""
  ${If} $previous != ""
  ${AndIf} $0 == "$previous\Desktop\com.zarez.meet.json"
    WriteRegStr HKCU "Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet" "" "$INSTDIR\Desktop\com.zarez.meet.json"
  ${EndIf}
  ; Retire only the old standard installation, as the original user, after
  ; registration has switched. Personal files and custom folders are untouched.
  ${If} $INSTDIR == "$PROGRAMFILES64\${LABEL}"
  ${AndIf} $previous == "$LOCALAPPDATA\Programs\${LABEL}"
  ${AndIf} ${FileExists} "$previous\Uninstall.exe"
  ${AndIf} ${FileExists} "$previous\${APP}.exe"
  ${AndIf} ${FileExists} "$previous\Desktop\Studio.exe"
    StrCpy $INSTDIR "$previous"
    !include "uninstall.nsh"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    StrCpy $INSTDIR "$PROGRAMFILES64\${LABEL}"
  ${EndIf}
installed:
  SetErrorLevel 0
SectionEnd

Section "Uninstall"
  !insertmacro checkOpen
  SetRegView 64
  ${If} $INSTDIR == "$PROGRAMFILES64\${LABEL}"
    ${GetParameters} $1
    ClearErrors
    ${GetOptions} $1 "/PROGRAMFILES=" $2
    ${If} ${Errors}
    ${OrIf} $2 != "1"
      ClearErrors
      ExecShellWait "runas" "$INSTDIR\Uninstall.exe" "/S /PROGRAMFILES=1" SW_SHOWNORMAL $0
      ${If} ${Errors}
      ${OrIf} $0 != 0
        SetErrorLevel 13
        Abort
      ${EndIf}
      ; The elevated uninstaller works from a temporary copy.
      StrCpy $1 100
waitForRemoval:
      ${If} ${FileExists} "$INSTDIR\Uninstall.exe"
      ${AndIf} $1 > 0
        Sleep 125
        IntOp $1 $1 - 1
        Goto waitForRemoval
      ${EndIf}
      Goto checkRemoval
    ${EndIf}
    StrCpy $elevatedFiles 1
  ${EndIf}
  !insertmacro checkFiles
  ; Only names in the application manifest. No recursive removal.
  !include "uninstall.nsh"
checkRemoval:
  ; Without its files gone, the copy stays in Installed apps for another try.
  ${If} ${FileExists} "$INSTDIR\${APP}.exe"
  ${OrIf} ${FileExists} "$INSTDIR\Desktop\Studio.exe"
  ${OrIf} ${FileExists} "$INSTDIR\Desktop\MeetBridge.exe"
    ${If} $quiet != 1
      MessageBox MB_OK|MB_ICONINFORMATION "Some files could not be removed. Restart Windows, then remove ${LABEL} again."
    ${EndIf}
    SetErrorLevel 4
    Abort
  ${EndIf}
  ${If} $elevatedFiles == 1
    Goto removeUninstaller
  ${EndIf}
  ReadRegStr $0 HKCU "Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet" ""
  ${If} $0 == "$INSTDIR\Desktop\com.zarez.meet.json"
    DeleteRegValue HKCU "Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet" "ZarezAutoRecord"
    DeleteRegValue HKCU "Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet" ""
    DeleteRegKey /ifempty HKCU "Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet"
  ${EndIf}
  ReadRegStr $0 HKCU "${RUNKEY}" "${ID}"
  ${If} $0 == '"$INSTDIR\CohereDictation.exe" --startup'
  ${OrIf} $0 == '"$INSTDIR\CohereDictation.exe" --cpu --startup'
  ${OrIf} $0 == '"$INSTDIR\Exaro.exe" --startup'
  ${OrIf} $0 == '"$INSTDIR\${APP}.exe" --startup'
  ${OrIf} $0 == '"$INSTDIR\Exaro.exe" --cpu --startup'
  ${OrIf} $0 == '"$INSTDIR\${APP}.exe" --cpu --startup'
    DeleteRegValue HKCU "${RUNKEY}" "${ID}"
  ${EndIf}
  ReadRegStr $0 HKCU "${REGKEY}" "InstallLocation"
  ${If} $0 == "$INSTDIR"
    Delete "$SMPROGRAMS\${LABEL}.lnk"
    ReadRegDWORD $1 HKCU "${REGKEY}" "DesktopShortcut"
    ${If} $1 == 1
      Delete "$DESKTOP\${LABEL}.lnk"
    ${EndIf}
    DeleteRegKey HKCU "${REGKEY}"
  ${EndIf}
removeUninstaller:
  ; A temporary copy runs this section. The original process or a file
  ; scanner can still hold the installed uninstaller open for a moment.
  StrCpy $0 10
retryRemoveSelf:
  ClearErrors
  Delete "$INSTDIR\Uninstall.exe"
  ${If} ${Errors}
  ${AndIf} $0 > 0
    IntOp $0 $0 - 1
    Sleep 125
    Goto retryRemoveSelf
  ${EndIf}
  RMDir "$INSTDIR"
SectionEnd
