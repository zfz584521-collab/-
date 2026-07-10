param(
    [ValidateSet("Debug", "Release")]
    [string] $Configuration = "Release",

    [string] $Runtime = "win-x64",

    [switch] $FrameworkDependent,

    [switch] $NoZip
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

$PublishRoot = Join-Path $Root "artifacts\publish"
$PackageRoot = Join-Path $PublishRoot "MeetingMinutes-$Runtime"
$ZipPath = Join-Path $PublishRoot "MeetingMinutes-$Runtime.zip"
$SelfContained = -not $FrameworkDependent

Push-Location $Root
try {
    if (Test-Path $PackageRoot) {
        Remove-Item -LiteralPath $PackageRoot -Recurse -Force
    }

    New-Item -ItemType Directory -Force -Path $PublishRoot | Out-Null

    & $Dotnet publish src\MeetingMinutes.App\MeetingMinutes.App.csproj `
        --configuration $Configuration `
        --runtime $Runtime `
        --self-contained:$SelfContained `
        --output $PackageRoot `
        -p:PublishSingleFile=false

    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    $ReadmePath = Join-Path $PackageRoot "README-FIRST.txt"
    @"
会议记录自动触发录音及生成

启动方式：
1. 双击 MeetingMinutes.App.exe。
2. 首次使用前编辑同目录 appsettings.json，配置录音目录、ASR/LLM 和群机器人 webhook。
3. 若启用自动录音，请先人工确认会议检测稳定，避免误录。

目录说明：
- appsettings.json：运行配置。
- recordings/：默认会议资料输出目录，运行后自动创建。
- delivery.json：每场会议目录内的群机器人发送结果。

打包信息：
- Configuration: $Configuration
- Runtime: $Runtime
- SelfContained: $SelfContained
"@ | Set-Content -Encoding UTF8 $ReadmePath

    $LauncherScriptDirectory = Join-Path $PackageRoot "scripts"
    New-Item -ItemType Directory -Force -Path $LauncherScriptDirectory | Out-Null
    Copy-Item -LiteralPath (Join-Path $Root "scripts\install-launchers.ps1") -Destination $LauncherScriptDirectory -Force
    Copy-Item -LiteralPath (Join-Path $Root "install-startup.cmd") -Destination $PackageRoot -Force
    Copy-Item -LiteralPath (Join-Path $Root "uninstall-startup.cmd") -Destination $PackageRoot -Force
    Copy-Item -LiteralPath (Join-Path $Root "create-desktop-shortcut.cmd") -Destination $PackageRoot -Force

    if (-not $NoZip) {
        if (Test-Path $ZipPath) {
            Remove-Item -LiteralPath $ZipPath -Force
        }

        Compress-Archive -Path (Join-Path $PackageRoot "*") -DestinationPath $ZipPath -Force
        Write-Host "Package folder: $PackageRoot"
        Write-Host "Package zip:    $ZipPath"
    }
    else {
        Write-Host "Package folder: $PackageRoot"
    }
}
finally {
    Pop-Location
}
