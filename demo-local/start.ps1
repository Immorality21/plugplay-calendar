# Starts the demo behind one address, ready for a tunnel such as Tailscale Funnel.
# Reseeds the salon every time, so earlier bookings are cleared.
#   powershell -ExecutionPolicy Bypass -File demo-local\start.ps1
#   powershell -ExecutionPolicy Bypass -File demo-local\start.ps1 -PublicUrl https://name.example.ts.net
# The first run without an address uses http://localhost:5088.
# Add -Build only after changing code; otherwise the images already built are reused.
# The last URL is remembered in public-url.txt. Pass -PublicUrl again to change it.
param([string]$PublicUrl, [switch]$Build)

$root = Split-Path $PSScriptRoot -Parent
$saved = Join-Path $PSScriptRoot 'public-url.txt'

if (-not $PublicUrl) {
    if (Test-Path $saved) { $PublicUrl = (Get-Content $saved -Raw).Trim() }
    else { $PublicUrl = 'http://localhost:5088' }
}

# An origin is scheme and host only, lower case: anything more never matches the browser's.
$PublicUrl = $PublicUrl.Trim().TrimEnd('/').ToLowerInvariant()
if ($PublicUrl -notmatch '^https?://[a-z0-9.-]+(:\d+)?$') {
    Write-Host "Not a plain address: $PublicUrl"
    exit 1
}
Set-Content -Path $saved -Value $PublicUrl -Encoding ascii

$env:PUBLIC_URL = $PublicUrl
$extra = @(); if ($Build) { $extra = @("--build") }
Push-Location $root
try {
    docker compose -p plugplay-public -f docker-compose.yml -f docker-compose.demo.yml -f demo-local/docker-compose.public.yml up -d @extra
    if ($LASTEXITCODE -ne 0) { Write-Host 'Compose failed, see above.'; exit 1 }
    docker compose -p plugplay-public -f docker-compose.yml -f docker-compose.demo.yml -f demo-local/docker-compose.public.yml logs --tail 5 --no-log-prefix seed allow-origin | Select-String "^(Seeded|Closed|Shortened|UPDATE)|https?://.*}"
}
finally { Pop-Location }

Write-Host "Ready. On this PC: http://localhost:5088   Public: $PublicUrl"
