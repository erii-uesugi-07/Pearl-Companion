Unicode true
!include "MUI2.nsh"
!include "x64.nsh"
Name "Pearl Companion · 龙娘"
OutFile "${DEST}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\PearlCompanion"
SetCompressor /SOLID lzma
!define MUI_ICON "${ROOT}\assets\Pearl.ico"
!define MUI_UNICON "${ROOT}\assets\Pearl.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "欢迎安装 Pearl Companion"
!define MUI_WELCOMEPAGE_TEXT "桌面上的白龙娘，陪你查看 Codex 对话用量。$\r$\n$\r$\n仅为当前用户安装，无需管理员权限。默认不随系统启动，首次运行可选择是否连接本机 Codex。$\r$\n$\r$\n更新前请先退出公开版龙娘和联动程序。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Pearl.exe"
!define MUI_FINISHPAGE_RUN_TEXT "和龙娘见面"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\PearlCompanion"
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK "请在 64 位 Windows 上安装。"
    Abort
  ${EndIf}
FunctionEnd
!macro CheckRunning
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\PearlContext_PearlPublicV1") p.r0'
  ${If} $0 == 0
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\PearlLink_PearlPublicV1") p.r0'
  ${EndIf}
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OK "请先退出 Pearl Companion 和联动程序 DragonLink，再重试。" /SD IDOK
    Abort
  ${EndIf}
!macroend
Section
  !insertmacro CheckRunning
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  File /r "${RUN}\app\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortCut "$DESKTOP\Pearl Companion.lnk" "$INSTDIR\Pearl.exe"
  CreateShortCut "$SMPROGRAMS\Pearl Companion.lnk" "$INSTDIR\Pearl.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "Pearl Companion · 龙娘"
  WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\Pearl.exe"
  WriteRegStr HKCU "${KEY}" "DisplayVersion" "0.1.1"
  WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
SectionEnd
Section "Uninstall"
  !insertmacro CheckRunning
  SetShellVarContext current
  SetOutPath "$TEMP"
  Delete "$DESKTOP\Pearl Companion.lnk"
  Delete "$SMPROGRAMS\Pearl Companion.lnk"
  DeleteRegKey HKCU "${KEY}"
  !include "${RUN}\remove.nsh"
  RMDir "$INSTDIR\runtime"
  Delete "$INSTDIR\Uninstall.exe"
  ; Windows can briefly retain the original uninstaller or its icon.
  StrCpy $1 10
retryEmpty:
  ClearErrors
  RMDir "$INSTDIR"
  IfErrors 0 done
  Sleep 180
  IntOp $1 $1 - 1
  IntCmp $1 0 done done retryEmpty
done:
SectionEnd
