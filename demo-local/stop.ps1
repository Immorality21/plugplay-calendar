# Stops the demo containers. The salon's data stays until the next start reseeds it.
# This does not close the tunnel: run "tailscale funnel reset" for that.
$env:PUBLIC_URL = 'http://localhost:5088'
Push-Location (Split-Path $PSScriptRoot -Parent)
try { docker compose -p plugplay-public -f docker-compose.yml -f docker-compose.demo.yml -f demo-local/docker-compose.public.yml down }
finally { Pop-Location }
