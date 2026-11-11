# Security tests

These are the security tests for the project. They're shell scripts that send actual attack
requests to the app running in Docker (https://localhost) and check what comes back.

Scripts:

- `attack-tests.sh`: SQL injection, XSS, path traversal, upload limits, JWT tampering,
  file type restriction, brute force, error messages, headers and refresh tokens (43 checks)
- `csrf-demo/csrf-check.sh`: CSRF (12 checks)
- `access-control-demo/idor-check.sh`: accessing another user's files (13 checks)

68 checks in total.

To run them, start the app with `docker compose up --build` and then:

```
./security/attack-tests.sh
./security/csrf-demo/csrf-check.sh
./security/access-control-demo/idor-check.sh
```

Don't run `attack-tests.sh` twice within a minute, since the rate limit test uses up the login
attempts for your IP. Registration is limited to 20 per 15 minutes per IP and one run registers
7 users, so wait 15 minutes after two runs. `csrf-check.sh` registers one user per run.


## SQL injection

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| SQL-1 | Login with username `' OR '1'='1' --` | 401 | EF Core sends the username as a parameter, so it's just compared as text |
| SQL-2 | Search for `' OR 1=1 --` | 200, no other users' files | Search happens in memory on the user's own decrypted filenames, the term never goes into SQL |
| SQL-3 | Search for `'; DROP TABLE "Files"; --` | 200 | Same as above |
| SQL-4 | List files after SQL-3 | 200 | Table is still there |


## XSS and malicious uploads

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| XSS-1 | Upload a file named `<script>alert(1)</script>.html` | 400 | FileNameValidator rejects `<`, `>`, quotes etc. |
| XSS-2 | Upload a file named `<img src=x onerror=alert(1)>.png` | 400 | Same |
| XSS-3 | Upload an HTML file with a script inside | 400 | `.html` isn't on the file type allowlist |
| XSS-4 | Upload the same script as `payload.txt` (allowed), download it and check Content-Type | application/octet-stream | The browser's original content type isn't used |
| XSS-5 | Check Content-Disposition | attachment | File gets saved, not opened in the app's origin |
| XSS-6 | Check X-Content-Type-Options | nosniff | Set in nginx |

React escaping and the CSP also protect against XSS but aren't tested separately here
(HDR-1 checks that the CSP header is there).


## Path traversal and upload limits

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| FILE-1 | Filename `../../../etc/passwd.txt` | 201, saved as `passwd.txt` | Path.GetFileName drops the directories, and the file on disk is named by a random GUID anyway |
| FILE-2 | Filename `..\..\windows\win.ini` | 400 | Backslash isn't allowed |
| FILE-3 | 300 character filename | 400 | Max is 255 |
| FILE-4 | Empty file | 400 | |
| FILE-5 | File just over 25 MB | 413 | Limit is set in nginx, ASP.NET and the controller |
| FILE-6 | 300 character search term | 400 | Max is 255 |


## File type restriction

Only `.pdf .txt .png .jpg .jpeg .gif .docx .xlsx .pptx .zip` are accepted (FileTypeValidator).
The extension of the cleaned filename has to be on that list and the first bytes of the file
have to match the extension's signature. `.txt` has no signature, so it is rejected if the first
8 KB contain a null byte or aren't valid UTF-8. The check runs before encryption, so nothing is
written to disk or the database. The response is always "File type not allowed." and the
security log records whether the extension or the signature failed, without the filename.

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| FILE-7 | `evil.html` containing real HTML | 400 | `.html` isn't on the allowlist |
| FILE-8 | `evil.exe` with an `MZ` header | 400 | `.exe` isn't on the allowlist |
| FILE-9 | HTML content uploaded as `fake.png` | 400 | Doesn't start with the PNG signature `89 50 4E 47 0D 0A 1A 0A` |
| FILE-10 | `report.pdf.html` | 400 | Only the last extension counts, and `.html` isn't allowed |
| FILE-11 | A valid 1x1 PNG | 201 | Allowed extension and matching signature |
| FILE-12 | A UTF-8 `.txt` file | 201 | No null bytes, valid UTF-8 |


## Authentication and JWT tampering

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| AUTH-1 | No token | 401 | |
| AUTH-2 | Token is just `not.a.jwt` | 401 | |
| AUTH-3 | Real JWT with the user ID and expiry changed, old signature kept | 401 | Signature check fails |
| AUTH-4 | Unsigned token with `alg: none` | 401 | Only tokens signed with our key are accepted |
| AUTH-5 | Register a username that already exists | 409 "Registration failed." | Doesn't say the user exists |
| AUTH-6 | Register with the password `password` | 400 | Identity password policy |
| AUTH-7 | Login with a nonexistent user vs. a wrong password | Both 401 "Invalid credentials." | Can't tell which usernames exist |
| AUTH-8 | Register an existing username with the password `password` | Same 400 body as AUTH-6 | The password is checked before the username, so weak-password probes can't tell which usernames exist |


## Brute force

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| BRUTE-1 | 5 wrong passwords, then the right one | 401 | That username is blocked for 15 minutes from this IP only. After 20 failures from any IPs the account is locked for 15 minutes, which an attacker can abuse to lock the real user out temporarily. The response looks the same as a wrong password |
| BRUTE-2 | More than 10 logins in a minute from one IP | 429 | Login rate limit |


## Error messages and headers

| Test | Input | Result | Notes |
|------|-------|--------|-------|
| ERR-1 | Broken JSON in the request | 400 | |
| ERR-2 | Check that error for internal details | Nothing leaked | Used to show internal class names, fixed with AllowInputFormatterExceptionMessages = false |
| ERR-3 | Request a file ID that doesn't exist | 404, no details | |
| HDR-1 | Content-Security-Policy | has `script-src 'self'` | Set in nginx |
| HDR-2 | X-Frame-Options | DENY | Clickjacking |
| HDR-3 | X-Content-Type-Options | nosniff | |
| HDR-4 | Open the site over http | 301 to https | |


## Refresh token

| Test | Input | Result | Why it's safe |
|------|-------|--------|---------------|
| SESS-1 | Check the refresh cookie flags | HttpOnly, Secure, SameSite=Strict | JavaScript can't read it |
| SESS-2 | Refresh using the cookie | 200, new token | Refresh token changes every time it's used |
| SESS-3 | Use the old refresh token again right after rotating it | 401 | Every refresh token works once. Reuse (including two requests at the same time) is treated as a stolen token |
| SESS-4 | Use the newest token after SESS-3 | 401 | When a stolen token is detected, all of the user's tokens are revoked |


## CSRF (csrf-check.sh)

| Test | Request | Result | Notes |
|------|---------|--------|-------|
| CSRF-1 | DELETE a file with `Origin: https://evil.example` | 403 | Blocked by CsrfOriginMiddleware |
| CSRF-2 | Restore a file with an HTML form from evil.example | 403 | |
| CSRF-3 | Logout with a form from evil.example | 403 | |
| CSRF-4 | Refresh token as text/plain from evil.example | 403 | text/plain skips the CORS preflight, so this one relies on the origin check |
| CSRF-5 | Request from `http://localhost:8000` | 403 | Same site, different port. SameSite cookies don't stop this, the origin check does |
| CSRF-6 | Request with `Origin: null` (sandboxed iframe) | 403 | |
| CSRF-7 | DELETE from the real frontend origin but without a JWT | 401 | Origin is fine but there's still no login |
| CSRF-8 | Logout from the real origin with only the cookie | 401 | The cookie by itself doesn't log you in |
| CSRF-9 | Multipart file upload from evil.example | 403 | A form can send multipart without a CORS preflight, so this relies on the origin check |
| CSRF-10 | Login from evil.example with the attacker's valid credentials (login CSRF) | 403 | Stops an attacker from logging the victim into the attacker's account. The same credentials log in fine from the real origin |
| CSRF-11 | Registration from evil.example | 403 | |
| CSRF-12 | Multipart file update (PUT) from evil.example | 403 | |

The origin check runs before the rate limiter, so forged requests don't use up the login or
registration limits.


## Accessing other users' files (idor-check.sh)

The script makes two users, Alice and Mallory. Alice uploads a file and Mallory tries to
do things to it using its ID.

| Test | What Mallory tries | Result |
|------|--------------------|--------|
| IDOR-1 | Get the file's info | 404 |
| IDOR-2 | Download it | 404 |
| IDOR-3 | Overwrite it | 404 |
| IDOR-4 | Delete it | 404 |
| IDOR-5 | Find it in her own file list or search | Not there |
| IDOR-6 | Find it in her trash after Alice deletes it | Not there |
| IDOR-7 | Restore it | 404 |
| IDOR-8 | Permanently delete it from Alice's trash, then empty her own trash | 404, and Alice's file survives |

After that, Alice can still restore and download her file (204 / 200) and the contents
are the same as what she uploaded. A request without a token gets 401.

Finally the script checks secure deletion (DEL-1): a file that is not in the trash cannot
be purged (404). Once Alice deletes it and purges it from the trash (204), download and
restore both return 404, because the encrypted file on disk has been overwritten and
removed and its database row, including the nonce and tag, is gone.

All file queries filter on the file ID and the user ID from the JWT, so Mallory's
queries just don't find anything. It returns 404 instead of 403 so she can't tell whether
the file exists.


## Problems found while testing

These came up while writing and running the tests and are fixed now:

- SameSite=Strict wasn't enough for CSRF because a page on another port of localhost
  still counts as the same site. Added the origin check middleware.
- Downloads were sent with whatever content type the browser gave at upload. Now always
  application/octet-stream as an attachment.
- Filenames weren't validated at all. Added FileNameValidator.
- Any file type could be uploaded, including HTML and executables. Added an extension
  allowlist with a file signature check (FileTypeValidator).
- No real upload size limit, and the whole file is kept in memory while encrypting.
  Set 25 MB everywhere.
- Restore loaded the file first and checked the owner afterwards, and the trash queries
  used a property EF couldn't translate. Both filter by owner in the query now.
- The audit log was saving JWTs because its exclude list had `/api/auth/login` but the
  real path is `/api/v1/auth/login`.
- Behind nginx every request looked like it came from nginx's IP, so the per-IP rate
  limit was really one shared limit for everybody. Added forwarded headers support.
- Silent refresh never worked: the JWT was longer than the 512 character limit in the
  DTO, and the empty refreshToken the frontend sends was rejected as missing.
- Refresh token rotation was never saved to the database because the DbContext uses
  NoTracking by default. That also meant reusing a stolen token was never detected.
  Fixed with AsTracking().
- Broken JSON gave an error message containing internal class names.
