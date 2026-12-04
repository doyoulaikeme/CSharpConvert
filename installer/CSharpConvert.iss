; CSharpConvert 安装包脚本（Inno Setup 6）
;
; 编译（仓库根目录执行，先 .\publish.ps1 生成 dist\）：
;   ISCC.exe installer\CSharpConvert.iss                  -> 常规安装包（需系统已有 .NET 4.8）
;   ISCC.exe /DBUNDLE_DOTNET installer\CSharpConvert.iss  -> 内置 .NET 4.8 离线安装包
;
; 可选覆盖：/DPkgDir="D:\某处\发布目录"  /DBuildDir="D:\某处"  /DOutDir="D:\输出目录"

#define MyAppName "CSharpConvert"
#define MyAppVersion "1.0.0"
#define MyAppExeName "CsConvertGui.exe"

#ifndef PkgDir
  #define PkgDir "..\dist"
#endif
#ifndef BuildDir
  #define BuildDir "."
#endif
#ifndef OutDir
  #define OutDir "..\release"
#endif

#ifdef BUNDLE_DOTNET
  #define OutName "CSharpConvert-Setup-1.0.0-with-dotnet48"
#else
  #define OutName "CSharpConvert-Setup-1.0.0"
#endif

[Setup]
AppId={{B4D2E7A1-6C3F-4F8B-9E52-7A1C0D3B8F64}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=CSharpConvert
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir={#OutDir}
OutputBaseFilename={#OutName}
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=6.1sp1
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no
InfoBeforeFile={#BuildDir}\安装前须知.txt
VersionInfoVersion=1.0.0.0
VersionInfoDescription={#MyAppName} 安装程序
VersionInfoProductName={#MyAppName}

[Languages]
Name: "cn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: checkedonce

[Files]
Source: "{#PkgDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
#ifdef BUNDLE_DOTNET
Source: "{#BuildDir}\ndp48-x86-x64-allos-enu.exe"; DestDir: "{tmp}"; Flags: dontcopy deleteafterinstall
#endif

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\使用说明"; Filename: "{app}\使用说明.html"
Name: "{group}\风险提示"; Filename: "{app}\风险提示.html"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
#ifdef BUNDLE_DOTNET
Filename: "{tmp}\ndp48-x86-x64-allos-enu.exe"; Parameters: "/q /norestart"; \
  StatusMsg: "正在安装 .NET Framework 4.8（约 1-3 分钟，请勿关闭）..."; \
  Flags: waituntilterminated; Check: NeedDotNet48
#endif
Filename: "{app}\{#MyAppExeName}"; Description: "立即启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\使用说明.html"; Description: "打开使用说明"; Flags: shellexec nowait postinstall skipifsilent unchecked
Filename: "{app}\风险提示.html"; Description: "打开风险提示"; Flags: shellexec nowait postinstall skipifsilent unchecked

[Code]
const
  Net48ReleaseMin = 528040;

function Net48Installed: Boolean;
var
  Release: Cardinal;
begin
  Result := False;
  if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) then
    Result := Release >= Net48ReleaseMin;
end;

function NeedDotNet48: Boolean;
begin
  Result := not Net48Installed;
end;

function InitializeSetup: Boolean;
var
  ErrCode: Integer;
begin
  Result := True;
  if Net48Installed then
    Exit;

#ifdef BUNDLE_DOTNET
  MsgBox('未检测到 .NET Framework 4.8。' + #13#10 +
         '本安装包已内置离线安装程序，点击“下一步”后会先自动安装（约 1-3 分钟），再安装 CSharpConvert。',
         mbInformation, MB_OK);
#else
  if MsgBox('未检测到 .NET Framework 4.8，CSharpConvert 需要它才能运行。' + #13#10#13#10 +
            '是否现在打开官方下载页？（安装完成后可重新运行本安装包）',
            mbConfirmation, MB_YESNO) = IDYES then
  begin
    ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet-framework/net48', '', '',
              SW_SHOWNORMAL, ewNoWait, ErrCode);
  end;
#endif
end;

#ifdef BUNDLE_DOTNET
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if NeedDotNet48 then
    ExtractTemporaryFile('ndp48-x86-x64-allos-enu.exe');
end;
#endif