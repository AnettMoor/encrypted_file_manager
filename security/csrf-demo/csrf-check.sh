#!/usr/bin/env bash
# CSRF verification: sends state-changing API requests with forged and legitimate
# Origin headers and checks the status codes the API returns.
#
# Usage: ./csrf-check.sh [base-url]      (default: https://localhost)
#   Dev backend without nginx: ./csrf-check.sh http://localhost:5001

BASE="${1:-https://localhost}"
API="$BASE/api/v1"
GOOD_ORIGIN="${GOOD_ORIGIN:-https://localhost}"
EVIL_ORIGIN="https://evil.example"
FAKE_ID="00000000-0000-0000-0000-000000000001"
pass=0; fail=0

check() { # name expected method path origin content-type body
  local name="$1" expected="$2" method="$3" path="$4" origin="$5" ctype="$6" body="$7"
  local args=(-sk -o /dev/null -w '%{http_code}' -X "$method" "$API$path")
  [[ -n "$origin" ]] && args+=(-H "Origin: $origin")
  [[ -n "$ctype"  ]] && args+=(-H "Content-Type: $ctype")
  [[ -n "$body"   ]] && args+=(--data "$body")
  # Send a cookie as a victim's browser would, to show it does not help the attacker
  args+=(-H "Cookie: RefreshToken=stolen-or-victim-cookie")
  local got; got=$(curl "${args[@]}")
  if [[ "$got" == "$expected" ]]; then
    printf '  PASS  %-58s %s\n' "$name" "$got"; pass=$((pass+1))
  else
    printf '  FAIL  %-58s got %s, expected %s\n' "$name" "$got" "$expected"; fail=$((fail+1))
  fi
}

echo "Target: $API"
echo
echo "Forged cross-site requests (must be 403 — blocked by Origin check):"
check "DELETE file from evil origin"            403 DELETE "/files/$FAKE_ID"          "$EVIL_ORIGIN"
check "Restore file via form POST from evil"    403 POST   "/files/$FAKE_ID/restore"  "$EVIL_ORIGIN" "application/x-www-form-urlencoded" "x=1"
check "Logout via form POST from evil origin"   403 POST   "/auth/logout"             "$EVIL_ORIGIN" "application/x-www-form-urlencoded" "x=1"
check "Refresh token (text/plain) from evil"    403 POST   "/auth/refresh-token"      "$EVIL_ORIGIN" "text/plain" '{"jwt":"x","refreshToken":""}'
check "Same-site other port (http://localhost:8000)" 403 POST "/auth/refresh-token"   "http://localhost:8000" "text/plain" '{"jwt":"x"}'
check "Sandboxed iframe (Origin: null)"         403 POST   "/auth/logout"             "null"
echo
echo "Legitimate-origin requests without a Bearer token (must be 401 — origin ok, no auth):"
check "DELETE file from app origin, no JWT"     401 DELETE "/files/$FAKE_ID"          "$GOOD_ORIGIN"
check "Logout from app origin, cookie only"     401 POST   "/auth/logout"             "$GOOD_ORIGIN"
echo
echo "Result: $pass passed, $fail failed"
[[ $fail -eq 0 ]]
