; 星空汉化 · Gaea 3 中文化 v1.0.0
; 运行时注入方案：Gaea.exe 启动器 + GaeaZh.dll (DOTNET_STARTUP_HOOKS) + GaeaZhNative.dll + 词典

[Setup]
AppId={{DDD35426-333C-46F8-8DD6-755094299F99}
AppName=星空汉化 · Gaea 3 中文化
AppVersion=1.0.0
AppVerName=星空汉化 · Gaea 3 中文化 1.0.0
AppPublisher=星空汉化
AppPublisherURL=https://space.bilibili.com/177308205
AppSupportURL=https://space.bilibili.com/177308205
DefaultDirName={code:GetGaeaDir}
AppendDefaultDirName=no
DefaultGroupName=星空汉化
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=admin
UsePreviousAppDir=no
UsePreviousGroup=no
UsePreviousTasks=no
UsePreviousSetupType=no
UsePreviousLanguage=no
OutputDir=dist
OutputBaseFilename=Gaea3-zh-CN-Setup_v1.0.0
InfoBeforeFile=readme_preview.txt
; 安装包图标使用 Inno Setup 默认图标（不写 SetupIconFile）
UninstallDisplayIcon={app}\Gaea.exe
UninstallDisplayName=星空汉化 · Gaea 3 中文化
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
VersionInfoVersion=1.0.0.0
VersionInfoDescription=Gaea 3 中文化补丁
VersionInfoProductName=星空汉化 · Gaea 3 中文化

[Languages]
Name: "chs"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "payload\Gaea.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "payload\GaeaZh.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "payload\0Harmony.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "payload\GaeaZhNative.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "payload\GaeaZh-dict\*"; DestDir: "{app}\GaeaZh-dict"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "payload\说明.txt"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
Type: filesandordirs; Name: "{app}\GaeaZh-dict"

[Code]
procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  Confirm := False;
end;

function VersionPart(S: string; Index: Integer): Integer;
var
  I, N: Integer;
  Part: string;
begin
  Result := 0;
  N := 0;
  Part := '';
  for I := 1 to Length(S) do
  begin
    if S[I] = '.' then
    begin
      Inc(N);
      if N = Index then
      begin
        Result := StrToIntDef(Part, 0);
        Exit;
      end;
      Part := '';
    end
    else
      Part := Part + S[I];
  end;
  Inc(N);
  if N = Index then
    Result := StrToIntDef(Part, 0);
end;

function CompareVer(A, B: string): Integer;
var
  I, PA, PB: Integer;
begin
  for I := 1 to 4 do
  begin
    PA := VersionPart(A, I);
    PB := VersionPart(B, I);
    if PA <> PB then
    begin
      if PA > PB then
        Result := 1
      else
        Result := -1;
      Exit;
    end;
  end;
  Result := 0;
end;

function VersionFileOf(Dir: string): string;
var
  V: string;
begin
  Result := '';
  V := '';
  if FileExists(Dir + '\Gaea.real.exe') then
  begin
    if GetVersionNumbersString(Dir + '\Gaea.real.exe', V) then
      Result := V;
  end
  else if FileExists(Dir + '\Gaea.exe') then
  begin
    if GetVersionNumbersString(Dir + '\Gaea.exe', V) then
      Result := V;
  end;
end;

procedure Consider(Dir: string; var Best: string; var BestVer: string);
var
  V: string;
begin
  if not FileExists(Dir + '\Gaea.dll') then
    Exit;
  if not FileExists(Dir + '\Gaea.exe') then
    Exit;
  V := VersionFileOf(Dir);
  // 本安装包只用于 Gaea 3：版本号可知且主版本不是 3 的目录不选
  if (V <> '') and (VersionPart(V, 1) <> 3) then
    Exit;
  if (Best = '') or (CompareVer(V, BestVer) > 0) then
  begin
    Best := Dir;
    BestVer := V;
    Log('候选 Gaea 3 目录: ' + Dir + ' 版本 ' + V);
  end;
end;

function SkipDriveDir(const Name: string): Boolean;
var
  N: string;
begin
  N := Lowercase(Name);
  Result := (N = 'windows') or (N = '$recycle.bin') or (N = 'system volume information') or
            (N = 'programdata') or (N = 'users') or (N = 'perflogs') or (N = 'recovery') or
            (N = 'msocache') or (N = 'config.msi') or (N = 'documents and settings') or
            (N = 'program files') or (N = 'program files (x86)');
end;

procedure ScanDir(const Base: string; var Best: string; var BestVer: string);
var
  FindRec: TFindRec;
begin
  if not DirExists(Base) then
    Exit;
  if FindFirst(Base + '\*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
            Consider(Base + '\' + FindRec.Name, Best, BestVer);
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

// 浅扫 Depth 层子目录（例如盘符根目录 2 层：D:\3D\Gaea 3）
procedure ScanDeep(const Base: string; Depth: Integer; SkipSystem: Boolean; var Best: string; var BestVer: string);
var
  FindRec: TFindRec;
  Child: string;
begin
  if (Depth <= 0) or (not DirExists(Base)) then
    Exit;
  if FindFirst(Base + '\*', FindRec) then
  begin
    try
      repeat
        if ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and
           (FindRec.Name <> '.') and (FindRec.Name <> '..') then
        begin
          if (not SkipSystem) or (not SkipDriveDir(FindRec.Name)) then
          begin
            Child := Base + '\' + FindRec.Name;
            Consider(Child, Best, BestVer);
            if Depth > 1 then
              ScanDeep(Child, Depth - 1, False, Best, BestVer);
          end;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function GetDriveTypeW(Root: string): Cardinal; external 'GetDriveTypeW@kernel32.dll stdcall';

procedure ScanDrives(var Best: string; var BestVer: string);
var
  I: Integer;
  Root: string;
begin
  for I := Ord('C') to Ord('Z') do
  begin
    Root := Chr(I) + ':\';
    // DRIVE_FIXED = 3：只扫本地固定磁盘，避免碰光驱/网络盘/可移动盘时卡顿
    if GetDriveTypeW(Root) = 3 then
      ScanDeep(Root, 2, True, Best, BestVer);
  end;
end;

procedure ScanRegistry(Root: Integer; const SubKey: string; var Best: string; var BestVer: string);
var
  Names: TArrayOfString;
  I: Integer;
  DN, Loc: string;
begin
  if not RegGetSubkeyNames(Root, SubKey, Names) then
    Exit;
  for I := 0 to GetArrayLength(Names) - 1 do
  begin
    DN := '';
    Loc := '';
    if RegQueryStringValue(Root, SubKey + '\' + Names[I], 'DisplayName', DN) and
       RegQueryStringValue(Root, SubKey + '\' + Names[I], 'InstallLocation', Loc) then
    begin
      if (Pos('Gaea', DN) > 0) or (Pos('星空', DN) > 0) then
      begin
        Loc := RemoveBackslashUnlessRoot(Loc);
        if DirExists(Loc) then
          Consider(Loc, Best, BestVer);
      end;
    end;
  end;
end;

function GetGaeaDir(Param: string): string;
var
  Best, BestVer, Base: string;
begin
  Best := '';
  BestVer := '';
  Base := ExpandConstant('{localappdata}\Programs\QuadSpinner');
  ScanDir(Base, Best, BestVer);
  ScanRegistry(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall', Best, BestVer);
  ScanRegistry(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall', Best, BestVer);
  ScanRegistry(HKLM, 'Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall', Best, BestVer);
  // 注册表里没有时，再浅扫常见安装位置（Program Files 两层、各固定磁盘根目录两层）
  if Best = '' then
  begin
    ScanDeep(ExpandConstant('{autopf}'), 2, False, Best, BestVer);
    if Best = '' then
      ScanDrives(Best, BestVer);
  end;
  if Best <> '' then
    Result := Best
  else if DirExists(Base + '\Gaea 3') then
    Result := Base + '\Gaea 3'
  else
    Result := Base;
  Log('Gaea 安装目录: ' + Result);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  V: string;
begin
  Result := True;
  if CurPageID = wpSelectDir then
  begin
    if WizardSilent then
    begin
      Log('静默安装：跳过目录校验 ' + WizardDirValue);
      Exit;
    end;
    if not (FileExists(WizardDirValue + '\Gaea.exe') or FileExists(WizardDirValue + '\Gaea.real.exe')) then
    begin
      MsgBox('这个目录里没有找到 Gaea.exe，请选择 Gaea 3 的安装目录（Gaea.exe 所在的那一层）。', mbError, MB_OK);
      Result := False;
    end
    else if not FileExists(WizardDirValue + '\Gaea.dll') then
    begin
      MsgBox('这个目录看起来不是 Gaea 3 的安装目录（缺少 Gaea.dll）。', mbError, MB_OK);
      Result := False;
    end
    else
    begin
      V := VersionFileOf(WizardDirValue);
      if (V <> '') and (VersionPart(V, 1) <> 3) then
      begin
        MsgBox('这个目录里的 Gaea 版本是 ' + V + '，不是 Gaea 3。请选择 Gaea 3 的安装目录。', mbError, MB_OK);
        Result := False;
      end;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  AppDir: string;
begin
  if CurStep = ssInstall then
  begin
    AppDir := ExpandConstant('{app}');
    if not FileExists(AppDir + '\Gaea.real.exe') then
    begin
      if not RenameFile(AppDir + '\Gaea.exe', AppDir + '\Gaea.real.exe') then
      begin
        MsgBox('无法备份原版 Gaea.exe。请确认 Gaea 已经完全退出后再试。', mbError, MB_OK);
        Abort;
      end;
      Log('已备份原版 Gaea.exe -> Gaea.real.exe');
    end
    else
      Log('检测到已有 Gaea.real.exe，跳过备份（升级安装）。');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  AppDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    AppDir := ExpandConstant('{app}');
    if FileExists(AppDir + '\Gaea.real.exe') then
    begin
      if FileExists(AppDir + '\Gaea.exe') then
        DeleteFile(AppDir + '\Gaea.exe');
      if RenameFile(AppDir + '\Gaea.real.exe', AppDir + '\Gaea.exe') then
        Log('已还原 Gaea.exe')
      else
        MsgBox('未能还原 Gaea.exe，请手动把 Gaea.real.exe 改名为 Gaea.exe。', mbError, MB_OK);
    end;
    RemoveDir(AppDir + '\GaeaZh-dict');
  end;
end;
