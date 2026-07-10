param(
    [switch] $Startup,
    [switch] $Desktop,
    [switch] $Uninstall
)

$ErrorActionPreference = "Stop"

$Root = Resolve-Path (Join-Path $PSScriptRoot "..")
$AppName = "MeetingMinutes"
$ShortcutName = "Meeting Minutes.lnk"
$PublishedExe = Join-Path $Root "MeetingMinutes.App.exe"
$PackagedExe = Join-Path $Root "artifacts\publish\MeetingMinutes-win-x64\MeetingMinutes.App.exe"
$SourceLauncher = Join-Path $Root "run-app.cmd"

function Get-Launcher {
    if (Test-Path $PublishedExe) {
        return @{
            Target = $PublishedExe
            Arguments = ""
            WorkingDirectory = $Root.Path
            Icon = $PublishedExe
        }
    }

    if (Test-Path $PackagedExe) {
        return @{
            Target = $PackagedExe
            Arguments = ""
            WorkingDirectory = (Split-Path -Parent $PackagedExe)
            Icon = $PackagedExe
        }
    }

    if (Test-Path $SourceLauncher) {
        return @{
            Target = $SourceLauncher
            Arguments = ""
            WorkingDirectory = $Root.Path
            Icon = $SourceLauncher
        }
    }

    throw "Could not find MeetingMinutes.App.exe or run-app.cmd under $Root."
}

function New-AppShortcut {
    param(
        [Parameter(Mandatory = $true)]
        [string] $ShortcutPath
    )

    $Launcher = Get-Launcher
    $Shell = New-Object -ComObject WScript.Shell
    $Shortcut = $Shell.CreateShortcut($ShortcutPath)
    $Shortcut.TargetPath = $Launcher.Target
    $Shortcut.Arguments = $Launcher.Arguments
    $Shortcut.WorkingDirectory = $Launcher.WorkingDirectory
    $Shortcut.IconLocation = $Launcher.Icon
    $Shortcut.Description = "Meeting minutes recorder"
    $Shortcut.Save()
}

$StartupDirectory = [Environment]::GetFolderPath("Startup")
$DesktopDirectory = [Environment]::GetFolderPath("DesktopDirectory")
$StartupShortcut = Join-Path $StartupDirectory $ShortcutName
$DesktopShortcut = Join-Path $DesktopDirectory $ShortcutName

if ($Uninstall) {
    foreach ($ShortcutPath in @($StartupShortcut, $DesktopShortcut)) {
        if (Test-Path $ShortcutPath) {
            Remove-Item -LiteralPath $ShortcutPath -Force
            Write-Host "Removed shortcut: $ShortcutPath"
        }
    }

    Write-Host "$AppName startup integration has been removed for the current user."
    exit 0
}

if (-not $Startup -and -not $Desktop) {
    $Startup = $true
    $Desktop = $true
}

if ($Startup) {
    New-AppShortcut -ShortcutPath $StartupShortcut
    Write-Host "Startup shortcut created: $StartupShortcut"
}

if ($Desktop) {
    New-AppShortcut -ShortcutPath $DesktopShortcut
    Write-Host "Desktop shortcut created: $DesktopShortcut"
}

Write-Host "$AppName launcher setup is complete for the current user."
