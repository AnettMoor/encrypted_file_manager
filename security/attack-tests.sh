#!/usr/bin/env bash
# Security attack test suite: sends sample attack vectors at the running app and
# checks that each one is mitigated. Complements csrf-demo/csrf-check.sh and
# access-control-demo/idor-check.sh.
#
# Usage: ./attack-tests.sh [base-url]          (default: https://localhost)
#
# Run at most once per minute: the rate-limit test exhausts the login budget for your IP.
# Registration is limited to 20 per 15 minutes per IP and one run registers 7 users,
# so wait 15 minutes after two runs.
# Requires: curl, python3

BASE="${1:-https://localhost}"
API="$BASE/api/v1"
ORIGIN="${ORIGIN:-$BASE}"
RUN=$(date +%s)
PASSWORD='Str0ng!Pass#2026'
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
pass=0; fail=0

json_field() { python3 -c "import sys,json
try: print(json.load(sys.stdin).get('$1',''))
except Exception: print('')"; }

# req [jwt] method path [extra curl args...] -> status code; body in $TMP/body, headers in $TMP/headers
req() {
  local jwt="$1" method="$2" path="$3"; shift 3
  local auth=(); [[ -n "$jwt" ]] && auth=(-H "Authorization: Bearer $jwt")
  curl -sk -o "$TMP/body" -D "$TMP/headers" -w '%{http_code}' -X "$method" "$API$path" \
    -H "Origin: $ORIGIN" "${auth[@]}" "$@"
}

login() { # username password [cookie-jar] -> status code
  local jar=(); [[ -n "$3" ]] && jar=(-c "$3")
  local body; body=$(creds "$1" "$2")
  req "" POST /auth/login -H 'Content-Type: application/json' "${jar[@]}" -d "$body"
}

register() { # username [cookie-jar] -> prints JWT
  local jar=(); [[ -n "$2" ]] && jar=(-c "$2")
  local body; body=$(creds "$1" "$PASSWORD")
  req "" POST /auth/register -H 'Content-Type: application/json' "${jar[@]}" -d "$body" > /dev/null
  json_field jwt < "$TMP/body"
}

check() { # id name expected actual
  if [[ "$4" == "$3" ]]; then
    printf '  PASS  %-6s %-56s %s\n' "$1" "$2" "$4"; pass=$((pass+1))
  else
    printf '  FAIL  %-6s %-56s got %s, expected %s\n' "$1" "$2" "$4" "$3"; fail=$((fail+1))
    printf '        response: %s\n' "$(head -c 300 "$TMP/body" 2>/dev/null)"
  fi
}

header() { grep -i "^$1:" "$TMP/headers" | head -1 | cut -d' ' -f2- | tr -d '\r'; }
leaks()  { grep -c -i -E 'exception|stack|   at |npgsql|System\.|App\.|DTOs' "$TMP/body"; }

# JSON bodies are built in variables: bash 3.2 (macOS) mangles escaped quotes inside "$( )".
creds() { printf '{"username":"%s","password":"%s"}' "$1" "$2"; }

echo "Target: $API"
USER_JWT=$(register "tester_$RUN")
[[ -z "$USER_JWT" ]] && { echo "Registration failed — is the stack running?"; exit 1; }

# ── SQL injection ────────────────────────────────────────────────────────────
echo; echo "SQL injection:"
check SQL-1 "Login bypass: username ' OR '1'='1' --"        401 \
  "$(login "' OR '1'='1' --" "anything123")"
check SQL-2 "Search: ' OR 1=1 -- returns no foreign files"  "200 0" \
  "$(req "$USER_JWT" GET "/files?search=%27%20OR%201%3D1%20--") $(python3 -c "import json;print(len(json.load(open('$TMP/body'))))")"
check SQL-3 "Search: '; DROP TABLE \"Files\"; -- is harmless" 200 \
  "$(req "$USER_JWT" GET "/files?search=%27%3B%20DROP%20TABLE%20%22Files%22%3B%20--")"
check SQL-4 "Files table still exists afterwards"           200 \
  "$(req "$USER_JWT" GET /files)"

# ── XSS / malicious uploads ──────────────────────────────────────────────────
echo; echo "XSS and malicious file uploads:"
echo '<script>alert(document.cookie)</script>' > "$TMP/payload.html"
check XSS-1 "Filename <script>alert(1)</script>.html rejected" 400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/payload.html;filename=<script>alert(1)</script>.html")"
check XSS-2 "Filename <img src=x onerror=alert(1)>.png rejected" 400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/payload.html;filename=<img src=x onerror=alert(1)>.png")"
check XSS-3 "HTML file with script content rejected"         400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/payload.html;type=text/html")"
# Script content in an allowed type (.txt) is still stored, so check how it is served back.
req "$USER_JWT" POST /files -F "file=@$TMP/payload.html;filename=payload.txt;type=text/html" > /dev/null
TXT_ID=$(json_field id < "$TMP/body")
req "$USER_JWT" GET "/files/$TXT_ID/download" > /dev/null
check XSS-4 "Download served as application/octet-stream"      "application/octet-stream" "$(header Content-Type)"
check XSS-5 "Download forced to attachment"                    1 \
  "$(header Content-Disposition | grep -c '^attachment')"
check XSS-6 "Download has X-Content-Type-Options: nosniff"     nosniff "$(header X-Content-Type-Options)"

# ── Path traversal / upload validation ───────────────────────────────────────
echo; echo "Path traversal and upload validation:"
echo "traversal" > "$TMP/t.txt"
check FILE-1 "Filename ../../../etc/passwd.txt reduced to basename" "201 passwd.txt" \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/t.txt;filename=../../../etc/passwd.txt") $(json_field fileName < "$TMP/body")"
check FILE-2 "Filename ..\\..\\windows\\win.ini rejected"       400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/t.txt;filename=..\\..\\windows\\win.ini")"
check FILE-3 "Filename of 300 characters rejected"            400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/t.txt;filename=$(printf 'a%.0s' {1..300}).txt")"
: > "$TMP/empty.txt"
check FILE-4 "Empty file rejected"                            400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/empty.txt")"
dd if=/dev/zero of="$TMP/big.bin" bs=1024 count=$((25 * 1024 + 1)) 2>/dev/null
check FILE-5 "File of 25 MB + 1 KB rejected (DoS)"            413 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/big.bin")"
check FILE-6 "Search term of 300 characters rejected"         400 \
  "$(req "$USER_JWT" GET "/files?search=$(printf 'a%.0s' {1..300})")"

# ── File type restriction ────────────────────────────────────────────────────
echo; echo "File type restriction:"
printf '<!DOCTYPE html><html><body><script>alert(1)</script></body></html>\n' > "$TMP/evil.html"
check FILE-7 "evil.html (real HTML) rejected"                 400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/evil.html")"
printf 'MZ\x90\x00\x03\x00\x00\x00' > "$TMP/evil.exe"
check FILE-8 "evil.exe rejected"                              400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/evil.exe")"
check FILE-9 "fake.png containing HTML rejected (signature)"  400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/evil.html;filename=fake.png")"
check FILE-10 "Double extension report.pdf.html rejected"     400 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/evil.html;filename=report.pdf.html")"
python3 -c '
import sys, struct, zlib
chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0))
       + chunk(b"IDAT", zlib.compress(b"\x00\xff\x00\x00")) + chunk(b"IEND", b""))
open(sys.argv[1], "wb").write(png)' "$TMP/valid.png"
check FILE-11 "Valid 1x1 PNG accepted"                        201 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/valid.png;type=image/png")"
printf 'Meeting notes: \xc3\xbcmlauts and \xe2\x82\xac are valid UTF-8.\n' > "$TMP/notes.txt"
check FILE-12 "Valid UTF-8 .txt accepted"                     201 \
  "$(req "$USER_JWT" POST /files -F "file=@$TMP/notes.txt;type=text/plain")"

# ── Authentication / token attacks ───────────────────────────────────────────
echo; echo "Authentication and token tampering:"
check AUTH-1 "No token"                                       401 "$(req "" GET /files)"
check AUTH-2 "Garbage token"                                  401 "$(req "not.a.jwt" GET /files)"
TAMPERED=$(python3 - "$USER_JWT" <<'EOF'
import sys, json, base64
h, p, s = sys.argv[1].split('.')
pad = lambda x: x + '=' * (-len(x) % 4)
claims = json.loads(base64.urlsafe_b64decode(pad(p)))
claims['exp'] = claims.get('exp', 0) + 10**8          # extend expiry by ~3 years
for k in list(claims):                               # try to become another user
    if 'nameidentifier' in k or k == 'sub': claims[k] = '00000000-0000-0000-0000-000000000001'
enc = lambda d: base64.urlsafe_b64encode(json.dumps(d).encode()).rstrip(b'=').decode()
print(f"{h}.{enc(claims)}.{s}")                     # original signature, modified payload
print(f"{enc({'alg':'none','typ':'JWT'})}.{enc(claims)}.")  # alg=none, no signature
EOF
)
check AUTH-3 "Payload modified, original signature kept"      401 "$(req "$(sed -n 1p <<< "$TAMPERED")" GET /files)"
check AUTH-4 "alg=none unsigned token"                        401 "$(req "$(sed -n 2p <<< "$TAMPERED")" GET /files)"
DUP=$(creds "tester_$RUN" "$PASSWORD"); WEAK=$(creds "weak_$RUN" "password")
check AUTH-5 "Registering an existing username is generic"    "409 Registration failed." \
  "$(req "" POST /auth/register -H 'Content-Type: application/json' -d "$DUP") $(json_field message < "$TMP/body")"
check AUTH-6 "Weak password rejected at registration"         "400 1" \
  "$(req "" POST /auth/register -H 'Content-Type: application/json' -d "$WEAK") $(grep -c -i 'password' "$TMP/body")"
WEAK_EXISTING=$(creds "tester_$RUN" "password")
check AUTH-8 "Weak password + existing username looks like a new one" "$(cat "$TMP/body")" \
  "$(req "" POST /auth/register -H 'Content-Type: application/json' -d "$WEAK_EXISTING" > /dev/null; cat "$TMP/body")"
UNKNOWN=$(login "nobody_$RUN" "Wrong!Pass#1"; echo " $(json_field message < "$TMP/body")")
WRONGPW=$(login "tester_$RUN" "Wrong!Pass#1"; echo " $(json_field message < "$TMP/body")")
check AUTH-7 "Unknown user and wrong password look identical" "$UNKNOWN" "$WRONGPW"

# ── Brute force ──────────────────────────────────────────────────────────────
echo; echo "Brute force:"
register "victim_$RUN" > /dev/null
for _ in 1 2 3 4; do login "victim_$RUN" "Wrong!Pass#1" > /dev/null; done
check BRUTE-1 "Correct password refused after 5 failures (throttle)" 401 \
  "$(login "victim_$RUN" "Wrong!Pass#1" > /dev/null; login "victim_$RUN" "$PASSWORD")"
got429=0
for _ in $(seq 1 10); do [[ "$(login "nobody_$RUN" "Wrong!Pass#1")" == 429 ]] && got429=1; done
check BRUTE-2 "Rapid login attempts throttled (429)"          1 "$got429"

# ── Error handling / information disclosure ──────────────────────────────────
echo; echo "Error handling and security headers:"
check ERR-1 "Malformed JSON gives 400"                        400 \
  "$(req "" POST /auth/register -H 'Content-Type: application/json' -d '{"username": ')"
check ERR-2 "No stack trace / internals in error body"        0 "$(leaks)"
check ERR-3 "Unknown file ID gives 404 with no details"       "404 0" \
  "$(req "$USER_JWT" GET /files/00000000-0000-0000-0000-000000000000) $(leaks)"
curl -sk -D "$TMP/headers" -o /dev/null "$BASE/"
check HDR-1 "Content-Security-Policy restricts scripts"       1 \
  "$(header Content-Security-Policy | grep -c "script-src 'self'")"
check HDR-2 "X-Frame-Options: DENY (clickjacking)"            DENY "$(header X-Frame-Options)"
check HDR-3 "X-Content-Type-Options: nosniff"                 nosniff "$(header X-Content-Type-Options)"
check HDR-4 "HTTP redirects to HTTPS"                         1 \
  "$(curl -s -o /dev/null -w '%{http_code} %{redirect_url}' "${BASE/https:/http:}/" | grep -c '^30[178] https://')"

# ── Session / refresh token ──────────────────────────────────────────────────
echo; echo "Session and refresh token:"
SJWT=$(register "session_$RUN" "$TMP/jar")
cookie_line=$(grep RefreshToken "$TMP/jar")
OLD_RT=$(awk '{print $NF}' <<< "$cookie_line")
check SESS-1 "Refresh cookie is HttpOnly, Secure, SameSite=Strict" 1 \
  "$(grep -i '^set-cookie: RefreshToken' "$TMP/headers" | grep -i httponly | grep -i secure | grep -ic 'samesite=strict')"
REFRESH_BODY=$(printf '{"jwt":"%s","refreshToken":""}' "$SJWT")
check SESS-2 "Silent refresh with cookie succeeds (rotation)" 200 \
  "$(req "" POST /auth/refresh-token -b "$TMP/jar" -c "$TMP/jar" -H 'Content-Type: application/json' -d "$REFRESH_BODY")"
NEW_JWT=$(json_field jwt < "$TMP/body")
check SESS-3 "Reusing the rotated (stolen) refresh token fails" 401 \
  "$(req "" POST /auth/refresh-token -H "Cookie: RefreshToken=$OLD_RT" -H 'Content-Type: application/json' -d "$REFRESH_BODY")"
check SESS-4 "Reuse revoked the legitimate session too"       401 \
  "$(req "" POST /auth/refresh-token -b "$TMP/jar" -H 'Content-Type: application/json' \
      -d "$(printf '{"jwt":"%s"}' "$NEW_JWT")")"

echo
echo "Result: $pass passed, $fail failed"
[[ $fail -eq 0 ]]
