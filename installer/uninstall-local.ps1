param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ProPlayer'),
    [switch]$RemoveUserData
)

$ErrorActionPreference = 'Stop'

$ThumbClsid = '{7E4B2A91-6C3D-4F18-9A52-D81F0C3E4B72}'
$ThumbHandlerIid = '{e357fccd-a995-4576-b01f-234630154e96}'

$VideoExts = @('.mp4', '.mov', '.mkv', '.mxf', '.avi', '.webm', '.ts', '.m2ts', '.braw', '.r3d', '.exr', '.dpx', '.y4m')
$AudioExts = @('.flac', '.mp3', '.wav', '.ogg', '.opus', '.m4a', '.aac', '.alac', '.aiff')
$ImageExts = @('.jpg', '.jpeg', '.png', '.webp', '.heic', '.heif', '.avif', '.tif', '.tiff', '.bmp', '.gif', '.dng', '.cr2', '.cr3', '.nef', '.arw', '.orf', '.rw2', '.raf', '.pef', '.srw')
$AllExts = @($VideoExts + $AudioExts + $ImageExts | Select-Object -Unique)

function Notify-ShellAssocChanged {
    if (-not ('ProPlayer.NativeMethods' -as [type])) {
        Add-Type -Namespace 'ProPlayer' -Name 'NativeMethods' -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int wEventId, uint uFlags, System.IntPtr dwItem1, System.IntPtr dwItem2);
'@
    }
    [ProPlayer.NativeMethods]::SHChangeNotify(0x08000000, 0x0000, [IntPtr]::Zero, [IntPtr]::Zero)
}

function Remove-KeyIfExists {
    param([string]$Path)
    if (Test-Path $Path) {
        Remove-Item -Path $Path -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$resolvedInstall = [System.IO.Path]::GetFullPath($InstallDir)
$thumbDll = Join-Path $resolvedInstall 'ProPlayerThumb.dll'

# Stop running instances installed in the target folder.
$running = Get-Process -Name 'ProPlayer' -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and $_.Path.StartsWith($resolvedInstall, [System.StringComparison]::OrdinalIgnoreCase) }
    catch { $false }
}
if ($running) {
    Write-Host "Stopping running ProPlayer instance(s) in $resolvedInstall..."
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 400
}

# Unregister COM thumbnail provider if installed.
if (Test-Path $thumbDll) {
    Write-Host "Unregistering thumbnail handler: $thumbDll"
    try {
        Start-Process -FilePath 'regsvr32.exe' -ArgumentList @('/u', '/s', "`"$thumbDll`"") -Wait | Out-Null
    }
    catch {
        Write-Warning "Failed to invoke regsvr32 for unregistration: $($_.Exception.Message)"
    }
}

Write-Host "Removing HKCU file associations and Explorer integrations..."
$classesRoot = 'HKCU:\Software\Classes'

Remove-KeyIfExists "$classesRoot\CLSID\$ThumbClsid"
Remove-KeyIfExists "$classesRoot\Applications\ProPlayer.exe"
Remove-KeyIfExists "$classesRoot\ProPlayer.Video"
Remove-KeyIfExists "$classesRoot\ProPlayer.Audio"
Remove-KeyIfExists "$classesRoot\ProPlayer.Image"
Remove-KeyIfExists 'HKCU:\Software\ProPlayer'

$regAppsKey = 'HKCU:\Software\RegisteredApplications'
if (Test-Path $regAppsKey) {
    Remove-ItemProperty -Path $regAppsKey -Name 'ProPlayer' -ErrorAction SilentlyContinue
}

foreach ($ext in $AllExts) {
    $owpKey = "$classesRoot\$ext\OpenWithProgids"
    if (Test-Path $owpKey) {
        Remove-ItemProperty -Path $owpKey -Name 'ProPlayer.Video' -ErrorAction SilentlyContinue
        Remove-ItemProperty -Path $owpKey -Name 'ProPlayer.Audio' -ErrorAction SilentlyContinue
        Remove-ItemProperty -Path $owpKey -Name 'ProPlayer.Image' -ErrorAction SilentlyContinue
    }

    Remove-KeyIfExists "$classesRoot\SystemFileAssociations\$ext\shell\ProPlayerOpen"

    $shellExKey = "$classesRoot\$ext\ShellEx\$ThumbHandlerIid"
    if (Test-Path $shellExKey) {
        $currentVal = (Get-Item -Path $shellExKey -ErrorAction SilentlyContinue).GetValue('')
        if ($currentVal -eq $ThumbClsid) {
            Remove-KeyIfExists $shellExKey
        }
    }
}

# Remove shortcuts.
$startMenuLnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\ProPlayer.lnk'
$desktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'ProPlayer.lnk'
foreach ($lnk in @($startMenuLnk, $desktopLnk)) {
    if (Test-Path $lnk) {
        Remove-Item -Path $lnk -Force -ErrorAction SilentlyContinue
        Write-Host "Removed shortcut: $lnk"
    }
}

# Remove installed application directory.
if (Test-Path $resolvedInstall) {
    Write-Host "Removing installation directory: $resolvedInstall"
    Remove-Item -Path $resolvedInstall -Recurse -Force
}

if ($RemoveUserData) {
    $userDataDir = Join-Path $env:LOCALAPPDATA 'ProPlayer'
    if (Test-Path $userDataDir) {
        Write-Host "Removing user data directory: $userDataDir"
        Remove-Item -Path $userDataDir -Recurse -Force
    }
}

Notify-ShellAssocChanged
Write-Host "ProPlayer has been uninstalled."
