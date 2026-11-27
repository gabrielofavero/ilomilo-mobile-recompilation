# Dot-source this file: . ./dev.ps1
$script:IlomiloPortRoot = $PSScriptRoot

function inspect-game {
    [CmdletBinding()]
    param([string]$XapPath = (Join-Path $script:IlomiloPortRoot 'game/ilomilo v1.2.0.0.xap'))
    & python (Join-Path $script:IlomiloPortRoot 'tools/inspect_game.py') --xap $XapPath
    if ($LASTEXITCODE -ne 0) { throw 'Game inspection failed; see the diagnostic above.' }
}
