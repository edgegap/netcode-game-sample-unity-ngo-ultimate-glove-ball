# Sets up the Edgegap side of Ultimate Glove Ball through the Edgegap API, no dashboard needed:
#   registry -> short-lived credentials -> docker push -> app + version -> matchmaker (start + URL/token)
#
#   $env:EDGEGAP_API_TOKEN = "token <your API token>"      # dashboard: User Settings > Tokens
#   ./scripts/edgegap-setup.ps1 -Image ugb-server
#
# Parameters:
#   -Image  <local docker image>   build it with the plugin's Dockerfile (see README); omit to set up the matchmaker only
#   -Tag    <version tag>          default: UTC YYYYMMDD-HHMM, used as image tag and app version name
#   -App    <name>                 default: ultimate-glove-ball
#   -Name   <matchmaker name>      default: ultimate-glove-ball (reused when it already exists)
#   -Only   registry|matchmaker    skip the other half (default: both)
#   -Delete                        stop and delete the matchmaker instance
# Idempotent: reuses the registry, app, version and matchmaker. The matchmaker URL and token are printed only,
# never written to tracked files.
param(
  [string]$Image = $env:IMAGE,
  [string]$Tag = $(if ($env:EDGEGAP_TAG) { $env:EDGEGAP_TAG } else { (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmm") }),
  [string]$App = $(if ($env:EDGEGAP_APP) { $env:EDGEGAP_APP } else { "ultimate-glove-ball" }),
  [string]$Name = $(if ($env:EDGEGAP_NAME) { $env:EDGEGAP_NAME } else { "ultimate-glove-ball" }),
  [ValidateSet("all", "registry", "matchmaker")][string]$Only = "all",
  [switch]$Delete
)
$ErrorActionPreference = "Stop"
if (-not $env:EDGEGAP_API_TOKEN) { Write-Error 'Set EDGEGAP_API_TOKEN (the value starts with "token ").'; exit 1 }
$auth = $env:EDGEGAP_API_TOKEN
if ($auth -notmatch '^(token|Bearer) ') { $auth = "token $auth" }
$Api = if ($env:EDGEGAP_API_URL) { $env:EDGEGAP_API_URL } else { "https://api.edgegap.com" }
$Headers = @{ authorization = $auth }

function Call($Method, $Path, $Body = $null, [int[]]$Ok = @()) {
  $p = @{ Method = $Method; Uri = "$Api$Path"; Headers = $Headers; ContentType = "application/json" }
  if ($null -ne $Body) { $p.Body = ($Body | ConvertTo-Json -Depth 20) }
  try { return Invoke-RestMethod @p }
  catch {
    $code = [int]$_.Exception.Response.StatusCode
    if ($Ok -contains $code) { return $null }
    throw "$Method $Path -> $code $($_.ErrorDetails.Message)"
  }
}

function Push-Image($Host_, $Project) {
  $cred = Call POST "/v3/container-registry/short-lived-credentials" @{ label = "ugb-setup" }
  $remote = "$Host_/$Project/${App}:$Tag"
  try {
    docker tag $Image $remote
    if ($LASTEXITCODE) { throw "docker tag failed: is '$Image' built?" }
    for ($i = 1; ; $i++) { # new credentials can take a few seconds to be accepted
      $cred.secret | docker login $Host_ --username $cred.username --password-stdin | Out-Null
      docker push $remote
      if ($LASTEXITCODE -eq 0) { break }
      if ($i -ge 4) { throw "docker push failed" }
      Start-Sleep 5
    }
  } finally {
    Call DELETE "/v3/container-registry/short-lived-credentials/$($cred.id)" -Ok 404 | Out-Null
    docker logout $Host_ 2>$null | Out-Null
  }
}

function Setup-Registry {
  $reg = Call POST "/v3/container-registry"
  $regHost = if ($reg.registry_host) { $reg.registry_host } else { "registry.edgegap.com" }
  Write-Host "Registry: $regHost/$($reg.project)"
  if ($Image) { Push-Image $regHost $reg.project }
  else { Write-Host "No -Image given: registry ready; run again with -Image to push and create the version." ; return }

  $icon = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
  Call POST "/v1/app" @{ name = $App; is_active = $true; image = $icon } -Ok 409 | Out-Null
  Write-Host "App: $App"
  $tagOnly = @{ docker_tag = $Tag; docker_image = "$($reg.project)/$App" }
  $exists = Call GET "/v1/app/$App/version/$Tag" -Ok 404
  if ($exists) { Call PATCH "/v1/app/$App/version/$Tag" $tagOnly | Out-Null }
  else {
    Call POST "/v1/app/$App/version" @{
      name = $Tag; is_active = $true; docker_repository = $regHost; registry_profile = "Edgegap"
      docker_tag = $Tag; docker_image = "$($reg.project)/$App"
      req_cpu = 1024; req_memory = 2048; req_video = 0; max_duration = 60; restart_policy = "never"
      ports = @(@{ port = 7777; protocol = "UDP"; to_check = $true; tls_upgrade = $false; name = "gameport" })
    } | Out-Null
  }
  Write-Host "Version: $Tag"
}

function Setup-Matchmaker {
  $base = "/v3/managed-services/matchmaking/instances"
  $inst = @((Call GET "$base`?limit=100").data) | Where-Object { $_.name -eq $Name } | Select-Object -First 1
  if ($Delete) {
    if (-not $inst) { Write-Host "Matchmaker '$Name' not found"; return }
    if ($inst.status -ne "stopped") {
      Call POST "$base/$($inst.id)/stop" | Out-Null
      for ($i = 0; $i -lt 60; $i++) { if ((Call GET "$base/$($inst.id)").status -eq "stopped") { break }; Start-Sleep 5 }
    }
    Call DELETE "$base/$($inst.id)" | Out-Null
    Write-Host "Matchmaker '$Name' deleted"; return
  }
  if (-not $inst) {
    $file = Join-Path $PSScriptRoot "../matchmaker-config.json"
    $json = (Get-Content $file -Raw).Replace("REPLACE-WITH-APP-VERSION", $Tag)
    $config = $json | ConvertFrom-Json
    $config.PSObject.Properties.Remove("version") # the service version is set on the instance
    foreach ($p in $config.profiles.PSObject.Properties) { $p.Value.application.name = $App }
    $inst = Call POST $base @{ name = $Name; description = "Ultimate Glove Ball on Edgegap"; config = $config; tier = "free"; location = $null; service_version = "3.3.3" }
    Write-Host "Matchmaker '$Name' created"
  } else { Write-Host "Matchmaker '$Name' reused (profiles keep the app version they were created with; update them in the instance config to point at a newer version)" }
  if ($inst.status -ne "running") { Call POST "$base/$($inst.id)/start" -Ok 409 | Out-Null }
  $access = $null
  for ($i = 0; $i -lt 60; $i++) {
    $access = Call GET "$base/$($inst.id)/access" -Ok 404, 409
    if ($access -and $access.url) { break }
    Start-Sleep 5
  }
  if (-not ($access -and $access.url)) { throw "The matchmaker did not start in time." }
  Write-Host ""
  Write-Host "Matchmaker URL:   $($access.url)"
  Write-Host "Matchmaker token: $($access.token)"
  Write-Host "Pass them to the game with -edgegapMatchmakerUrl and -edgegapAuthToken, or paste them into Assets/Edgegap/Resources/EdgegapSettings.asset (keep the token out of commits)."
  Write-Host "Free-tier matchmakers run 3 hours; run this script again to start it again."
}

try {
  if ($Delete) { Setup-Matchmaker }
  else {
    if ($Only -ne "matchmaker") { Setup-Registry }
    if ($Only -ne "registry") { Setup-Matchmaker }
  }
} catch { Write-Error $_; exit 1 }
