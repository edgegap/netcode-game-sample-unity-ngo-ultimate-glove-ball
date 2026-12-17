#!/usr/bin/env bash
# Sets up the Edgegap side of Ultimate Glove Ball through the Edgegap API, no dashboard needed:
#   registry -> short-lived credentials -> docker push -> app + version -> matchmaker (start + URL/token)
#
#   export EDGEGAP_API_TOKEN="token <your API token>"      # dashboard: User Settings > Tokens
#   ./scripts/edgegap-setup.sh --image ugb-server
#
# Options (or the matching env vars IMAGE, EDGEGAP_TAG, EDGEGAP_APP, EDGEGAP_NAME):
#   --image <local docker image>   build it with the plugin's Dockerfile (see README); omit to set up the matchmaker only
#   --tag <version tag>            default: UTC YYYYMMDD-HHMM, used as image tag and app version name
#   --app <name>                   default: ultimate-glove-ball
#   --name <matchmaker name>       default: ultimate-glove-ball (reused when it already exists)
#   --only registry|matchmaker     skip the other half (default: both)
#   --delete                       stop and delete the matchmaker instance
# Needs curl, jq and docker. Idempotent: reuses the registry, app, version and matchmaker.
# The matchmaker URL and token are printed only, never written to tracked files.
set -euo pipefail

IMAGE="${IMAGE:-}"; TAG="${EDGEGAP_TAG:-$(date -u +%Y%m%d-%H%M)}"
APP="${EDGEGAP_APP:-ultimate-glove-ball}"; NAME="${EDGEGAP_NAME:-ultimate-glove-ball}"
ONLY=all; DELETE=0
while [ $# -gt 0 ]; do
  case "$1" in
    --image) IMAGE="$2"; shift 2 ;;
    --tag) TAG="$2"; shift 2 ;;
    --app) APP="$2"; shift 2 ;;
    --name) NAME="$2"; shift 2 ;;
    --only) ONLY="$2"; shift 2 ;;
    --delete) DELETE=1; shift ;;
    *) echo "Unknown option: $1" >&2; exit 1 ;;
  esac
done
[ -n "${EDGEGAP_API_TOKEN:-}" ] || { echo 'Set EDGEGAP_API_TOKEN (the value starts with "token ").' >&2; exit 1; }
command -v jq >/dev/null || { echo "jq is required" >&2; exit 1; }
AUTH="$EDGEGAP_API_TOKEN"
case "$AUTH" in "token "*|"Bearer "*) ;; *) AUTH="token $AUTH" ;; esac
API="${EDGEGAP_API_URL:-https://api.edgegap.com}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# call METHOD PATH [JSON_BODY]: sets CODE (HTTP status) and RES (response body) in the current shell
CODE=0; RES=""
call() {
  local method="$1" path="$2" body="${3:-}" out
  out="$(mktemp)"
  if [ -n "$body" ]; then
    CODE=$(curl -s -o "$out" -w '%{http_code}' -X "$method" -H "authorization: $AUTH" -H "content-type: application/json" -d "$body" "$API$path")
  else
    CODE=$(curl -s -o "$out" -w '%{http_code}' -X "$method" -H "authorization: $AUTH" "$API$path")
  fi
  RES="$(cat "$out")"; rm -f "$out"
}
# ok METHOD PATH BODY [OK_CODES...]: prints the response body; fails on an HTTP error unless the code is allowed
ok() {
  local method="$1" path="$2" body="$3"; shift 3
  call "$method" "$path" "$body"
  if [ "$CODE" -ge 400 ]; then
    local c
    for c in "$@"; do [ "$CODE" = "$c" ] && { echo "$RES"; return 0; }; done
    echo "$method $path -> $CODE ${RES:0:400}" >&2; return 1
  fi
  echo "$RES"
}

CRED_ID=""; REG_HOST=""
cleanup() { # failed runs must not leave short-lived credentials behind
  if [ -n "$CRED_ID" ]; then
    call DELETE "/v3/container-registry/short-lived-credentials/$CRED_ID" || true
    docker logout "$REG_HOST" >/dev/null 2>&1 || true
    CRED_ID=""
  fi
}
trap cleanup EXIT

setup_registry() {
  local reg project
  reg="$(ok POST /v3/container-registry "" )"
  REG_HOST="$(jq -r '.registry_host // "registry.edgegap.com"' <<<"$reg")"
  project="$(jq -r '.project' <<<"$reg")"
  echo "Registry: $REG_HOST/$project"
  if [ -z "$IMAGE" ]; then echo "No --image given: registry ready; run again with --image to push and create the version."; return; fi

  local cred secret user remote i
  cred="$(ok POST /v3/container-registry/short-lived-credentials '{"label":"ugb-setup"}')"
  CRED_ID="$(jq -r '.id' <<<"$cred")"; user="$(jq -r '.username' <<<"$cred")"; secret="$(jq -r '.secret' <<<"$cred")"
  remote="$REG_HOST/$project/$APP:$TAG"
  docker tag "$IMAGE" "$remote" || { echo "docker tag failed: is '$IMAGE' built?" >&2; return 1; }
  for i in 1 2 3 4; do # new credentials can take a few seconds to be accepted
    printf '%s' "$secret" | docker login "$REG_HOST" --username "$user" --password-stdin >/dev/null
    if docker push "$remote"; then break; fi
    [ "$i" = 4 ] && { echo "docker push failed" >&2; return 1; }
    sleep 5
  done
  cleanup

  local icon='iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=='
  ok POST /v1/app "$(jq -n --arg n "$APP" --arg i "$icon" '{name:$n,is_active:true,image:$i}')" 409 >/dev/null
  echo "App: $APP"
  local tagonly; tagonly="$(jq -n --arg t "$TAG" --arg i "$project/$APP" '{docker_tag:$t,docker_image:$i}')"
  call GET "/v1/app/$APP/version/$TAG"
  if [ "$CODE" = 404 ]; then
    ok POST "/v1/app/$APP/version" "$(jq -n --arg t "$TAG" --arg h "$REG_HOST" --arg i "$project/$APP" '{
      name:$t, is_active:true, docker_repository:$h, registry_profile:"Edgegap", docker_tag:$t, docker_image:$i,
      req_cpu:1024, req_memory:2048, req_video:0, max_duration:60, restart_policy:"never",
      ports:[{port:7777, protocol:"UDP", to_check:true, tls_upgrade:false, name:"gameport"}]}')" >/dev/null
  else
    ok PATCH "/v1/app/$APP/version/$TAG" "$tagonly" >/dev/null
  fi
  echo "Version: $TAG"
}

setup_matchmaker() {
  local base=/v3/managed-services/matchmaking/instances inst id status i
  inst="$(ok GET "$base?limit=100" "" | jq -c --arg n "$NAME" '[.data[]? | select(.name==$n)][0] // empty')"
  if [ "$DELETE" = 1 ]; then
    [ -n "$inst" ] || { echo "Matchmaker '$NAME' not found"; return; }
    id="$(jq -r .id <<<"$inst")"; status="$(jq -r .status <<<"$inst")"
    if [ "$status" != stopped ]; then
      ok POST "$base/$id/stop" "" >/dev/null
      for i in $(seq 60); do [ "$(ok GET "$base/$id" "" | jq -r .status)" = stopped ] && break; sleep 5; done
    fi
    ok DELETE "$base/$id" "" >/dev/null
    echo "Matchmaker '$NAME' deleted"; return
  fi
  if [ -z "$inst" ]; then
    local config
    config="$(sed "s/REPLACE-WITH-APP-VERSION/$TAG/" "$HERE/../matchmaker-config.json" | jq -c --arg a "$APP" 'del(.version) | .profiles |= map_values(.application.name = $a)')"
    inst="$(ok POST "$base" "$(jq -n --arg n "$NAME" --argjson c "$config" '{name:$n, description:"Ultimate Glove Ball on Edgegap", config:$c, tier:"free", location:null, service_version:"3.3.3"}')")"
    echo "Matchmaker '$NAME' created"
  else
    echo "Matchmaker '$NAME' reused (profiles keep the app version they were created with; update them in the instance config to point at a newer version)"
  fi
  id="$(jq -r .id <<<"$inst")"; status="$(jq -r .status <<<"$inst")"
  [ "$status" = running ] || ok POST "$base/$id/start" "" 409 >/dev/null
  local access="" url=""
  for i in $(seq 60); do
    access="$(ok GET "$base/$id/access" "" 404 409)"
    url="$(jq -r '.url // empty' <<<"$access" 2>/dev/null || true)"
    [ -n "$url" ] && break
    sleep 5
  done
  [ -n "$url" ] || { echo "The matchmaker did not start in time." >&2; return 1; }
  echo
  echo "Matchmaker URL:   $url"
  echo "Matchmaker token: $(jq -r .token <<<"$access")"
  echo "Pass them to the game with -edgegapMatchmakerUrl and -edgegapAuthToken, or paste them into Assets/Edgegap/Resources/EdgegapSettings.asset (keep the token out of commits)."
  echo "Free-tier matchmakers run 3 hours; run this script again to start it again."
}

if [ "$DELETE" = 1 ]; then setup_matchmaker
else
  [ "$ONLY" = matchmaker ] || setup_registry
  [ "$ONLY" = registry ] || setup_matchmaker
fi
