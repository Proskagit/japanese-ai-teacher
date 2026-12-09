; Установщик Japanese AI Teacher для Windows 10 1809+ и Windows 11, 64 бит. Собирает scripts\windows-app.ps1.
; Без прав администратора, для текущего пользователя. Движки (около 12 ГБ) программа скачивает сама при первом запуске.
; Удаление: «Параметры → Приложения». Без вопросов: unins000.exe /VERYSILENT оставляет прогресс, с ключом /ALL удаляет и его.
#ifndef AppVersion
  #define AppVersion "0.1.3"
#endif

[Setup]
AppId=JapaneseAITeacher
AppName=Japanese AI Teacher
AppVersion={#AppVersion}
AppVerName=Japanese AI Teacher {#AppVersion}
AppPublisher=Japanese AI Teacher
AppPublisherURL=https://github.com/Proskagit/japanese-ai-teacher
DefaultDirName={localappdata}\Programs\JapaneseAITeacher
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=JapaneseAITeacher-Setup-win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\JapaneseCompanion.Desktop\Assets\icon.ico
UninstallDisplayIcon={app}\JapaneseAITeacher.exe
UninstallDisplayName=Japanese AI Teacher
; Программа держит этот мьютекс: установщик попросит её закрыть.
AppMutex=JapaneseAITeacher
CloseApplications=yes

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Обновление: файлы прежней версии, которых нет в новой, не остаются. Прогресс и движки лежат в другой папке.
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "..\dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Japanese AI Teacher"; Filename: "{app}\JapaneseAITeacher.exe"; Comment: "Японский для поездки: разговор голосом"
Name: "{autodesktop}\Japanese AI Teacher"; Filename: "{app}\JapaneseAITeacher.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\JapaneseAITeacher.exe"; Description: "{cm:LaunchProgram,Japanese AI Teacher}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Движки и модели распознавания страниц, которые NDLOCR-Lite скачивает при первом импорте.
Type: filesandordirs; Name: "{localappdata}\JapaneseAITeacher\engines"
Type: filesandordirs; Name: "{localappdata}\ndlocr-lite"
Type: filesandordirs; Name: "{app}"

[Code]
function HasParam(Name: String): Boolean;
var I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Прежняя установка скриптом PowerShell: её строку в «Приложениях» заменяет эта.
  if CurStep = ssPostInstall then
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\JapaneseAITeacher');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Data: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  Data := ExpandConstant('{localappdata}\JapaneseAITeacher');
  if not DirExists(Data) then Exit;
  if HasParam('/ALL') or (not UninstallSilent and (MsgBox('Ваш прогресс хранится в ' + Data + ': занятия, слова, настройки, вход в ChatGPT и Яндекс.' + #13#10#13#10 +
    'Удалить и его? Если оставить, новая установка его подхватит. Резервные копии, которые вы сохраняли сами, и копия на Яндекс Диске не удаляются.',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES)) then
    DelTree(Data, True, True, True);
end;
