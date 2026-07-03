param(
    [Parameter(Position = 0)]
    [ValidateSet("restore", "build", "test", "run", "package")]
    [string] $Command = "build"
)

$ErrorActionPreference = "Stop"

$Root = Resolve-Path (Join-Path $PSScriptRoot "..")
$Dotnet = Join-Path $Root ".dotnet\dotnet.exe"

if (-not (Test-Path $Dotnet)) {
    throw "Local .NET SDK was not found at $Dotnet. Run dotnet-install.ps1 or install .NET 8 SDK first."
}

$env:DOTNET_CLI_HOME = Join-Path $Root ".dotnet-cli"
$env:NUGET_PACKAGES = Join-Path $Root ".nuget\packages"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

Push-Location $Root
try {
    switch ($Command) {
        "restore" { & $Dotnet restore MeetingMinutes.sln }
        "build" { & $Dotnet build MeetingMinutes.sln --no-restore }
        "test" { & $Dotnet test MeetingMinutes.sln --no-restore }
        "run" { & $Dotnet run --project src\MeetingMinutes.App --no-build }
        "package" { & (Join-Path $PSScriptRoot "package.ps1") }
    }

    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}
finally {
    Pop-Location
}
