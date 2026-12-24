# Reduce cross-band roaming without forcing a permanent 2.4/5 GHz preference.
# Windows PowerShell, built-in NetAdapter module; administrator rights required.
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$InterfaceGuid = '',
    [switch]$Restore
)
$ErrorActionPreference = 'Stop'
try {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run this script from Windows PowerShell as administrator. It changes an adapter setting.'
    }
    $adapters = @(Get-NetAdapter -Physical)
    if ($InterfaceGuid) {
        $guid = [Guid]::Parse($InterfaceGuid)
        $adapter = $adapters | Where-Object { [Guid]$_.InterfaceGuid -eq $guid } | Select-Object -First 1
    } else {
        $matches = @($adapters | Where-Object { $_.InterfaceDescription -match 'Wireless|Wi-Fi|WLAN|802\.11' })
        if ($matches.Count -ne 1) { throw 'Specify -InterfaceGuid when multiple Wi-Fi adapters exist.' }
        $adapter = $matches[0]
    }
    if (-not $adapter) { throw 'The specified Wi-Fi adapter was not found.' }
    $guid = ([Guid]$adapter.InterfaceGuid).ToString('D')
    $backupPath = Join-Path $PSScriptRoot "BandHop-roaming-backup-$guid.json"
    $property = Get-NetAdapterAdvancedProperty -Name $adapter.Name -RegistryKeyword 'RoamAggressiveness'
    if ($Restore) {
        $backup = Get-Content -LiteralPath $backupPath -Raw | ConvertFrom-Json
        if ($backup.InterfaceGuid -ne $guid -or $backup.RegistryKeyword -ne 'RoamAggressiveness') {
            throw 'Backup does not match this adapter and setting.'
        }
        $value = [string[]]@($backup.RegistryValue)
    } else {
        $values = @($property.ValidRegistryValues)
        $index = [Array]::IndexOf($values, '0')
        if ($index -lt 0 -or $property.ValidDisplayValues[$index] -notmatch 'Lowest') {
            throw 'This driver does not expose a recognized Lowest roaming setting. Nothing was changed.'
        }
        $value = [string[]]@('0')
    }
    if (-not $PSCmdlet.ShouldProcess($adapter.Name, 'Change roaming aggressiveness without restarting Wi-Fi')) { return }
    if (-not $Restore -and -not (Test-Path -LiteralPath $backupPath)) {
        [pscustomobject]@{
            InterfaceGuid = $guid
            InterfaceDescription = $adapter.InterfaceDescription
            RegistryKeyword = 'RoamAggressiveness'
            RegistryValue = @($property.RegistryValue)
            DisplayValue = $property.DisplayValue
            SavedUtc = [DateTime]::UtcNow.ToString('o')
        } | ConvertTo-Json | Set-Content -LiteralPath $backupPath -Encoding UTF8
    }
    Set-NetAdapterAdvancedProperty -Name $adapter.Name -RegistryKeyword 'RoamAggressiveness' -RegistryValue $value -NoRestart
    $readback = Get-NetAdapterAdvancedProperty -Name $adapter.Name -RegistryKeyword 'RoamAggressiveness'
    if (@(Compare-Object @($readback.RegistryValue) $value).Count -ne 0) { throw 'Driver setting verification failed.' }

    $result = [pscustomobject]@{
        InterfaceGuid = $guid; DisplayValue = $readback.DisplayValue
        Restored = [bool]$Restore; Restarted = $false
        CompletedUtc = [DateTime]::UtcNow.ToString('o')
    }
    $result | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'BandHop-roaming-result.json') -Encoding UTF8
    $result | Format-List
    Write-Host "Original setting backup: $backupPath"
    Write-Host 'Wi-Fi was left connected. If needed, this setting takes effect after your next normal Windows reboot.'
}
catch {
    Write-Error $_
    exit 1
}
