#!/usr/bin/env bash
# Per-user access control (IDOR) verification.
# Registers two users (Alice and Mallory). Alice uploads a file; Mallory then tries
# every file operation against Alice's file ID. Each attempt must fail with 404
# and Alice's file must remain intact.
#
# Usage: ./idor-check.sh [base-url]      (default: https://localhost)
# Requires: curl, python3

BASE="${1:-https://localhost}"
API="$BASE/api/v1"
ORIGIN="${ORIGIN:-$BASE}"
RUN=$(date +%s)
PASSWORD='Str0ng!Pass#2026'
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
pass=0; fail=0

json_field() { python3 -c "import sys,json; print(json.load(sys.stdin).get('$1',''))"; }

register() { # username -> prints JWT
  curl -sk -X POST "$API/auth/register" -H "Origin: $ORIGIN" \
    -H 'Content-Type: application/json' \
    -d "{\"username\":\"$1\",\"password\":\"$PASSWORD\"}" | json_field jwt
}

req() { # jwt method path [extra curl args...] -> prints status code
  local jwt="$1" method="$2" path="$3"; shift 3
  curl -sk -o "$TMP/body" -w '%{http_code}' -X "$method" "$API$path" \
    -H "Origin: $ORIGIN" -H "Authorization: Bearer $jwt" "$@"
}

check() { # name expected actual
  if [[ "$3" == "$2" ]]; then
    printf '  PASS  %-55s %s\n' "$1" "$3"; pass=$((pass+1))
  else
    printf '  FAIL  %-55s got %s, expected %s\n' "$1" "$3" "$2"; fail=$((fail+1))
  fi
}

echo "Target: $API"
ALICE=$(register "alice_$RUN")
MALLORY=$(register "mallory_$RUN")
if [[ -z "$ALICE" || -z "$MALLORY" ]]; then
  echo "Registration failed — is the stack running and the password policy satisfied?"; exit 1
fi

echo "secret contents of alice" > "$TMP/alice-secret.txt"
req "$ALICE" POST /files -F "file=@$TMP/alice-secret.txt" > /dev/null
FILE_ID=$(json_field id < "$TMP/body")
if [[ -z "$FILE_ID" ]]; then echo "Alice's upload failed: $(cat "$TMP/body")"; exit 1; fi
echo "Alice uploaded file $FILE_ID"
echo

echo "Mallory attacks Alice's file by ID (must all be 404):"
check "GET metadata"        404 "$(req "$MALLORY" GET    "/files/$FILE_ID")"
check "Download contents"   404 "$(req "$MALLORY" GET    "/files/$FILE_ID/download")"
echo "overwritten by mallory" > "$TMP/evil.txt"
check "Overwrite (PUT)"     404 "$(req "$MALLORY" PUT    "/files/$FILE_ID" -F "file=@$TMP/evil.txt")"
check "Delete"              404 "$(req "$MALLORY" DELETE "/files/$FILE_ID")"

echo
echo "Mallory's own listings must not contain Alice's file:"
req "$MALLORY" GET /files > /dev/null
check "File list excludes Alice's file"   0 "$(grep -c "$FILE_ID" "$TMP/body")"
req "$MALLORY" GET "/files?search=alice" > /dev/null
check "Search excludes Alice's file"      0 "$(grep -c "$FILE_ID" "$TMP/body")"

echo
echo "Restore of a deleted file belonging to someone else:"
check "Alice deletes her file"            204 "$(req "$ALICE"   DELETE "/files/$FILE_ID")"
req "$MALLORY" GET /files/deleted > /dev/null
check "Mallory's trash excludes it"       0 "$(grep -c "$FILE_ID" "$TMP/body")"
check "Mallory restores Alice's file"     404 "$(req "$MALLORY" POST   "/files/$FILE_ID/restore")"
check "Mallory purges Alice's file"       404 "$(req "$MALLORY" DELETE "/files/$FILE_ID/permanent")"
check "Mallory empties her own trash"     204 "$(req "$MALLORY" DELETE "/files/deleted")"
check "Alice restores her own file"       204 "$(req "$ALICE"   POST   "/files/$FILE_ID/restore")"

echo
echo "Alice's file is intact:"
check "Alice downloads her file"          200 "$(req "$ALICE" GET "/files/$FILE_ID/download")"
check "Contents unchanged"                0   "$(cmp -s "$TMP/body" "$TMP/alice-secret.txt"; echo $?)"
check "No token at all"                   401 "$(req "" GET "/files/$FILE_ID")"

echo
echo "Alice permanently deletes her file:"
check "Purge refused while not in trash"  404 "$(req "$ALICE" DELETE "/files/$FILE_ID/permanent")"
check "Alice deletes her file"            204 "$(req "$ALICE" DELETE "/files/$FILE_ID")"
check "Alice purges it from the trash"    204 "$(req "$ALICE" DELETE "/files/$FILE_ID/permanent")"
check "Download after purge"              404 "$(req "$ALICE" GET    "/files/$FILE_ID/download")"
check "Restore after purge"               404 "$(req "$ALICE" POST   "/files/$FILE_ID/restore")"

echo
echo "Result: $pass passed, $fail failed"
[[ $fail -eq 0 ]]
