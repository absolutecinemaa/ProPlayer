; ProPlayer Inno Setup 6 Installer Script
; Build with: iscc /DMyAppVersion=1.0.0 installer\ProPlayer.iss

#ifndef MyAppName
  #define MyAppName "ProPlayer"
#endif
#ifndef MyAppVersion
  #define MyAppVersion "0.7.2-beta"
#endif
#ifndef MyAppPublisher
  #define MyAppPublisher "ProPlayer Contributors"
#endif
#ifndef MyAppURL
  #define MyAppURL "https://github.com/absolutecinemaa/ProPlayer"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\ProPlayer"
#endif

#define MyAppExeName "ProPlayer.exe"
#define ThumbDllName "ProPlayerThumb.dll"
#define ThumbClsid "{{7E4B2A91-6C3D-4F18-9A52-D81F0C3E4B72}"
#define ThumbHandlerIid "{{e357fccd-a995-4576-b01f-234630154e96}"

[Setup]
AppId={{8D4F5C12-9B3E-47A1-B62F-3E1A0D9C5F44}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\dist\installer
OutputBaseFilename=ProPlayer-Setup-x64
SetupIconFile=..\src\ProPlayer\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ChangesAssociations=yes
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no
DisableProgramGroupPage=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[CustomMessages]
; English (default)
english.TaskGroupIntegration=Windows integration:
english.TaskDesktopIcon=Create a &desktop shortcut
english.TaskAssocVideo=Associate &Video files (.mp4, .mov, .mkv, .mxf, .braw, .r3d, ...)
english.TaskAssocAudio=Associate &Audio files (.flac, .mp3, .wav, .ogg, .opus, .m4a, .aac, ...)
english.TaskAssocImage=Associate &Photo, Stills & Camera RAW (.jpg, .png, .heic, .dpx, .exr, .dng, .cr3, .arw, ...)
english.TaskRegThumbs=Enable Windows Explorer &Thumbnails
english.ContextMenuOpen=Open in ProPlayer
english.AppDescription=Fast professional audio, video, and photo player for Windows
english.TypeVideo=ProPlayer Video File
english.TypeAudio=ProPlayer Audio File
english.TypeImage=ProPlayer Image File
english.TypeRaw=ProPlayer RAW File
english.OpenDefaultApps=Open Windows &Default Apps to set .mp4 / .jpg as default

; Russian
russian.TaskGroupIntegration=Интеграция с Windows:
russian.TaskDesktopIcon=Создать ярлык на &рабочем столе
russian.TaskAssocVideo=Ассоциировать &видеофайлы (.mp4, .mov, .mkv, .mxf, .braw, .r3d, ...)
russian.TaskAssocAudio=Ассоциировать &аудиофайлы (.flac, .mp3, .wav, .ogg, .opus, .m4a, .aac, ...)
russian.TaskAssocImage=Ассоциировать &фото, стиллы и RAW (.jpg, .png, .heic, .dpx, .exr, .dng, .cr3, .arw, ...)
russian.TaskRegThumbs=Включить &эскизы в Проводнике Windows
russian.ContextMenuOpen=Открыть в ProPlayer
russian.AppDescription=Быстрый профессиональный аудио-, видео- и фотоплеер для Windows
russian.TypeVideo=Видеофайл ProPlayer
russian.TypeAudio=Аудиофайл ProPlayer
russian.TypeImage=Изображение ProPlayer
russian.TypeRaw=RAW-файл ProPlayer
russian.OpenDefaultApps=Открыть «&Приложения по умолчанию» в Windows (для .mp4 / .jpg)

; German
german.TaskGroupIntegration=Windows-Integration:
german.TaskDesktopIcon=&Desktopverknüpfung erstellen
german.TaskAssocVideo=&Videodateien verknüpfen (.mp4, .mov, .mkv, .mxf, .braw, .r3d, ...)
german.TaskAssocAudio=&Audiodateien verknüpfen (.flac, .mp3, .wav, .ogg, .opus, .m4a, .aac, ...)
german.TaskAssocImage=&Foto-, Still- & Kamera-RAW-Dateien verknüpfen (.jpg, .png, .heic, .dpx, .exr, .dng, .cr3, .arw, ...)
german.TaskRegThumbs=&Miniaturansichten im Windows Explorer aktivieren
german.ContextMenuOpen=In ProPlayer öffnen
german.AppDescription=Schneller professioneller Audio-, Video- und Fotoplayer für Windows
german.TypeVideo=ProPlayer-Videodatei
german.TypeAudio=ProPlayer-Audiodatei
german.TypeImage=ProPlayer-Bilddatei
german.TypeRaw=ProPlayer-RAW-Datei
german.OpenDefaultApps=&Windows-Standard-Apps öffnen (für .mp4 / .jpg)

; Spanish
spanish.TaskGroupIntegration=Integración con Windows:
spanish.TaskDesktopIcon=Crear un acceso directo en el &escritorio
spanish.TaskAssocVideo=Asociar archivos de &vídeo (.mp4, .mov, .mkv, .mxf, .braw, .r3d, ...)
spanish.TaskAssocAudio=Asociar archivos de &audio (.flac, .mp3, .wav, .ogg, .opus, .m4a, .aac, ...)
spanish.TaskAssocImage=Asociar &fotos, fotogramas y RAW (.jpg, .png, .heic, .dpx, .exr, .dng, .cr3, .arw, ...)
spanish.TaskRegThumbs=Habilitar &miniaturas en el Explorador de Windows
spanish.ContextMenuOpen=Abrir en ProPlayer
spanish.AppDescription=Reproductor profesional rápido de audio, vídeo y fotos para Windows
spanish.TypeVideo=Archivo de vídeo de ProPlayer
spanish.TypeAudio=Archivo de audio de ProPlayer
spanish.TypeImage=Archivo de imagen de ProPlayer
spanish.TypeRaw=Archivo RAW de ProPlayer
spanish.OpenDefaultApps=Abrir &Aplicaciones predeterminadas de Windows (para .mp4 / .jpg)

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "assocvideo"; Description: "{cm:TaskAssocVideo}"; GroupDescription: "{cm:TaskGroupIntegration}"
Name: "assocaudio"; Description: "{cm:TaskAssocAudio}"; GroupDescription: "{cm:TaskGroupIntegration}"
Name: "associmage"; Description: "{cm:TaskAssocImage}"; GroupDescription: "{cm:TaskGroupIntegration}"
Name: "regthumbs"; Description: "{cm:TaskRegThumbs}"; GroupDescription: "{cm:TaskGroupIntegration}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs restartreplace

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; ============================================================================
; Application registration & Windows 10/11 Default Apps Capabilities
; Uses HKA so per-user (HKCU) and per-machine (HKLM) installs both work cleanly.
; ============================================================================
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\DefaultIcon"; ValueType: string; ValueData: "{app}\{#MyAppExeName},0"
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""

Root: HKA; Subkey: "Software\ProPlayer"; Flags: uninsdeletekeyifempty
Root: HKA; Subkey: "Software\ProPlayer\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\ProPlayer\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:AppDescription}"
Root: HKA; Subkey: "Software\ProPlayer\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\{#MyAppExeName},0"
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "ProPlayer"; ValueData: "Software\ProPlayer\Capabilities"; Flags: uninsdeletevalue

; ============================================================================
; ProgIDs
; ============================================================================
Root: HKA; Subkey: "Software\Classes\ProPlayer.Video"; ValueType: string; ValueData: "{cm:TypeVideo}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\ProPlayer.Video\DefaultIcon"; ValueType: string; ValueData: "{app}\icons\file_video.ico,0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\ProPlayer.Video\shell\open"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\ProPlayer.Video\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo

Root: HKA; Subkey: "Software\Classes\ProPlayer.Audio"; ValueType: string; ValueData: "{cm:TypeAudio}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\ProPlayer.Audio\DefaultIcon"; ValueType: string; ValueData: "{app}\icons\file_audio.ico,0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\ProPlayer.Audio\shell\open"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\ProPlayer.Audio\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio

Root: HKA; Subkey: "Software\Classes\ProPlayer.Image"; ValueType: string; ValueData: "{cm:TypeImage}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\ProPlayer.Image\DefaultIcon"; ValueType: string; ValueData: "{app}\icons\file_photo.ico,0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\ProPlayer.Image\shell\open"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\ProPlayer.Image\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage

Root: HKA; Subkey: "Software\Classes\ProPlayer.Raw"; ValueType: string; ValueData: "{cm:TypeRaw}"; Flags: uninsdeletekey; Tasks: assocvideo associmage
Root: HKA; Subkey: "Software\Classes\ProPlayer.Raw\DefaultIcon"; ValueType: string; ValueData: "{app}\icons\file_raw.ico,0"; Tasks: assocvideo associmage
Root: HKA; Subkey: "Software\Classes\ProPlayer.Raw\shell\open"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Tasks: assocvideo associmage
Root: HKA; Subkey: "Software\Classes\ProPlayer.Raw\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo associmage

; ============================================================================
; Video File Associations & Context Menu
; ============================================================================
Root: HKA; Subkey: "Software\Classes\.mp4"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.mov"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.mkv"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.mxf"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.avi"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.webm"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.ts"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.m2ts"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.braw"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.r3d"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.exr"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.dpx"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.cin"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.tga"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.svg"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.y4m"; ValueType: string; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo

Root: HKA; Subkey: "Software\Classes\.mp4\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.mov\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.mkv\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.mxf\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.avi\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.webm\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.ts\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.m2ts\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.braw\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.r3d\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\.exr\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.dpx\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.cin\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.tga\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.svg\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.y4m\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo

Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".mp4"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".mov"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".mkv"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".mxf"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".avi"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".webm"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".ts"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".m2ts"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".braw"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".r3d"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".exr"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".dpx"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".cin"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".tga"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".svg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".y4m"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocvideo

Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mp4"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mov"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mkv"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mxf"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".avi"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".webm"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".ts"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".m2ts"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".braw"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".r3d"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: assocvideo
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".exr"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".dpx"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".cin"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tga"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".svg"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".y4m"; ValueData: "ProPlayer.Video"; Flags: uninsdeletevalue; Tasks: assocvideo

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mp4\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mp4\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mp4\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mov\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mov\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mov\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mkv\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mkv\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mkv\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mxf\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mxf\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mxf\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avi\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avi\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avi\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webm\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webm\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webm\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ts\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ts\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ts\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.m2ts\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.m2ts\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.m2ts\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.braw\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.braw\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.braw\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.r3d\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.r3d\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.r3d\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.exr\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.exr\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.exr\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dpx\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dpx\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dpx\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cin\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cin\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cin\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tga\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tga\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tga\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.svg\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.svg\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.svg\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.y4m\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.y4m\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocvideo
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.y4m\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocvideo

; ============================================================================
; Audio File Associations & Context Menu
; ============================================================================
Root: HKA; Subkey: "Software\Classes\.flac"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.mp3"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.wav"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.ogg"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.opus"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.m4a"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.aac"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.alac"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.aiff"; ValueType: string; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio

Root: HKA; Subkey: "Software\Classes\.flac\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.mp3\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.wav\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.ogg\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.opus\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.m4a\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.aac\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.alac\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\.aiff\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio

Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".flac"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".mp3"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".wav"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".ogg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".opus"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".m4a"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".aac"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".alac"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".aiff"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocaudio

Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".flac"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".mp3"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".wav"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".ogg"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".opus"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".m4a"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".aac"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".alac"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".aiff"; ValueData: "ProPlayer.Audio"; Flags: uninsdeletevalue; Tasks: assocaudio

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.flac\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.flac\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.flac\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mp3\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mp3\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.mp3\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.wav\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.wav\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.wav\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ogg\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ogg\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ogg\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.opus\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.opus\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.opus\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.m4a\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.m4a\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.m4a\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.aac\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.aac\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.aac\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.alac\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.alac\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.alac\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.aiff\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.aiff\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: assocaudio
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.aiff\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assocaudio

; ============================================================================
; Photo & Camera RAW File Associations & Context Menu
; ============================================================================
Root: HKA; Subkey: "Software\Classes\.jpg"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.jpeg"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.png"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.webp"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.heic"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.heif"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.avif"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.tif"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.tiff"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.bmp"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.gif"; ValueType: string; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.dng"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.cr2"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.cr3"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.nef"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.arw"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.orf"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.rw2"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.raf"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.pef"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.srw"; ValueType: string; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage

Root: HKA; Subkey: "Software\Classes\.jpg\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.jpeg\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.png\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.webp\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.heic\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.heif\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.avif\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.tif\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.tiff\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.bmp\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.gif\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.dng\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.cr2\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.cr3\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.nef\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.arw\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.orf\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.rw2\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.raf\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.pef\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\.srw\OpenWithProgids"; ValueType: none; ValueName: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage

Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".jpg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".jpeg"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".png"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".webp"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".heic"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".heif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".avif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".tif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".tiff"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".bmp"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".gif"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".dng"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".cr2"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".cr3"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".nef"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".arw"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".orf"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".rw2"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".raf"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".pef"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\SupportedTypes"; ValueType: string; ValueName: ".srw"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associmage

Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpg"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".jpeg"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".png"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".webp"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".heic"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".heif"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".avif"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tif"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tiff"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bmp"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".gif"; ValueData: "ProPlayer.Image"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".dng"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".cr2"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".cr3"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".nef"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".arw"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".orf"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".rw2"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".raf"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".pef"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage
Root: HKA; Subkey: "Software\ProPlayer\Capabilities\FileAssociations"; ValueType: string; ValueName: ".srw"; ValueData: "ProPlayer.Raw"; Flags: uninsdeletevalue; Tasks: associmage

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpg\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpg\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpg\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpeg\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpeg\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jpeg\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.png\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.png\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.png\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webp\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webp\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.webp\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heic\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heic\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heic\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heif\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heif\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.heif\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avif\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avif\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.avif\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tif\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tif\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tif\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiff\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiff\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tiff\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.bmp\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.bmp\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.bmp\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.gif\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.gif\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.gif\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dng\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dng\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.dng\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cr2\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cr2\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cr2\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cr3\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cr3\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.cr3\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.nef\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.nef\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.nef\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.arw\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.arw\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.arw\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.orf\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.orf\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.orf\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.rw2\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.rw2\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.rw2\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.raf\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.raf\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.raf\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pef\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pef\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.pef\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.srw\shell\ProPlayerOpen"; ValueType: string; ValueData: "{cm:ContextMenuOpen}"; Flags: uninsdeletekey; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.srw\shell\ProPlayerOpen"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"",0"; Tasks: associmage
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.srw\shell\ProPlayerOpen\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: associmage

; ============================================================================
; Windows Explorer Thumbnail Provider (ProPlayerThumb.dll)
; Registered only when ProPlayerThumb.dll is present in {app}.
; ============================================================================
Root: HKA; Subkey: "Software\Classes\CLSID\{#ThumbClsid}"; ValueType: string; ValueData: "ProPlayer Thumbnail Handler"; Flags: uninsdeletekey; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\CLSID\{#ThumbClsid}\InprocServer32"; ValueType: string; ValueData: "{app}\{#ThumbDllName}"; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\CLSID\{#ThumbClsid}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Both"; Tasks: regthumbs; Check: HasThumbHandler

Root: HKA; Subkey: "Software\Classes\.flac\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.mp3\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.wav\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.ogg\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.opus\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.m4a\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.aac\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.alac\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.aiff\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler

Root: HKA; Subkey: "Software\Classes\.mp4\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.mov\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.mkv\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.mxf\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.avi\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.webm\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.ts\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.m2ts\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.braw\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.r3d\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.exr\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.dpx\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.cin\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.tga\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.svg\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.y4m\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.webp\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.heic\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.heif\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.avif\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.tif\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.tiff\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.dng\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.cr2\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.cr3\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.nef\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.arw\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.orf\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.rw2\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.raf\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.pef\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler
Root: HKA; Subkey: "Software\Classes\.srw\ShellEx\{#ThumbHandlerIid}"; ValueType: string; ValueData: "{#ThumbClsid}"; Flags: uninsdeletevalue; Tasks: regthumbs; Check: HasThumbHandler

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
Filename: "ms-settings:defaultapps"; Description: "{cm:OpenDefaultApps}"; Flags: shellexec postinstall skipifsilent unchecked

[UninstallRun]
Filename: "{sys}\regsvr32.exe"; Parameters: "/u /s ""{app}\{#ThumbDllName}"""; Flags: runhidden; RunOnceId: "UnregProPlayerThumb"; Check: HasThumbHandler

[UninstallDelete]
Type: files; Name: "{app}\*.log"
Type: dirifempty; Name: "{app}"

[Code]
const
  SHCNE_ASSOCCHANGED = $08000000;
  SHCNF_IDLIST = $0000;

procedure SHChangeNotify(wEventId: Longint; uFlags: Cardinal; dwItem1, dwItem2: Longint);
  external 'SHChangeNotify@shell32.dll stdcall';

function HasThumbHandler: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\{#ThumbDllName}'));
end;

procedure StopWarmStartHost;
var
  ExePath: String;
  ResultCode: Integer;
begin
  ExePath := ExpandConstant('{app}\{#MyAppExeName}');
  if FileExists(ExePath) then
  begin
    Exec(ExePath, '--exit-warm-host', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(250);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopWarmStartHost;
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, 0, 0);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    StopWarmStartHost;
  if CurUninstallStep = usPostUninstall then
    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, 0, 0);
end;
