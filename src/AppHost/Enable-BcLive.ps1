# Switches the local AppHost to the real Business Central for PIN check and time clock (BcLive.cs, know-how.md).
# Copies the BC values of the HR tool into the user secrets of the AppHost, without showing them. Run it yourself:
#   .\src\AppHost\Enable-BcLive.ps1            switch on
#   .\src\AppHost\Enable-BcLive.ps1 -Disable   back to the fake
param(
    [string]$SettingsFile = (Join-Path $PSScriptRoot '..\..\..\wghn-hr-tool\api\local.settings.json'),
    [switch]$Disable
)
$ErrorActionPreference = 'Stop'

if ($Disable) {
    dotnet user-secrets set 'BcLive:Enabled' 'false' --id newworld-apphost
    return
}

$values = (Get-Content -Raw $SettingsFile | ConvertFrom-Json).Values
$secrets = [ordered]@{
    'BcLive:TenantId'                  = $values.BC_TENANT_ID
    'BcLive:Environment'               = $values.BC_ENVIRONMENT
    'BcLive:CompanyName'               = $values.BC_COMPANY
    'BcLive:ClientId'                  = $values.BC_CLIENT_ID
    'Parameters:bc-live-client-secret' = $values.BC_CLIENT_SECRET
    'BcLive:PersonnelNumber'           = (Read-Host 'Deine Personalnummer').Trim()
    'BcLive:Name'                      = (Read-Host 'Dein Name').Trim()
    'BcLive:Enabled'                   = 'true'
}
$missing = $secrets.Keys | Where-Object { [string]::IsNullOrWhiteSpace($secrets[$_]) }
if ($missing) { throw "Es fehlt: $($missing -join ', ')" }

$secrets | ConvertTo-Json | dotnet user-secrets set --id newworld-apphost
Write-Host "Fertig. Umgebung: $($values.BC_ENVIRONMENT). AppHost jetzt stoppen und neu starten; Stempelungen sind dann echt."
