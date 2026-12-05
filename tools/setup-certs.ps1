# Creates the HTTPS certificate for the phone connection (MeshCep) with mkcert.
# Run again when the PC's IP address changes.
$ErrorActionPreference = 'Stop'

if (-not (Get-Command mkcert -ErrorAction SilentlyContinue)) {
    throw 'mkcert not found. Install it with: winget install FiloSottile.mkcert  (then open a new terminal)'
}

$folder = Join-Path $env:LOCALAPPDATA 'PrintInventory\Phone\certs'
New-Item -ItemType Directory -Force $folder | Out-Null

$addresses = @(Get-NetIPConfiguration |
    Where-Object { $_.IPv4DefaultGateway -and $_.IPv4Address.IPAddress -match '^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)' } |
    ForEach-Object { $_.IPv4Address.IPAddress })
$names = @('localhost', '127.0.0.1', $env:COMPUTERNAME.ToLower(), "$($env:COMPUTERNAME.ToLower()).local") + $addresses

mkcert -cert-file "$folder\cert.pem" -key-file "$folder\key.pem" @names
if ($LASTEXITCODE -ne 0) { throw 'mkcert failed' }

# Only the PUBLIC root certificate is copied for the phone. rootCA-key.pem must never leave this PC.
Copy-Item (Join-Path (mkcert -CAROOT) 'rootCA.pem') "$folder\rootCA.crt" -Force

Write-Host "Certificate ready in $folder for: $($names -join ', ')"
