param(
    [switch] $NoBuild
)

$ErrorActionPreference = "Stop"

$Root = Resolve-Path (Join-Path $PSScriptRoot "..")
$DotnetRoot = Join-Path $Root ".dotnet"
$Dotnet = Join-Path $DotnetRoot "dotnet.exe"
$AppProject = Join-Path $Root "src\MeetingMinutes.App\MeetingMinutes.App.csproj"
$AppDll = Join-Path $Root "src\MeetingMinutes.App\bin\Debug\net8.0-windows\MeetingMinutes.App.dll"

if (-not (Test-Path $Dotnet)) {
    throw "Local .NET runtime was not found at $Dotnet."
}

$env:DOTNET_ROOT = $DotnetRoot
$env:PATH = "$DotnetRoot;$env:PATH"
$env:DOTNET_CLI_HOME = Join-Path $Root ".dotnet-cli"
$env:NUGET_PACKAGES = Join-Path $Root ".nuget\packages"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

if (-not $NoBuild) {
    & $Dotnet build $AppProject --no-restore
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

if (-not (Test-Path $AppDll)) {
    throw "Application output was not found at $AppDll. Run scripts\dev.ps1 build first."
}

Start-Process -FilePath $Dotnet -ArgumentList "`"$AppDll`"" -WorkingDirectory $Root
