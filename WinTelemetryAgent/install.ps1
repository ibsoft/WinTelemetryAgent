param(
  [string]$ServiceName = "WinTelemetryAgent",
  [string]$DisplayName = "WinTelemetryAgent",
  [string]$ExeName     = "WinTelemetryAgent.exe",
  [string]$Description = "Windows telemetry agent for FleetRadar"
)

# Require Administrator
if (-not ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error "This script must be run as Administrator."
    exit 1
}

$BinaryPath = Join-Path (Get-Location) $ExeName

if (-not (Test-Path $BinaryPath)) {
  Write-Error "Binary not found at $BinaryPath. Aborting."
  exit 1
}

# Remove existing service if present
if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
  Write-Host "Service exists. Stopping and removing..."
  Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
  sc.exe delete "$ServiceName" | Out-Null
  Start-Sleep -Seconds 2
}

$quotedBin = '"{0}"' -f $BinaryPath

# Create service running as LocalSystem
sc.exe create "$ServiceName" binPath= $quotedBin start= auto obj= LocalSystem DisplayName= "$DisplayName" | Out-Null

# Set service description (optional)
if ($Description -and $Description.Trim().Length -gt 0) {
    sc.exe description "$ServiceName" "$Description" | Out-Null
}

# Start service
sc.exe start "$ServiceName"

$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
Write-Host "Service $ServiceName created as LocalSystem."
Write-Host "Status : $($svc.Status)"
Write-Host "Path   : $BinaryPath"
Write-Host "Desc   : $Description"
