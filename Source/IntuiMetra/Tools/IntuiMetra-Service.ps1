<#
Installs, updates or removes IntuiMetra Server as a Windows service. Run from an elevated PowerShell;
the installer will do the same. It starts with the PC, and Windows restarts it if it stops unexpectedly.

  .\IntuiMetra-Service.ps1 -Folder "C:\ProgramData\IF\IntuiMetraServer"            install or update
  .\IntuiMetra-Service.ps1 -Remove                                                  remove

-Arguments   settings for this copy, e.g. '--IntuiMetra:Port=7155','--IntuiMetra:AdminPort=7156'
-Credential  the Windows account to run as; without it, Local System. Writing to another PC's folders
             (\\server\share) usually needs an account that PC knows. Give the account "Log on as a
             service" first (Local Security Policy, User Rights Assignment): this script doesn't.

An update checks the new copy before it touches the service that's there.
#>
param([string]$Folder, [string]$Name = 'IntuiMetra', [string[]]$Arguments = @(), [pscredential]$Credential, [switch]$Remove)
$ErrorActionPreference = 'Stop'
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this from PowerShell opened as administrator.' }

if (-not $Remove) {
    $exe = Join-Path $Folder 'IntuiMetra.Server.exe'
    if (-not (Test-Path $exe)) { throw "No IntuiMetra.Server.exe in $Folder" }
    & $exe @Arguments --save-database-passwords   # last, or it takes the next setting as its value
    if ($LASTEXITCODE -ne 0) { throw 'The database passwords were not saved. Nothing was changed.' }
}

$existing = Get-Service $Name -ErrorAction SilentlyContinue
if ($existing) {
    if ($existing.Status -ne 'Stopped') { Stop-Service $Name }
    & sc.exe delete $Name | Out-Null
    for ($i = 0; $i -lt 20 -and (Get-Service $Name -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
}
if ($Remove) { "$Name removed."; return }

$command = (@($exe) + $Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
$new = @{ Name = $Name; BinaryPathName = $command; DisplayName = 'IntuiMetra Server'; StartupType = 'Automatic'
    Description = 'Dashboards, Explore and automation for IntuiMetra.' }
if ($Name -ne 'IntuiMetra') { $new.DisplayName = "IntuiMetra Server ($Name)" }
if ($Credential) { $new.Credential = $Credential }
New-Service @new | Out-Null
& sc.exe failure $Name reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
if ($Credential) {   # the private files let in Local System and administrators only
    foreach ($p in 'database.dat', 'Keys') {
        $path = Join-Path 'C:\ProgramData\IF\IntuiMetra' $p
        if (Test-Path $path) { & icacls.exe $path /grant "$($Credential.UserName):$(if ($p -eq 'Keys') { '(OI)(CI)' })F" | Out-Null }
    }
}
Start-Service $Name
$log = $Arguments | Where-Object { $_ -like '--IntuiMetra:LogFolder=*' } | ForEach-Object { ($_ -split '=', 2)[1] } | Select-Object -Last 1
"$Name is $((Get-Service $Name).Status). Log: $(if ($log) { $log } else { 'C:\ProgramData\IF\Logs\IntuiMetra' })"
