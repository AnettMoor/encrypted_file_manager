
# Secure Web-Based File Encryption and Management System

## Scope

This project is a web-based file encryption and management system that allows
authenticated users to securely upload, encrypt, store, and download their own
files. It is developed for the web application security course project
(Project 1), building on the Secure File Manager concept from the Secure
Programming course.

The system focuses on applying web application security techniques covered in
the course, including:

- JWT-based authentication with rotated, cookie-stored refresh tokens
- Server-side encryption of file contents and filenames (AES-256-GCM)
- CSRF defence (Bearer-token API auth, Origin checks, `SameSite=Strict`
  cookies — see [CSRF protection](#csrf-protection)) and XSS defence
- Input validation and secure file handling
- Per-user, role-based access control on all file operations
- SQL injection prevention via parameterized queries (EF Core)
- Secure error handling and structured logging

**Tech stack:** ASP.NET Core Web API (C#), React (Vite) frontend, PostgreSQL
database, Docker / Docker Compose for local orchestration.


## Planned routes and features

> Status: planned for Checkpoints 2 and 3. Not yet implemented at
> Checkpoint 1.

### Authentication (`/api/v1/identity/account`)

| Method | Route      | Description                                                          |
|--------|------------|-----------------------------------------------------------------------|
| POST   | `/register`| Register a new user account (password hashed with Argon2id)           |
| POST   | `/login`   | Authenticate and receive a JWT access token + refresh token cookie    |
| POST   | `/refresh` | Rotate an expired JWT using the refresh token cookie                  |
| POST   | `/logout`  | Invalidate the current refresh token server-side                      |

### Files (`/api/v1/files`)

| Method | Route            | Description                                              |
|--------|-------------------|-------------------------------------------------------------|
| GET    | `/`               | List the current user's files (decrypted metadata only)      |
| POST   | `/upload`         | Upload a file; content and filename are encrypted server-side |
| GET    | `/{id}/download`  | Decrypt and stream an owned file back to the client            |
| DELETE | `/{id}`           | Securely delete an owned file and its stored ciphertext        |

### Planned frontend features

- Registration and login forms, with the JWT held in memory (not
  `localStorage`/`sessionStorage`) and refreshed automatically on expiry
- File list view with upload, download, and delete actions
- Generic, non-revealing error states for failed operations (no stack traces
  or internal details surfaced to the user)

## Security design summary

- File contents and filenames are encrypted server-side with AES-256-GCM,
  each under its own initialization vector, before being persisted; file
  storage never holds plaintext, and the database never holds plaintext
  filenames.
- PostgreSQL stores metadata only (encrypted filename, owner, timestamps,
  size) — never raw file bytes.
- Every file operation is checked against the requesting user's ownership
  before it is performed.
- Passwords are hashed with Argon2id; JWTs are short-lived (5-15 min) and
  carry no sensitive claims; refresh tokens are rotated on every use and
  reuse of an invalidated token revokes all of that user's sessions.
- All traffic between the browser and the API is served over HTTPS/TLS.

### Always Encrypted — client-side column encryption

Sensitive database columns are protected with a client-side encryption
scheme that mirrors SQL Server's **Always Encrypted** feature.  Encryption
and decryption happen entirely inside the .NET application process (the
"client"), so the database server never sees plaintext values:

| Layer | What the server sees |
|-------|----------------------|
| Network (app → DB) | AES-256-GCM ciphertext (Base64) |
| DB server memory | AES-256-GCM ciphertext (Base64) |
| DB disk / WAL / backups | AES-256-GCM ciphertext (Base64) |

**Protected columns:**

| Table | Columns |
|-------|---------|
| `AuditLogs` | `IpAddress`, `Action`, `Details`, `BeforeAction`, `AfterAction` |
| `LoginAttempts` | `IpAddress`, `OutCome`, `ErrorMessage` |
| `AspNetUsers` | `Email`, `NormalizedEmail`, `UserName`, `NormalizedUserName` |

**Key hierarchy (mirrors Always Encrypted):**

- **Column Master Key (CMK)** — a random 32-byte AES-256 key (Base64-encoded) stored *outside* the
  database in `Encryption:ColumnMasterKey` (the `COLUMN_MASTER_KEY` environment
  variable or a key vault, never `appsettings.json`).  The database server never has access to it.
- **Column Encryption Key (CEK)** — a fresh 12-byte random nonce is
  generated for every write, so the same plaintext always produces a
  different ciphertext (randomised / non-deterministic encryption).

**Wire format** stored in each column (Base64-encoded):

```
[ 1 byte version | 12 bytes nonce | 16 bytes GCM tag | N bytes ciphertext ]
```

**Implementation:**

- [`IColumnEncryptionService`](Backend/Backend/App.Application/Interfaces/IColumnEncryptionService.cs) — interface
- [`ColumnEncryptionService`](Backend/Backend/App.Application/Services/ColumnEncryptionService.cs) — AES-256-GCM implementation
- [`EncryptedConverter`](Backend/Backend/App.Infrastructure/Converters/EncryptedConverter.cs) — EF Core `ValueConverter` that wires encryption into the ORM read/write path
- [`AppDbContext.OnModelCreating`](Backend/Backend/App.Infrastructure/Services/AppDbContext.cs) — applies the converter to every sensitive column

### CSRF protection

Cross-site request forgery is blocked by several independent layers, so no
single misconfiguration re-opens the attack:

| Layer | What it stops |
|-------|---------------|
| **Bearer-token API auth** | All file endpoints and `/auth/logout` require `Authorization: Bearer <jwt>`. The JWT is held in React memory only, and browsers never attach it automatically, so a forged request arrives unauthenticated (401). |
| **Origin check middleware** | Every state-changing (`POST`/`PUT`/`PATCH`/`DELETE`) `/api` request whose `Origin` (or `Referer`) is not in `Cors:AllowedOrigins` is rejected with 403 before authentication runs, and logged as `CsrfOriginRejected`. This also covers same-site attackers on another port (e.g. `http://localhost:8000`), which `SameSite` cookies do not. |
| **`SameSite=Strict` refresh cookie** | The `RefreshToken` cookie is `HttpOnly; Secure; SameSite=Strict`, so browsers do not send it on cross-site requests. |
| **JSON-only token refresh** | `/auth/refresh-token` requires a JSON body containing the user's JWT. HTML forms cannot send `application/json`, a cross-origin `fetch` with JSON triggers a CORS preflight that fails for non-allowlisted origins, and the attacker does not know the JWT. |
| **Strict CORS allowlist** | Only origins in `Cors:AllowedOrigins` may make credentialed cross-origin calls or read responses. |

**Implementation:**

- [`CsrfOriginMiddleware`](Backend/Backend/WebApp/Middleware/CsrfOriginMiddleware.cs) — Origin/Referer validation for unsafe API requests
- [`Program.cs`](Backend/Backend/WebApp/Program.cs) — shares one origin allowlist between CORS and the CSRF check
- [`AuthController.SetRefreshTokenCookie`](Backend/Backend/WebApp/ApiControllers/AuthController.cs) — refresh cookie flags
- [`client.ts`](Frontend/src/api/client.ts) — in-memory JWT injected as a Bearer header

**Verification (demonstration attempt):** [`security/csrf-demo/`](security/csrf-demo/)
contains an automated check and a browser-based attacker page. With the stack
running (`docker compose up --build`):

```bash
./security/csrf-demo/csrf-check.sh
```

```
Forged cross-site requests (must be 403 — blocked by Origin check):
  PASS  DELETE file from evil origin                               403
  PASS  Restore file via form POST from evil                       403
  PASS  Logout via form POST from evil origin                      403
  PASS  Refresh token (text/plain) from evil                       403
  PASS  Same-site other port (http://localhost:8000)               403
  PASS  Sandboxed iframe (Origin: null)                            403

Legitimate-origin requests without a Bearer token (must be 401 — origin ok, no auth):
  PASS  DELETE file from app origin, no JWT                        401
  PASS  Logout from app origin, cookie only                        401

Result: 8 passed, 0 failed
```

For the in-browser attack, log in at `https://localhost`, then serve the
attacker page from a different origin and click each attack:

```bash
cd security/csrf-demo && python3 -m http.server 8000
# open http://localhost:8000/attacker.html
```

Hidden form POSTs return 403, JSON/`DELETE` fetches are blocked by the
browser's CORS check, and the victim stays logged in with their files
unchanged.

## Running locally

### Prerequisites

- [Docker](https://www.docker.com/) and Docker Compose
- [.NET SDK](https://dotnet.microsoft.com/) (8.0+) - only needed if running
  the API outside Docker, e.g. for debugging
- [Node.js](https://nodejs.org/) (18+) and npm - only needed if running the
  frontend outside Docker

### Option A: run everything with Docker Compose (recommended)

1. Copy the example environment file and fill in local secrets:

   ```bash
   cp .env.example .env
   ```

   `.env` must define at minimum:

   ```
   POSTGRES_DB=securefilemanager
   POSTGRES_USER=postgres
   POSTGRES_PASSWORD=<choose_a_local_password>
   JWT_KEY=<a_random_32+_byte_secret>
   JWT_ISSUER=EncryptedFileManager
   JWT_AUDIENCE=EncryptedFileManagerUsers
   ENCRYPTION_KEY=<output of: openssl rand -base64 32>
   COLUMN_MASTER_KEY=<a different output of: openssl rand -base64 32>
   ```

2. Generate a self-signed TLS certificate for `localhost` (one-time setup):

   ```bash
   openssl req -x509 -nodes -days 365 -newkey rsa:2048 \
     -keyout nginx/certs/localhost.key \
     -out nginx/certs/localhost.crt \
     -subj "/CN=localhost" \
     -addext "subjectAltName=DNS:localhost,IP:127.0.0.1"
   ```

   The certificate files are git-ignored and must be generated on every fresh
   clone. To avoid the browser's "Not Secure" warning you can instead use
   [mkcert](https://github.com/FiloSottile/mkcert):

   ```bash
   mkcert -install
   mkcert -key-file nginx/certs/localhost.key -cert-file nginx/certs/localhost.crt localhost 127.0.0.1
   ```

3. Start all services:

   ```bash
   docker compose up --build
   ```

4. The services will be available at:
   - Frontend: `https://localhost` (Nginx terminates TLS; HTTP on port 80
     redirects automatically to HTTPS)
   - API (via Nginx proxy): `https://localhost/api/`
   - PostgreSQL: `localhost:5432` (for inspection with a DB client)

5. Stop and remove containers:

   ```bash
   docker compose down
   ```

   Add `-v` to also remove the PostgreSQL data volume and reset the database.

### Option B: run services individually (for debugging)

**Database** - start only PostgreSQL via Docker:

```bash
docker compose up postgres
```

**Backend:**

```bash
cd Backend/Backend/WebApp
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Database=securefilemanager;Username=postgres;Password=<your_password>"
dotnet user-secrets set "JWT:Key" "<a_random_32+_byte_secret>"
dotnet user-secrets set "Encryption:Key" "$(openssl rand -base64 32)"
dotnet user-secrets set "Encryption:ColumnMasterKey" "$(openssl rand -base64 32)"
dotnet ef database update
dotnet dev-certs https --trust
dotnet run
```

### Notes

- Never commit real secrets, connection strings, JWT signing keys, or a
  populated `.env` file to this repository. `.env` is listed in
  `.gitignore`; only `.env.example` (with placeholder values) is committed.
- The database schema is created and updated via EF Core migrations, added
  starting at Checkpoint 2.
- In production, container images would run with `RequireHttpsMetadata =
  true`, a properly issued TLS certificate, and secrets injected via the
  deployment environment rather than `.env`.