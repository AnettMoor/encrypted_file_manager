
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
- CSRF and XSS defence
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
   ENCRYPTION_KEY=<a_random_32_byte_key>
   ```

2. Start all services (API + PostgreSQL):

   ```bash
   docker compose up --build
   ```

3. The services will be available at:
  - API: `http://localhost:5001`
  - PostgreSQL: `localhost:5432` (for inspection with a DB client)

4. Stop and remove containers:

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
dotnet user-secrets set "Encryption:Key" "<a_random_32_byte_key>"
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