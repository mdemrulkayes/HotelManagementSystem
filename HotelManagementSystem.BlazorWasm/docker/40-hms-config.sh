#!/bin/sh
# Writes the guest site's runtime configuration and security policy (architecture 9.3).
set -eu

fail() { echo "hms-guest: $1" >&2; exit 1; }

# Values end up in JSON and in an nginx header, so only address characters are accepted.
check() {
    name=$1
    shift
    for value in "$@"; do
        case $value in
            http://*|https://*) ;;
            *) fail "setting '$name' must hold http or https addresses" ;;
        esac
        case $value in
            *[!A-Za-z0-9:/._-]*) fail "setting '$name' holds a character that is not allowed in an address" ;;
        esac
    done
}

set -f
[ -n "${GUEST_API_BASE_URL:-}" ] || fail "setting 'GUEST_API_BASE_URL' is required"
# The API address includes /api/, for example http://localhost:5101/api/.
api=${GUEST_API_BASE_URL%/}/
check GUEST_API_BASE_URL "$api"
# The policy allows the API's whole origin: images and other routes are outside /api/.
rest=${api#*://}
api_origin=${api%%://*}://${rest%%/*}
origins=${GUEST_CSP_ORIGINS:-}
images=${GUEST_CSP_IMG_ORIGINS:-}
check GUEST_CSP_ORIGINS $origins
check GUEST_CSP_IMG_ORIGINS $images

mkdir -p /tmp/hms
printf '{\n  "Api": {\n    "BaseAddress": "%s"\n  }\n}\n' "$api" > /tmp/hms/appsettings.json

importmap=$(cat /etc/nginx/hms-importmap.sha)
frames=${origins:-"'none'"}
policy="default-src 'self'; script-src 'self' 'wasm-unsafe-eval' $importmap; style-src 'self' 'unsafe-inline'"
policy="$policy; img-src 'self' data: $api_origin $images; connect-src 'self' $api_origin $origins; frame-src $frames"
policy="$policy; object-src 'none'; base-uri 'self'; frame-ancestors 'self'"
printf 'add_header Content-Security-Policy "%s" always;\n' "$policy" > /tmp/hms/csp.conf
