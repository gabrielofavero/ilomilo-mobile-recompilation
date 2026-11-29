# Dot-source this file: . ./dev.ps1
$script:IlomiloPortRoot = $PSScriptRoot

function inspect-game {
    [CmdletBinding()]
    param([string]$XapPath = (Join-Path $script:IlomiloPortRoot 'game/ilomilo v1.2.0.0.xap'))
    & python (Join-Path $script:IlomiloPortRoot 'tools/inspect_game.py') --xap $XapPath
    if ($LASTEXITCODE -ne 0) { throw 'Game inspection failed; see the diagnostic above.' }
}

function prepare-game {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateSet('desktopgl', 'ios', 'android-x64', 'android-arm64')][string]$Platform,
        [string]$XapPath = (Join-Path $script:IlomiloPortRoot 'game/ilomilo v1.2.0.0.xap'),
        [switch]$Fresh
    )
    $prepareArguments = @('--platform', $Platform.ToLowerInvariant(), '--xap', $XapPath)
    if ($Fresh) { $prepareArguments += '--fresh' }
    & python (Join-Path $script:IlomiloPortRoot 'tools/prepare_game.py') @prepareArguments
    if ($LASTEXITCODE -ne 0) { throw 'Game preparation failed; see the diagnostic above.' }
}
