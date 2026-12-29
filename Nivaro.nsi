Unicode true
SetCompressor /SOLID lzma
SetCompressorDictSize 64
!define MULTIUSER_EXECUTIONLEVEL Highest
!define MULTIUSER_MUI
!define MULTIUSER_NOUNINSTALL
!define MULTIUSER_INSTALLMODE_DEFAULT_CURRENTUSER
!include "MultiUser.nsh"
!include "MUI2.nsh"
!include "x64.nsh"
Name "Nivaro"
OutFile "Nivaro-${VERSION}-Setup.exe"
BrandingText "Nivaro ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Nivaro"
VIAddVersionKey "FileDescription" "Nivaro Setup"
VIAddVersionKey "FileVersion" "${VERSION}.0"
VIAddVersionKey "LegalCopyright" "Nivaro"
!define MUI_ICON "Source\Nivaro.ico"
!define MUI_ABORTWARNING

Var Existing
Var Scope
Var Prior
!define MUI_PAGE_CUSTOMFUNCTION_SHOW ScopeShow
!insertmacro MULTIUSER_PAGE_INSTALLMODE
!define MUI_PAGE_CUSTOMFUNCTION_PRE DirectoryPre
!define MUI_PAGE_CUSTOMFUNCTION_SHOW DirectoryShow
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Nivaro.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Launch Nivaro"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  SetRegView 64
  !insertmacro MULTIUSER_INIT
  ReadRegStr $Existing HKCU "Software\Nivaro" "InstallPath"
  ${If} $Existing == ""
    IfFileExists "$LOCALAPPDATA\Programs\Nivaro\Nivaro.exe" 0 +2
      StrCpy $Existing "$LOCALAPPDATA\Programs\Nivaro"
  ${EndIf}
  ${If} $Existing != ""
    StrCpy $Scope CurrentUser
    Call MultiUser.InstallMode.CurrentUser
  ${Else}
    ReadRegStr $Existing HKLM "Software\Nivaro" "InstallPath"
    ${If} $Existing != ""
      ${If} $MultiUser.Privileges != "Admin"
        MessageBox MB_ICONSTOP "Run Setup as administrator to update the existing installation."
        Abort
      ${EndIf}
      StrCpy $Scope AllUsers
      Call MultiUser.InstallMode.AllUsers
    ${EndIf}
  ${EndIf}
  StrCpy $0 $Existing 1 -1
  ${If} $0 == "\"
    StrCpy $Existing $Existing -1
  ${EndIf}
FunctionEnd

Function ScopeShow
  ${If} $Existing != ""
    ${If} $Scope == CurrentUser
      EnableWindow $MultiUser.InstallModePage.AllUsers 0
    ${Else}
      EnableWindow $MultiUser.InstallModePage.CurrentUser 0
    ${EndIf}
    ${NSD_CreateLabel} 0u 105u 300u 35u "Nivaro is already installed in $Existing.$\r$\nSetup will update it in place."
    Pop $0
  ${EndIf}
FunctionEnd

Function DirectoryPre
  ${If} $Existing != ""
    StrCpy $INSTDIR $Existing
  ${ElseIf} $Prior != $MultiUser.InstallMode
    ${If} $MultiUser.InstallMode == AllUsers
      StrCpy $INSTDIR "$PROGRAMFILES64\Nivaro"
    ${Else}
      StrCpy $INSTDIR "$LOCALAPPDATA\Programs\Nivaro"
    ${EndIf}
  ${EndIf}
  StrCpy $Prior $MultiUser.InstallMode
FunctionEnd

Function DirectoryShow
  ${If} $Existing != ""
    EnableWindow $mui.DirectoryPage.Directory 0
    EnableWindow $mui.DirectoryPage.BrowseButton 0
    ${NSD_SetText} $mui.DirectoryPage.Text "Setup will update Nivaro in its existing folder. Your profiles will be kept."
  ${EndIf}
FunctionEnd

Section
  AddSize 85000
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "/oname=Install.exe" ".build\Install.exe"
  DetailPrint "Installing Nivaro in $INSTDIR"
  StrCpy $0 1
  ExecWait '"$PLUGINSDIR\Install.exe" "$MultiUser.InstallMode" "$INSTDIR"' $0
  ${If} $0 != 0
    SetErrorLevel 1
    Abort "Installation did not complete."
  ${EndIf}
  SetOutPath "$INSTDIR"
SectionEnd
