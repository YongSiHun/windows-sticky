#ifndef Platform
  #error Platform required
#endif
#ifndef Repository
  #error Repository required
#endif
#ifndef Runtime
  #error Runtime required
#endif
#ifndef Output
  #error Output required
#endif
#ifndef AppVersion
  #error AppVersion required
#endif

[Setup]
AppId={{A3142C21-8A03-41D8-9EB3-17933227A441}
AppName=Windows Stricky
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\StickyNote
DefaultGroupName=Windows Stricky
PrivilegesRequired=lowest
MinVersion=6.1sp1
#if Platform == "x64"
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
#endif
OutputDir={#Output}
OutputBaseFilename=windows_stricky_setup_{#Platform}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no
UsePreviousLanguage=no
LanguageDetectionMethod=uilanguage
SetupIconFile={#Repository}\src\StickyNote\Assets\App.ico
DisableProgramGroupPage=yes
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\StickyNote.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "korean"; MessagesFile: "compiler:Default.isl,{#Repository}\scripts\Korean.isl"

[CustomMessages]
english.StartupSticky=Start with Windows
korean.StartupSticky=Windows 시작 시 자동 실행
english.UninstallSticky=Uninstall Windows Stricky
korean.UninstallSticky=Windows Stricky 제거
english.RuntimeRestart=Restart Windows, then run this setup again.
korean.RuntimeRestart=Windows를 다시 시작한 뒤 이 설치 파일을 다시 실행해 주세요.
english.RuntimeFailed=.NET Framework installation failed (code %d). Windows 7 requires SP1 and servicing/SHA-2 updates.
korean.RuntimeFailed=.NET Framework 설치에 실패했습니다 (오류 %d). Windows 7은 SP1 및 서비스/SHA-2 업데이트가 필요합니다.
english.RuntimeMissing=Setup couldn’t find .NET Framework 4.8. Restart Windows and run setup again.
korean.RuntimeMissing=.NET Framework 4.8을 확인하지 못했습니다. Windows를 다시 시작한 뒤 설치를 다시 실행해 주세요.
english.RuntimeLaunchFailed=Unable to start the bundled .NET Framework 4.8 installer.
korean.RuntimeLaunchFailed=포함된 .NET Framework 4.8 설치 파일을 실행하지 못했습니다.
english.UninstallCloseFailed=Setup couldn’t close Windows Stricky. Check that your notes are saved, quit the app, and run the uninstaller again.
korean.UninstallCloseFailed=Windows Stricky를 종료하지 못했습니다. 메모가 저장되었는지 확인하고 앱을 종료한 뒤 제거를 다시 실행해 주세요.
english.InstallCloseFailed=Setup couldn’t close Windows Stricky. Check that your notes are saved, quit the app, and run setup again.
korean.InstallCloseFailed=Windows Stricky를 종료하지 못했습니다. 메모가 저장되었는지 확인하고 앱을 종료한 뒤 설치를 다시 실행해 주세요.
english.InstallLaunchFailed=Windows Stricky is installed. Open it from the desktop shortcut.
korean.InstallLaunchFailed=설치를 완료했습니다. 바탕화면 바로가기로 Windows Stricky를 열어 주세요.
english.StartupPreferenceFailed=Setup couldn’t save your Windows startup preference.
korean.StartupPreferenceFailed=Windows 자동 실행 설정을 저장하지 못했습니다.
english.StartupRegisterFailed=Setup couldn’t register Windows Stricky to start with Windows.
korean.StartupRegisterFailed=Windows Stricky의 자동 실행을 등록하지 못했습니다.

[Files]
Source: "{#Repository}\src\StickyNote\bin\{#Platform}\Release\StickyNote.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Repository}\src\StickyNote\bin\{#Platform}\Release\StickyNote.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Runtime}"; DestName: "net48.exe"; Flags: dontcopy
Source: "{#Repository}\src\StickyNote\bin\{#Platform}\Release\StickyNote.exe"; DestName: "StickyNoteShutdown.exe"; Flags: dontcopy
Source: "{#Repository}\src\StickyNote\bin\{#Platform}\Release\StickyNote.exe.config"; DestName: "StickyNoteShutdown.exe.config"; Flags: dontcopy

[Icons]
Name: "{userprograms}\Windows Stricky"; Filename: "{app}\StickyNote.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Windows Stricky"; Filename: "{app}\StickyNote.exe"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallSticky}"; Filename: "{uninstallexe}"

[InstallDelete]
Type: files; Name: "{userprograms}\Sticky Note\Sticky Note.lnk"
Type: files; Name: "{userprograms}\Sticky Note\Sticky Note 제거.lnk"
Type: files; Name: "{userprograms}\Sticky Note\Uninstall Sticky Note.lnk"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "StickyNote"; Flags: uninsdeletevalue
Root: HKCU32; Subkey: "Software\StickyNote"; ValueType: none; ValueName: "InstallStartupEnabled"; Flags: uninsdeletevalue

[Code]
var
  FinishOptions: TNewCheckListBox;
  FinishOptionsPositioned: Boolean;

// EXIT: save and close the app before removing installed files.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Code: Integer;
begin
  if CurUninstallStep <> usUninstall then Exit;
  if not FileExists(ExpandConstant('{app}\StickyNote.exe')) then Exit;
  if Exec(ExpandConstant('{app}\StickyNote.exe'), '--shutdown', ExpandConstant('{app}'),
    SW_HIDE, ewWaitUntilTerminated, Code) then
  begin
    if Code = 0 then Exit;
  end;
  SuppressibleMsgBox(CustomMessage('UninstallCloseFailed'), mbError, MB_OK, IDOK);
  Abort;
end;

// UI: initialize the optional startup checkbox.
procedure InitializeWizard;
begin
  // Keep startup optional; every successful install launches the updated application.
  FinishOptions := TNewCheckListBox.Create(WizardForm);
  FinishOptions.Parent := WizardForm.FinishedPage;
  FinishOptions.Font.Assign(WizardForm.Font);
  if FinishOptions.Font.Size < 10 then FinishOptions.Font.Size := 10;
  FinishOptions.Color := WizardForm.RunList.Color;
  FinishOptions.BorderStyle := bsNone;
  FinishOptions.MinItemHeight := ScaleY(28);
  FinishOptions.AddCheckBox(CustomMessage('StartupSticky'), '', 0,
    True, True, False, True, nil);
  FinishOptions.Visible := False;
end;

// UI: place the startup checkbox on the completion page.
procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID <> wpFinished then Exit;
  // Leave the installer's restart radio buttons and their layout intact.
  if WizardForm.YesRadio.Visible then Exit;
  if not FinishOptionsPositioned then
  begin
    FinishOptions.SetBounds(WizardForm.RunList.Left,
      WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(12),
      WizardForm.RunList.Width, ScaleY(32));
    FinishOptionsPositioned := True;
  end;
  WizardForm.RunList.Visible := False;
  FinishOptions.Visible := True;
end;

// SETUP: pass the finished-page choice to the app without editing JSON in Pascal.
procedure SaveStartupChoice;
var
  Enabled: Cardinal;
begin
  Enabled := 0;
  if FinishOptions.Checked[0] then Enabled := 1;
  if not RegWriteDWordValue(HKCU32, 'Software\StickyNote', 'InstallStartupEnabled', Enabled) then
    RaiseException(CustomMessage('StartupPreferenceFailed'));
  if FinishOptions.Checked[0] then
  begin
    if not RegWriteStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run',
      'StickyNote', '"' + ExpandConstant('{app}\StickyNote.exe') + '" --startup') then
      RaiseException(CustomMessage('StartupRegisterFailed'));
  end
  else
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'StickyNote');
end;

// SETUP: apply the startup choice and launch the installed app.
procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  // Silent installs and interrupted finished pages retain the checked default.
  if CurStep = ssPostInstall then SaveStartupChoice;
  // ssDone follows the finished-page startup choice and also runs in silent setup.
  if CurStep = ssDone then
  begin
    if not ExecAsOriginalUser(ExpandConstant('{app}\StickyNote.exe'), '',
      ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code) then
      SuppressibleMsgBox(CustomMessage('InstallLaunchFailed'), mbError, MB_OK, IDOK);
  end;
end;

// CFG: record the confirmed choice on the final page.
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = wpFinished then
  begin
    SaveStartupChoice;
  end;
end;

// NET: 4.8 or newer; 32-bit registry view works on x86/x64.
function HasFramework: Boolean;
var
  Release: Cardinal;
begin
  Result := False;
  if not RegQueryDWordValue(HKLM32, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) then Exit;
  Result := Release >= 528040;
end;

// RC: separate success, restart and failure outcomes.
function RuntimeResult(Code: Integer; var NeedsRestart: Boolean): String;
begin
  Result := '';
  if (Code = 3010) or (Code = 1641) then
  begin
    NeedsRestart := True;
    Result := CustomMessage('RuntimeRestart');
    Exit;
  end;
  if Code <> 0 then
  begin
    Result := Format(CustomMessage('RuntimeFailed'), [Code]);
    Exit;
  end;
  if not HasFramework then Result := CustomMessage('RuntimeMissing');
end;

// NET: embedded offline prerequisite; elevation only when needed.
function InstallFramework(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if HasFramework then Exit;
  ExtractTemporaryFile('net48.exe');
  if not ShellExec('runas', ExpandConstant('{tmp}\net48.exe'), '/q /norestart', '', SW_HIDE, ewWaitUntilTerminated, Code) then
  begin
    Result := CustomMessage('RuntimeLaunchFailed');
    Exit;
  end;
  Result := RuntimeResult(Code, NeedsRestart);
end;

// EXIT: let the running app save before setup replaces its executable.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := InstallFramework(NeedsRestart);
  if Result <> '' then Exit;
  ExtractTemporaryFile('StickyNoteShutdown.exe');
  ExtractTemporaryFile('StickyNoteShutdown.exe.config');
  Result := CustomMessage('InstallCloseFailed');
  if ExecAsOriginalUser(ExpandConstant('{tmp}\StickyNoteShutdown.exe'), '--shutdown',
    ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code) then
  begin
    if Code = 0 then Result := '';
  end;
end;
