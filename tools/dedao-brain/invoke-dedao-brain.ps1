param(
    [ValidateSet("transcribe", "chat")]
    [string] $Mode = "transcribe",
    [string] $AudioFile,
    [string] $PromptFile
)

$ErrorActionPreference = "Stop"

function Resolve-CommandPath {
    param([string] $CommandName)

    $command = Get-Command $CommandName -ErrorAction SilentlyContinue
    if ($null -eq $command) {
        throw "Dedao Brain CLI was not found: $CommandName. Set DEDAO_BRAIN_CLI to the real executable path or add it to PATH."
    }

    return $command.Source
}

function Split-Template {
    param([string] $Template)

    if ([string]::IsNullOrWhiteSpace($Template)) {
        return @()
    }

    $tokens = [System.Management.Automation.PSParser]::Tokenize($Template, [ref] $null) |
        Where-Object { $_.Type -eq "CommandArgument" -or $_.Type -eq "String" -or $_.Type -eq "Command" } |
        ForEach-Object { $_.Content }

    return @($tokens)
}

function Expand-Template {
    param([string] $Template)

    $expanded = $Template
    if (-not [string]::IsNullOrWhiteSpace($AudioFile)) {
        $expanded = $expanded.Replace("{audioFile}", (Resolve-Path $AudioFile).Path)
    }
    if (-not [string]::IsNullOrWhiteSpace($PromptFile)) {
        $expanded = $expanded.Replace("{promptFile}", (Resolve-Path $PromptFile).Path)
    }

    return $expanded
}

$cliId = if ([string]::IsNullOrWhiteSpace($env:DEDAO_BRAIN_CLI_ID)) {
    "cli_a1b2c3d4e5f6789012345678abcdef90"
} else {
    $env:DEDAO_BRAIN_CLI_ID
}

$cliName = if ([string]::IsNullOrWhiteSpace($env:DEDAO_BRAIN_CLI)) {
    $cliId
} else {
    $env:DEDAO_BRAIN_CLI
}

$cliPath = Resolve-CommandPath $cliName

$template = if ($Mode -eq "transcribe") {
    if ([string]::IsNullOrWhiteSpace($env:DEDAO_BRAIN_TRANSCRIBE_ARGS)) {
        "transcribe --file `"{audioFile}`" --format json"
    } else {
        $env:DEDAO_BRAIN_TRANSCRIBE_ARGS
    }
} else {
    if ([string]::IsNullOrWhiteSpace($env:DEDAO_BRAIN_CHAT_ARGS)) {
        "chat --input `"{promptFile}`""
    } else {
        $env:DEDAO_BRAIN_CHAT_ARGS
    }
}

$arguments = Split-Template (Expand-Template $template)
$output = & $cliPath @arguments 2>&1
$exitCode = $LASTEXITCODE

if ($exitCode -ne 0) {
    throw "Dedao Brain CLI failed with exit code $exitCode. Output: $($output -join [Environment]::NewLine)"
}

$output -join [Environment]::NewLine
