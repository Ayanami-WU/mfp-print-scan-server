Unicode true
RequestExecutionLevel admin
ManifestDPIAware true
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "LogicLib.nsh"
!define APP "MFP LAN · Ayanami"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\MfpLanAyanami"
!define MUI_ICON "assets\mfp.ico"
!define MUI_UNICON "assets\mfp.ico"
Name "${APP}"
OutFile "${RESULT}"
InstallDir "$PROGRAMFILES64\MFP LAN Ayanami"
SetCompressor /SOLID lzma
SetCompressorDictSize 32
SetDatablockOptimize on
CRCCheck force
ShowInstDetails show
ShowUninstDetails show
VIProductVersion "${RELEASE}.0"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "ProductVersion" "${RELEASE}"
VIAddVersionKey "FileVersion" "${RELEASE}.0"
VIAddVersionKey "LegalCopyright" "MFP LAN contributors · based on MFP Print & Scan Server by Bogdan Shatik"
VIAddVersionKey "FileDescription" "MFP LAN · Windows x64 USB 打印与扫描桥接安装程序"

!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "安装 MFP LAN · Ayanami"
!define MUI_WELCOMEPAGE_TEXT "请在 USB 打印机连接的 Windows 主机上安装。$\r$\n$\r$\n安装前请等打印和扫描完成。程序会暂停旧版 MFP 任务，沿用原有配置并启用新版开机任务。请保留旧版，以便卸载时恢复。$\r$\n$\r$\n首次全新安装将启用局域网打印与扫描，只为专用网络和域网络中的本地子网创建防火墙规则。请仅在可信网络使用。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${PAYLOAD}\LICENSE"
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "打印与扫描服务已启动"
!define MUI_FINISHPAGE_TEXT "绫波丽打印机与扫描仪图标已内置。可以从开始菜单打开“设备设置”，修改名称、图标和打印颜色。其他电脑只需在系统中添加打印机。"
!define MUI_FINISHPAGE_RUN "$INSTDIR\MfpSettings.exe"
!define MUI_FINISHPAGE_RUN_TEXT "打开设备设置"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除新版程序和任务，并按安装前的记录恢复原版任务。配置、扫描结果、日志及打印历史均会保留。请确认没有进行中的工作。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "需要 64 位 Windows 10 或 Windows 11。"
    Abort
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "此版本需要 Windows 10 或更新版本。"
    Abort
  ${EndIf}
  SetRegView 64
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 461808
    MessageBox MB_ICONSTOP "需要 .NET Framework 4.7.2 或更高版本，请先完成 Windows 更新。"
    Abort
  ${EndIf}
  StrCpy $INSTDIR "$PROGRAMFILES64\MFP LAN Ayanami"
  IfFileExists "$INSTDIR\*.*" 0 done
    MessageBox MB_ICONSTOP "安装目录已经存在。请在开始菜单打开 MFP LAN，升级本定制版前请先卸载已安装的定制版。原版 MFP Print && Scan Server 请保留。"
    Abort
  done:
FunctionEnd

Section "MFP LAN"
  SetShellVarContext all
  SetRegView 64
  StrCpy $INSTDIR "$PROGRAMFILES64\MFP LAN Ayanami"
  SetOutPath "$INSTDIR"
  SetOverwrite off
  File /r "${PAYLOAD}\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\MFP LAN"
  CreateShortCut "$SMPROGRAMS\MFP LAN\设备设置.lnk" "$INSTDIR\MfpSettings.exe"
  CreateShortCut "$SMPROGRAMS\MFP LAN\卸载 MFP LAN.lnk" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "${UNKEY}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${UNKEY}" "DisplayIcon" "$INSTDIR\MfpSettings.exe"
  WriteRegStr HKLM "${UNKEY}" "DisplayVersion" "${RELEASE}"
  WriteRegStr HKLM "${UNKEY}" "Publisher" "Ayanami-WU"
  WriteRegStr HKLM "${UNKEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegStr HKLM "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegDWORD HKLM "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNKEY}" "NoRepair" 1
  DetailPrint "正在检查打印队列和配置，启动新版服务…"
  ClearErrors
  StrCpy $0 1
  ExecWait '"$INSTDIR\MfpSettings.exe" /install' $0
  IfErrors failed
  StrCmp $0 0 done
  failed:
    IfFileExists "$INSTDIR\installation.json" needsRepair
    Call cleanup
    MessageBox MB_ICONSTOP "安装没有完成，请根据上方提示排查。原有设备配置保留。"
    SetErrorLevel 1
    Abort
  needsRepair:
    MessageBox MB_ICONSTOP "服务切换未完成。请保留安装目录，解决提示的问题后通过开始菜单卸载 MFP LAN。"
    SetErrorLevel 2
    Abort
  done:
SectionEnd

!macro REMOVEAPP
  SetShellVarContext all
  SetRegView 64
  SetOutPath "$TEMP"
  Delete "$SMPROGRAMS\MFP LAN\设备设置.lnk"
  Delete "$SMPROGRAMS\MFP LAN\卸载 MFP LAN.lnk"
  RMDir "$SMPROGRAMS\MFP LAN"
  DeleteRegKey HKLM "${UNKEY}"
  !include "${PAYLOAD}\..\cleanup.nsh"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
!macroend

Function cleanup
  !insertmacro REMOVEAPP
FunctionEnd

Section "Uninstall"
  SetRegView 64
  StrCpy $INSTDIR "$PROGRAMFILES64\MFP LAN Ayanami"
  IfFileExists "$INSTDIR\installation.json" 0 clean
  StrCpy $0 1
  ClearErrors
  ExecWait '"$INSTDIR\MfpSettings.exe" /uninstall' $0
  IfErrors failed
  StrCmp $0 0 clean
  failed:
    MessageBox MB_ICONSTOP "卸载未完成，程序文件已保留。请关闭设置窗口，确认原任务仍在后重试。"
    SetErrorLevel 1
    Abort
  clean:
    !insertmacro REMOVEAPP
SectionEnd
