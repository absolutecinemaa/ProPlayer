param(
    [string]$SourceDir = (Join-Path $PSScriptRoot '..\dist\ProPlayer'),
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ProPlayer'),
    [switch]$AssociateFiles,
    [switch]$RegisterThumbnails,
    [switch]$NoDesktopShortcut,
    [switch]$NoStartMenuShortcut
)

$ErrorActionPreference = 'Stop'

$ThumbClsid = '{7E4B2A91-6C3D-4F18-9A52-D81F0C3E4B72}'
$ThumbHandlerIid = '{e357fccd-a995-4576-b01f-234630154e96}'
$ContextMenuLabel = (-join ([char[]](0x041E, 0x0442, 0x043A, 0x0440, 0x044B, 0x0442, 0x044C, 0x0020, 0x0432))) + ' ProPlayer'

$VideoExts = @('.mp4', '.mov', '.mkv', '.mxf', '.avi', '.webm', '.ts', '.m2ts', '.y4m')
$AudioExts = @('.flac', '.mp3', '.wav', '.ogg', '.opus', '.m4a', '.aac', '.alac', '.aiff')
$ImageExts = @('.jpg', '.jpeg', '.png', '.webp', '.heic', '.heif', '.avif', '.tif', '.tiff', '.bmp', '.gif')
$RawExts   = @('.braw', '.r3d', '.exr', '.dpx', '.dng', '.cr2', '.cr3', '.nef', '.arw', '.orf', '.rw2', '.raf', '.pef', '.srw')
$ThumbExts = @('.mp4', '.mov', '.mkv', '.mxf', '.avi', '.webm', '.ts', '.m2ts', '.braw', '.r3d', '.exr', '.dpx', '.y4m', '.webp', '.heic', '.heif', '.avif', '.tif', '.tiff', '.dng', '.cr2', '.cr3', '.nef', '.arw', '.orf', '.rw2', '.raf', '.pef', '.srw')

function Notify-ShellAssocChanged {
    if (-not ('ProPlayer.NativeMethods' -as [type])) {
        Add-Type -Namespace 'ProPlayer' -Name 'NativeMethods' -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int wEventId, uint uFlags, System.IntPtr dwItem1, System.IntPtr dwItem2);
'@
    }
    [ProPlayer.NativeMethods]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
}

function Set-RegistryDefaultValue {
    param([string]$Path, [string]$Value)
    if (-not (Test-Path $Path)) {
        New-Item -Path $Path -Force | Out-Null
    }
    Set-Item -Path $Path -Value $Value | Out-Null
}

function New-Shortcut {
    param(
        [string]$ShortcutPath,
        [string]$TargetPath,
        [string]$WorkingDirectory,
        [string]$Description
    )
    $parent = Split-Path -Path $ShortcutPath -Parent
    if (-not (Test-Path $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($ShortcutPath)
    $lnk.TargetPath = $TargetPath
    $lnk.WorkingDirectory = $WorkingDirectory
    $lnk.IconLocation = "$TargetPath,0"
    $lnk.Description = $Description
    $lnk.Save()
}

$resolvedSource = [System.IO.Path]::GetFullPath($SourceDir)
$resolvedInstall = [System.IO.Path]::GetFullPath($InstallDir)
$sourceExe = Join-Path $resolvedSource 'ProPlayer.exe'

if (-not (Test-Path $sourceExe)) {
    throw "Source build not found: '$sourceExe'. Run dotnet publish first or pass -SourceDir."
}

# Stop running instances installed in the target folder before overwriting files.
$running = Get-Process -Name 'ProPlayer' -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and $_.Path.StartsWith($resolvedInstall, [System.StringComparison]::OrdinalIgnoreCase) }
    catch { $false }
}
if ($running) {
    Write-Host "Stopping running ProPlayer instance(s) in $resolvedInstall..."
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 400
}

Write-Host "Installing ProPlayer from '$resolvedSource' to '$resolvedInstall'..."
New-Item -ItemType Directory -Path $resolvedInstall -Force | Out-Null
Copy-Item -Path (Join-Path $resolvedSource '*') -Destination $resolvedInstall -Recurse -Force

$installedExe = Join-Path $resolvedInstall 'ProPlayer.exe'
$thumbDll = Join-Path $resolvedInstall 'ProPlayerThumb.dll'

if (-not $NoStartMenuShortcut) {
    $startMenuDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
    $startMenuLnk = Join-Path $startMenuDir 'ProPlayer.lnk'
    New-Shortcut -ShortcutPath $startMenuLnk -TargetPath $installedExe -WorkingDirectory $resolvedInstall -Description 'ProPlayer'
    Write-Host "Created Start Menu shortcut: $startMenuLnk"
}

if (-not $NoDesktopShortcut) {
    $desktopDir = [Environment]::GetFolderPath('Desktop')
    $desktopLnk = Join-Path $desktopDir 'ProPlayer.lnk'
    New-Shortcut -ShortcutPath $desktopLnk -TargetPath $installedExe -WorkingDirectory $resolvedInstall -Description 'ProPlayer'
    Write-Host "Created Desktop shortcut: $desktopLnk"
}

if ($AssociateFiles) {
    Write-Host "Registering file associations in HKCU\Software\Classes..."
    $classesRoot = 'HKCU:\Software\Classes'
    $appCommand = "`"$installedExe`" `"%1`""
    $appIcon = "$installedExe,0"

    # Applications\ProPlayer.exe
    $appsKey = "$classesRoot\Applications\ProPlayer.exe"
    Set-RegistryDefaultValue -Path $appsKey -Value ''
    New-ItemProperty -Path $appsKey -Name 'FriendlyAppName' -Value 'ProPlayer' -PropertyType String -Force | Out-Null
    Set-RegistryDefaultValue -Path "$appsKey\DefaultIcon" -Value $appIcon
    Set-RegistryDefaultValue -Path "$appsKey\shell\open" -Value $ContextMenuLabel
    Set-RegistryDefaultValue -Path "$appsKey\shell\open\command" -Value $appCommand

    # Windows Default Apps Capabilities
    $capKey = 'HKCU:\Software\ProPlayer\Capabilities'
    $capAssocKey = "$capKey\FileAssociations"
    New-Item -Path $capAssocKey -Force | Out-Null
    New-ItemProperty -Path $capKey -Name 'ApplicationName' -Value 'ProPlayer' -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $capKey -Name 'ApplicationDescription' -Value 'Fast professional audio, video, and photo player for Windows' -PropertyType String -Force | Out-Null
    New-ItemProperty -Path $capKey -Name 'ApplicationIcon' -Value $appIcon -PropertyType String -Force | Out-Null

    $regAppsKey = 'HKCU:\Software\RegisteredApplications'
    if (-not (Test-Path $regAppsKey)) { New-Item -Path $regAppsKey -Force | Out-Null }
    New-ItemProperty -Path $regAppsKey -Name 'ProPlayer' -Value 'Software\ProPlayer\Capabilities' -PropertyType String -Force | Out-Null

    $iconsDir = Join-Path $resolvedInstall 'icons'
    $progDefs = @(
        @{ ProgId = 'ProPlayer.Video'; Name = 'ProPlayer Video File'; Icon = "$(Join-Path $iconsDir 'file_video.ico'),0"; Exts = $VideoExts },
        @{ ProgId = 'ProPlayer.Audio'; Name = 'ProPlayer Audio File'; Icon = "$(Join-Path $iconsDir 'file_audio.ico'),0"; Exts = $AudioExts },
        @{ ProgId = 'ProPlayer.Image'; Name = 'ProPlayer Image File'; Icon = "$(Join-Path $iconsDir 'file_photo.ico'),0"; Exts = $ImageExts },
        @{ ProgId = 'ProPlayer.Raw';   Name = 'ProPlayer RAW File';   Icon = "$(Join-Path $iconsDir 'file_raw.ico'),0";   Exts = $RawExts }
    )

    foreach ($def in $progDefs) {
        $progKey = "$classesRoot\$($def.ProgId)"
        Set-RegistryDefaultValue -Path $progKey -Value $def.Name
        Set-RegistryDefaultValue -Path "$progKey\DefaultIcon" -Value $def.Icon
        Set-RegistryDefaultValue -Path "$progKey\shell\open" -Value $ContextMenuLabel
        Set-RegistryDefaultValue -Path "$progKey\shell\open\command" -Value $appCommand

        $supportedTypes = "$appsKey\SupportedTypes"
        if (-not (Test-Path $supportedTypes)) { New-Item -Path $supportedTypes -Force | Out-Null }

        foreach ($ext in $def.Exts) {
            $owpKey = "$classesRoot\$ext\OpenWithProgids"
            if (-not (Test-Path $owpKey)) { New-Item -Path $owpKey -Force | Out-Null }
            New-ItemProperty -Path $owpKey -Name $def.ProgId -Value ([byte[]]@()) -PropertyType None -Force | Out-Null

            New-ItemProperty -Path $supportedTypes -Name $ext -Value '' -PropertyType String -Force | Out-Null

            $sfaKey = "$classesRoot\SystemFileAssociations\$ext\shell\ProPlayerOpen"
            Set-RegistryDefaultValue -Path $sfaKey -Value $ContextMenuLabel
            New-ItemProperty -Path $sfaKey -Name 'Icon' -Value "`"$installedExe`",0" -PropertyType String -Force | Out-Null
            Set-RegistryDefaultValue -Path "$sfaKey\command" -Value $appCommand

            New-ItemProperty -Path $capAssocKey -Name $ext -Value $def.ProgId -PropertyType String -Force | Out-Null
        }
    }

    Write-Host "Registered $($VideoExts.Count) video, $($AudioExts.Count) audio, $($ImageExts.Count) image, and $($RawExts.Count) RAW extensions."
}

if ($RegisterThumbnails) {
    if (Test-Path $thumbDll) {
        Write-Host "Registering Explorer thumbnail handler: $thumbDll"
        $proc = Start-Process -FilePath 'regsvr32.exe' -ArgumentList @('/s', "`"$thumbDll`"") -Wait -PassThru
        if ($proc.ExitCode -ne 0) {
            Write-Warning "regsvr32 returned exit code $($proc.ExitCode); falling back to HKCU CLSID registration."
            $clsidKey = "HKCU:\Software\Classes\CLSID\$ThumbClsid"
            Set-RegistryDefaultValue -Path $clsidKey -Value 'ProPlayer Thumbnail Handler'
            Set-RegistryDefaultValue -Path "$clsidKey\InprocServer32" -Value $thumbDll
            New-ItemProperty -Path "$clsidKey\InprocServer32" -Name 'ThreadingModel' -Value 'Apartment' -PropertyType String -Force | Out-Null

            foreach ($ext in $ThumbExts) {
                Set-RegistryDefaultValue -Path "HKCU:\Software\Classes\$ext\ShellEx\$ThumbHandlerIid" -Value $ThumbClsid
            }
        }
    }
    else {
        Write-Warning "ProPlayerThumb.dll was not found at '$thumbDll'; skipping thumbnail handler registration."
    }
}

Notify-ShellAssocChanged
Write-Host "ProPlayer installed successfully at '$resolvedInstall'."
