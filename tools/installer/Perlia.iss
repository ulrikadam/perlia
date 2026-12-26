; Installer of Perlia, made with Inno Setup 6.7 or later:
;   ISCC.exe [/DPcre2Dir=C:\pcre2] tools\installer\Perlia.iss    ->  build\Perlia-Setup-<version>.exe
; It holds the window, the engine and the language adapter, not the model: Perlia downloads it.
; It installs for the current user, without administrator rights.

#define Root SourcePath + "..\.."
#define Build Root + "\build"
#define Adapter "Qwen4-35B-A3B-Multilingual-Fix-LoRA"
#ifndef Pcre2Dir
  #define Pcre2Dir "C:\pcre2"
#endif
#define Version RemoveFileExt(GetVersionNumbersString(Build + "\Perlia.exe"))

; https://huggingface.co/LPFchan/Qwen4-35B-A3B-Multilingual-Fix-LoRA, revision 7aa8b663942e660f6b672b4584799778d4dac50c, folder peft
#if GetSHA256OfFile(Build + "\" + Adapter + "\adapter_model.safetensors") != "44c9f9d63173599aee0dc6cde6e71a9063450079a50f1046540afb52ec2b6ba7"
  #error adapter_model.safetensors is not the version that was tested
#endif
#if GetSHA256OfFile(Build + "\" + Adapter + "\adapter_config.json") != "1cd436a4aa52163a4912aa2df58c50699f6610045667366bbed3e3f9a838a353"
  #error adapter_config.json is not the version that was tested
#endif

[Setup]
AppId={{38405AEE-AF42-4F86-AD65-9D37B69E47AC}
AppName=Perlia
AppVersion={#Version}
AppPublisher=ulrikadam
VersionInfoVersion={#Version}
DefaultDirName={autopf}\Perlia
DefaultGroupName=Perlia
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
; Windows 10 1903, the first with .NET Framework 4.8
MinVersion=10.0.18362
AppMutex=Perlia,Grillon
SetupIconFile={#Root}\tools\launcher\Launcher.ico
UninstallDisplayIcon={app}\Perlia.exe
WizardStyle=modern dynamic
Compression=lzma2/max
SolidCompression=yes
OutputDir={#Build}
OutputBaseFilename=Perlia-Setup-{#Version}

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[CustomMessages]
en.Kept=Perlia has been removed. Two things stay on this PC, in case you come back:%n%n- the model (44 GB): %1%n- your discussions and settings: %2%n%nDelete these folders yourself if you no longer need them.
fr.Kept=Perlia est désinstallé. Deux choses restent sur ce PC, au cas où vous reviendriez :%n%n- le modèle (44 Go) : %1%n- vos discussions et vos réglages : %2%n%nSupprimez ces dossiers vous-même si vous n’en avez plus besoin.
nl.Kept=Perlia is verwijderd. Twee dingen blijven op deze pc staan, voor het geval je terugkomt:%n%n- het model (44 GB): %1%n- je gesprekken en instellingen: %2%n%nVerwijder deze mappen zelf als je ze niet meer nodig hebt.
de.Kept=Perlia wurde entfernt. Zwei Dinge bleiben auf diesem PC, falls Sie zurückkommen:%n%n- das Modell (44 GB): %1%n- Ihre Chats und Einstellungen: %2%n%nLöschen Sie diese Ordner selbst, wenn Sie sie nicht mehr brauchen.
es.Kept=Perlia se ha desinstalado. Dos cosas se quedan en este PC, por si vuelves:%n%n- el modelo (44 GB): %1%n- tus conversaciones y ajustes: %2%n%nBorra estas carpetas si ya no las necesitas.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked; Check: not OldIcon
; Already ticked for who had the icon of Grillon
Name: "keepicon"; Description: "{cm:CreateDesktopIcon}"; Check: OldIcon

[Files]
Source: "{#Build}\Perlia.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Build}\extensa.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Build}\{#Adapter}\adapter_model.safetensors"; DestDir: "{app}\{#Adapter}"; Flags: ignoreversion
Source: "{#Build}\{#Adapter}\adapter_config.json"; DestDir: "{app}\{#Adapter}"; Flags: ignoreversion
Source: "{#Root}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "{#Root}\NOTICE"; DestDir: "{app}"; DestName: "NOTICE.txt"; Flags: ignoreversion
Source: "{#Pcre2Dir}\share\doc\pcre2\LICENCE.md"; DestDir: "{app}"; DestName: "LICENSE-PCRE2.txt"; Flags: ignoreversion

[Icons]
Name: "{group}\Perlia"; Filename: "{app}\Perlia.exe"
Name: "{autodesktop}\Perlia"; Filename: "{app}\Perlia.exe"; Tasks: desktopicon or keepicon

[Run]
Filename: "{app}\Perlia.exe"; Description: "{cm:LaunchProgram,Perlia}"; Flags: nowait postinstall skipifsilent
; After an update asked in the window, which closed for it (tools/launcher/Update.cs)
Filename: "{app}\Perlia.exe"; Flags: nowait; Check: Updating

[Code]
// This program was called Grillon until 26 December 2026. Its installer removes the old one and its shortcuts;
// the window takes over its discussions and settings when it first opens.
const
  Old = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8C1B0C1E-3B0A-4D0B-9C67-6D1F4E2A7B55}_is1';

function OldIcon: Boolean;
begin
  Result := FileExists(ExpandConstant('{autodesktop}\Grillon.lnk'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
  Code: Integer;
begin
  if (CurStep = ssInstall) and RegQueryStringValue(HKCU, Old, 'UninstallString', Command) then
    Exec(RemoveQuotes(Command), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function Updating: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|no}') = 'yes';
end;

// The model is only named, never deleted: its folder may hold other files.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data, Model: String;
  Lines: TArrayOfString;
  I: Integer;
begin
  if (CurUninstallStep <> usPostUninstall) or UninstallSilent then Exit;
  Data := ExpandConstant('{localappdata}\perlia');
  if LoadStringsFromFile(Data + '\launcher.ini', Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
      if Pos('model=', Lines[I]) = 1 then Model := Copy(Lines[I], 7, Length(Lines[I]));
  if (Model <> '') and DirExists(Model) then
    MsgBox(FmtMessage(CustomMessage('Kept'), [Model, Data]), mbInformation, MB_OK);
end;
