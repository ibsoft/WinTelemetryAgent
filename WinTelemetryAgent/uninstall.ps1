param([string]$ServiceName = "WinTelemetryAgent")
if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
  if ((Get-Service -Name $ServiceName).Status -ne 'Stopped') {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
  }
  sc.exe delete $ServiceName | Out-Null
  Write-Host "Service $ServiceName removed."
} else {
  Write-Host "Service $ServiceName not found."
}
