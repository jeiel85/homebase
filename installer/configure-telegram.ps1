<#
.SYNOPSIS
    Applies Telegram credentials for Homebase. Run elevated from the Tray onboarding.
.DESCRIPTION
    Stores the bot token in a file only administrators can read, writes the chat ID into the
    ProgramData config allowlist, and restarts the Agent service so it picks them up at startup.
    This is the one privileged step of the otherwise non-elevated onboarding.
.PARAMETER Token
    Telegram bot token from @BotFather.
.PARAMETER ChatId
    Numeric Telegram chat ID allowed to control the bot.
#>
#Requires -RunAsAdministrator
param(
    [Parameter(Mandatory = $true)][string]$Token,
    [Parameter(Mandatory = $true)][string]$ChatId
)

$ErrorActionPreference = 'Stop'

$ServiceName = "Homebase.Agent"
$EnvVarName  = "HOMEBASE_TELEGRAM_TOKEN"
$ConfigDir   = "C:\ProgramData\Homebase\config"
$ConfigFile  = Join-Path $ConfigDir "appsettings.json"
$TokenFile   = "C:\ProgramData\Homebase\secrets\telegram-token"

function Test-BotToken($t) { return $t -match '^\d{6,10}:[A-Za-z0-9_-]{30,}$' }
function Test-ChatId($c)   { return $c -match '^-?\d{4,}$' }

function Save-BotToken($Value) {
    # A file only SYSTEM and Administrators can read (DECISIONS M-108); a machine environment variable, which is where the
    # token used to be, every user of the PC can read. Users may list the folder, so the tray can tell that a token is set.
    # The Agent writes the same file (TelegramTokenStore).
    $dir = Split-Path -Parent $TokenFile
    if ((Test-Path -LiteralPath $dir) -and ((Get-Item -LiteralPath $dir -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
        throw "$dir is a link, not a folder."
    }
    New-Item -ItemType Directory -Force -Path $dir -ErrorAction Stop | Out-Null
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    $acl.SetOwner((New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')))
    foreach ($rule in @(@('S-1-5-18', 'FullControl', 'ContainerInherit, ObjectInherit'), @('S-1-5-32-544', 'FullControl', 'ContainerInherit, ObjectInherit'), @('S-1-5-32-545', 'ReadAndExecute', 'None'))) {
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule(
            (New-Object System.Security.Principal.SecurityIdentifier($rule[0])), $rule[1], [System.Security.AccessControl.InheritanceFlags]$rule[2], 'None', 'Allow')))
    }
    # Not Set-Acl: it also writes the audit rules, which needs a privilege of its own. The API differs by edition (see bootstrap.ps1).
    $folder = New-Object System.IO.DirectoryInfo($dir)
    if ($PSVersionTable.PSEdition -eq 'Core') { [System.IO.FileSystemAclExtensions]::SetAccessControl($folder, $acl) }
    else { $folder.SetAccessControl($acl) }
    # Written as a new file, so it has the folder's access rules from the start, then renamed over the old one.
    $staged = "$TokenFile.$([Guid]::NewGuid().ToString('N'))"
    try {
        [System.IO.File]::WriteAllText($staged, $Value)
        Move-Item -LiteralPath $staged -Destination $TokenFile -Force -ErrorAction Stop
    } finally {
        if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue }
    }
    [Environment]::SetEnvironmentVariable($EnvVarName, $null, 'Machine')
}

if (-not (Test-BotToken $Token)) { Write-Error "Invalid bot token format."; exit 1 }
if (-not (Test-ChatId $ChatId))  { Write-Error "Invalid chat ID format.";   exit 1 }

# 1) Token -> its own file (the config names it by the old variable, "ENV:...").
Save-BotToken $Token

# 2) Chat ID -> config allowlist, preserving the rest of the config.
New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null
if (Test-Path $ConfigFile) {
    $json = Get-Content $ConfigFile -Raw | ConvertFrom-Json
} else {
    $json = [pscustomobject]@{}
}
if (-not $json.telegram) {
    $json | Add-Member -NotePropertyName telegram -NotePropertyValue ([pscustomobject]@{}) -Force
}
$json.telegram | Add-Member -NotePropertyName botToken       -NotePropertyValue "ENV:$EnvVarName" -Force
$json.telegram | Add-Member -NotePropertyName allowedChatIds -NotePropertyValue @([long]$ChatId)  -Force
($json | ConvertTo-Json -Depth 25) | Set-Content -Path $ConfigFile -Encoding UTF8

# 3) Restart the service so it re-reads the token and chat at startup.
$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($svc) {
    Restart-Service -Name $ServiceName -Force
    Write-Host "Telegram configured and $ServiceName restarted."
} else {
    Write-Host "Telegram configured. Service '$ServiceName' not found — it will use these on next start."
}
