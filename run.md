# Running the Project on a Clean Machine

## Prerequisites

Install the following tools before proceeding:

- **[Docker Desktop](https://www.docker.com/products/docker-desktop/)** (includes Docker Compose) — required for all options
- **[Git](https://git-scm.com/)** — to clone the repository
- **[OpenSSL](https://www.openssl.org/)** or **[mkcert](https://github.com/FiloSottile/mkcert)** — to generate the TLS certificate (usually pre-installed on macOS/Linux; available via `winget install ShiningLight.OpenSSL` on Windows)

---

## Step 1 — Clone the repository

```bash
git clone <repository-url>
cd encrypted_file_manager
```

---

## Step 2 — Create the `.env` file

The project reads secrets from a `.env` file in the project root. This command creates it with a random value for every secret:

```bash
cat > .env << EOF
POSTGRES_DB=securefilemanager
POSTGRES_USER=postgres
POSTGRES_PASSWORD=$(openssl rand -hex 24)

JWT_KEY=$(openssl rand -base64 48)
JWT_ISSUER=EncryptedFileManager
JWT_AUDIENCE=EncryptedFileManagerUsers

ENCRYPTION_KEY=$(openssl rand -base64 32)
COLUMN_MASTER_KEY=$(openssl rand -base64 32)
EOF
```

> **Important:** The API refuses to start if `JWT_KEY` is missing, shorter than 32 bytes, or a
> placeholder (`dev-only…`, `changeme…`). `ENCRYPTION_KEY` and `COLUMN_MASTER_KEY` must be
> **Base64 strings that decode to exactly 32 random bytes** (`openssl rand -base64 32`), giving
> full 256-bit AES keys.
> Never commit the `.env` file — it is already listed in `.gitignore`.

---

## Step 3 — Generate a TLS certificate for `localhost`

Nginx serves the frontend over HTTPS and requires a certificate. The `nginx/certs/` directory is already present but the certificate files are git-ignored and must be generated once per clone.

### Option A — OpenSSL (self-signed, browser will warn)

```bash
openssl req -x509 -nodes -days 365 -newkey rsa:2048 \
  -keyout nginx/certs/localhost.key \
  -out nginx/certs/localhost.crt \
  -subj "/CN=localhost" \
  -addext "subjectAltName=DNS:localhost,IP:127.0.0.1"
```

### Option B — mkcert (trusted by the browser, recommended)

```bash
# Install mkcert once (macOS example; see https://github.com/FiloSottile/mkcert for other OSes)
brew install mkcert

# Add mkcert's root CA to the system/browser trust store (one-time)
mkcert -install

# Generate the certificate
mkcert -key-file nginx/certs/localhost.key \
       -cert-file nginx/certs/localhost.crt \
       localhost 127.0.0.1
```

---

## Step 4 — Build and start all services

```bash
docker compose up --build
```

Docker Compose will:
1. Pull the PostgreSQL 16 image
2. Build the ASP.NET Core API image (using the .NET 10 SDK)
3. Build the React/Nginx frontend image
4. Start all three containers; the API waits for PostgreSQL to be healthy before starting
5. Run EF Core migrations automatically on first boot (configured via `DataInitialization:MigrateDatabase`)

The first build takes a few minutes while NuGet packages and npm dependencies are downloaded.

---

## Step 5 — Open the application

| Service | URL |
|---------|-----|
| Frontend (React) | <https://localhost> |
| API (via Nginx proxy) | <https://localhost/api/> |
| PostgreSQL | `localhost:5432` (connect with any DB client) |

HTTP on port 80 redirects automatically to HTTPS.  
If you used a self-signed certificate (Option A above), click **Advanced → Proceed** in the browser to bypass the security warning.

---

## Stopping the application

```bash
# Stop containers, keep the database volume
docker compose down

# Stop containers AND delete all data (full reset)
docker compose down -v
```

---

## Troubleshooting

| Symptom | Fix |
|---------|-----|
| `nginx: [emerg] cannot load certificate` | The `nginx/certs/localhost.crt` or `.key` file is missing — repeat Step 3. |
| `JWT_KEY` error on startup | The key in `.env` is shorter than 32 bytes — use a longer value. |
| `ENCRYPTION_KEY` / `COLUMN_MASTER_KEY` error on startup | The key is not Base64 for exactly 32 bytes — regenerate it with `openssl rand -base64 32`. |
| `CryptographicException` after changing keys | Data encrypted with the old keys cannot be decrypted — reset the volumes with `docker compose down -v`. |
| Port 80 or 443 already in use | Stop any local web server (e.g. Apache, another Nginx) or change the host ports in `docker-compose.yml`. |
| Database connection refused | PostgreSQL container may still be starting — wait a few seconds and check `docker compose logs postgres`. |
| Changes to source code not reflected | Re-run `docker compose up --build` to rebuild the images. |
