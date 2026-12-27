; Installer of Perlia, made with Inno Setup 6.7 or later:
;   ISCC.exe [/DPcre2Dir=C:\pcre2] tools\installer\Perlia.iss    ->  build\Perlia-Setup-<version>.exe
; It holds the window, the engine, the language adapter and the program of the dictation, not the models: Perlia downloads them.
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

; The dictation: parakeet-cli and its libraries from https://github.com/ggml-org/whisper.cpp/releases/tag/b5907, whisper-bin-x64.zip
; (SHA-256 ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b), with the Visual C++ runtime 14.44.35112 that they need,
; from VC\Redist\MSVC of Visual Studio 2022
#if GetSHA256OfFile(Build + "\dictation\ggml-base.dll") != "8d39c07aa87336605b9f635a620dca54717a05ee469a0a8360a98548c13f79f0" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-alderlake.dll") != "ad8f82b0844638d32ae3430164253c2959c6ced3df91dfe537bf4a4659a78192" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-cannonlake.dll") != "ee77279108cabd969f343d59e1b276cd4865e253fd9a95ff2964a3ffc8deb1e1" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-cascadelake.dll") != "5fc36128c3fd4bdd9695a15a6fb107f0ddae8dfdfff5ebeb2c164cb86fab6c44" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-haswell.dll") != "4f73242546d21ac9d969d7f0b65b59425b6735f200a282217e4bcdb1241b7412" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-icelake.dll") != "0c81fb0c1eb667d16704db6769746452204765948e0acccf5a4ac0c24d48de87" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-sandybridge.dll") != "7359322839c10611644a5f4905ae2bf94727f0d75199f7952c0156bbc07428a4" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-skylakex.dll") != "1677c24c9dfc47e78af1a23151c39d7275198bc6195c6d3c6b303ab845527d48" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-sse42.dll") != "12750ca1f363f89aac65897eec07e263f529fd4935d0ee12922663c7904b95e2" || \
    GetSHA256OfFile(Build + "\dictation\ggml-cpu-x64.dll") != "c693e520294a5c4c664676d32a5adbd4dd4afc737abd7f722299833d46807ad1" || \
    GetSHA256OfFile(Build + "\dictation\ggml.dll") != "854b3c776bf7b5dfe12dc64206a81fece241582d49adff87346b934e1f006361" || \
    GetSHA256OfFile(Build + "\dictation\msvcp140.dll") != "0f885b509a685d2bbfa652fed26b5fb31d88fbdab0a978c641d1c7b8aa460aa9" || \
    GetSHA256OfFile(Build + "\dictation\parakeet-cli.exe") != "a03ee67848417c9ccd216a07cb475b0d7e01a1ca79759ecb45208ae595993194" || \
    GetSHA256OfFile(Build + "\dictation\parakeet.dll") != "b6eee996231ea539416e252b84504930231d3dcf7a86df5d89e1ed25b3fd4dfa" || \
    GetSHA256OfFile(Build + "\dictation\vcomp140.dll") != "55aba23cdcd6484fbb06f4155b8ca75adfce7a881f10afd0c49457165e677164" || \
    GetSHA256OfFile(Build + "\dictation\vcruntime140.dll") != "d5e4d9a3e835fa679450145d6a7d94e36573a509317111904d9b3712c30d9066" || \
    GetSHA256OfFile(Build + "\dictation\vcruntime140_1.dll") != "1f2d41c4aa5db0bc33ebf7b66d72943a817d7ce6cbe880502a9403823633093f"
  #error the files of build\dictation are not the versions that were tested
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
en.Kept=Perlia has been removed. Two things stay on this PC, in case you come back:%n%n- the model (44 GB): %1%n- your discussions, your settings and the dictation model, if you used it: %2%n%nDelete these folders yourself if you no longer need them.
fr.Kept=Perlia est désinstallé. Deux choses restent sur ce PC, au cas où vous reviendriez :%n%n- le modèle (44 Go) : %1%n- vos discussions, vos réglages et le modèle de dictée, si vous l’avez utilisé : %2%n%nSupprimez ces dossiers vous-même si vous n’en avez plus besoin.
nl.Kept=Perlia is verwijderd. Twee dingen blijven op deze pc staan, voor het geval je terugkomt:%n%n- het model (44 GB): %1%n- je gesprekken, je instellingen en het dicteermodel, als je het hebt gebruikt: %2%n%nVerwijder deze mappen zelf als je ze niet meer nodig hebt.
de.Kept=Perlia wurde entfernt. Zwei Dinge bleiben auf diesem PC, falls Sie zurückkommen:%n%n- das Modell (44 GB): %1%n- Ihre Chats, Ihre Einstellungen und das Diktiermodell, falls Sie es verwendet haben: %2%n%nLöschen Sie diese Ordner selbst, wenn Sie sie nicht mehr brauchen.
es.Kept=Perlia se ha desinstalado. Dos cosas se quedan en este PC, por si vuelves:%n%n- el modelo (44 GB): %1%n- tus conversaciones, tus ajustes y el modelo de dictado, si lo has usado: %2%n%nBorra estas carpetas si ya no las necesitas.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked; Check: not OldIcon
; Already ticked for who had the icon of Grillon
Name: "keepicon"; Description: "{cm:CreateDesktopIcon}"; Check: OldIcon

[Files]
Source: "{#Build}\Perlia.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Build}\extensa.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Build}\{#Adapter}\adapter_model.safetensors"; DestDir: "{app}\{#Adapter}"; Flags: ignoreversion
Source: "{#Build}\{#Adapter}\adapter_config.json"; DestDir: "{app}\{#Adapter}"; Flags: ignoreversion
Source: "{#Build}\dictation\*.exe"; DestDir: "{app}\dictation"; Flags: ignoreversion
Source: "{#Build}\dictation\*.dll"; DestDir: "{app}\dictation"; Flags: ignoreversion
Source: "{#Root}\tools\installer\LICENSE-whisper.cpp.txt"; DestDir: "{app}"; Flags: ignoreversion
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
  if CurUninstallStep <> usPostUninstall then Exit;
  Data := ExpandConstant('{localappdata}\perlia');
  DelTree(Data + '\rules', True, True, True);  // what the engine has read of its instructions: of no use to another program
  if UninstallSilent then Exit;
  if LoadStringsFromFile(Data + '\launcher.ini', Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
      if Pos('model=', Lines[I]) = 1 then Model := Copy(Lines[I], 7, Length(Lines[I]));
  if (Model <> '') and DirExists(Model) then
    MsgBox(FmtMessage(CustomMessage('Kept'), [Model, Data]), mbInformation, MB_OK);
end;
