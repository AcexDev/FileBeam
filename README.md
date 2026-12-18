# FileBeam

FileBeam is an ASP.NET Core 10 API for account-scoped file uploads. It authenticates requests with API keys, stores account and upload metadata in PostgreSQL, and stores file objects through provider adapters. Cloudinary and Backblaze B2 are supported.

## Features

- Bearer API-key authentication with per-key scopes
- Account creation restricted to the bootstrap owner
- API-key creation, listing, detail lookup, updates, and revocation
- Single and batch file uploads, with per-account upload history
- Idempotent account creation with encrypted API-key replay
- A consistent JSON response envelope
- Request rate limiting and structured logs
- OpenAPI JSON and Swagger UI
- Anonymous `/health` liveness endpoint

## Project layout

- `Contracts/` contains HTTP request and response types.
- `Controllers/` contains the API endpoints.
- `Data/` contains the EF Core database context.
- `Migrations/` contains PostgreSQL schema changes.
- `Models/` contains persisted entities.
- `Responses/` contains the shared response envelope and error type.
- `Security/` contains API-key authentication.
- `Services/IFileStorage.cs` defines the storage contract; `Services/CloudinaryStorage.cs` and `Services/BackblazeStorage.cs` implement it.
- `Services/` also contains API-key and account-creation secret-protection services.
- `Setup/` contains the one-time bootstrap command.
- `Validation/` contains request validators and the MVC validation filter.

## Requirements

- .NET 10 SDK
- PostgreSQL
- Credentials for the selected storage provider

## Configuration

Keep credentials out of source control. For local development, set them with .NET User Secrets from the project directory:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=filebeam_dev;Username=postgres;Password=YOUR_PASSWORD"
dotnet user-secrets set "Cloudinary:CloudName" "YOUR_CLOUD_NAME"
dotnet user-secrets set "Cloudinary:ApiKey" "YOUR_CLOUDINARY_API_KEY"
dotnet user-secrets set "Cloudinary:ApiSecret" "YOUR_CLOUDINARY_API_SECRET"

$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$randomBytes = New-Object byte[] 32
$rng.GetBytes($randomBytes)
$encryptionKey = [Convert]::ToBase64String($randomBytes)
$rng.Dispose()
dotnet user-secrets set "AccountCreation:EncryptionKey" $encryptionKey
```

`AccountCreation:EncryptionKey` must be Base64 that decodes to exactly 32 bytes. Keep it stable and backed up: previously stored idempotency responses cannot be decrypted if the key is lost or changed.

These settings can also be supplied through environment variables. Nested keys use double underscores:

| Setting | Environment variable |
| --- | --- |
| PostgreSQL connection | `ConnectionStrings__DefaultConnection` |
| Active storage provider (`cloudinary` or `backblaze`) | `Storage__Provider` |
| Cloudinary cloud name | `Cloudinary__CloudName` |
| Cloudinary API key | `Cloudinary__ApiKey` |
| Cloudinary API secret | `Cloudinary__ApiSecret` |
| Backblaze B2 key ID | `Backblaze__KeyId` |
| Backblaze B2 application key | `Backblaze__ApplicationKey` |
| Backblaze B2 bucket name | `Backblaze__BucketName` |
| Backblaze B2 S3 endpoint URL | `Backblaze__ServiceUrl` |
| Backblaze B2 public base URL (optional) | `Backblaze__PublicBaseUrl` |
| Backblaze presigned URL lifetime in minutes (optional, default `60`) | `Backblaze__PresignedUrlMinutes` |
| Account-creation encryption key | `AccountCreation__EncryptionKey` |

The active storage provider is selected via `Storage:Provider` (`cloudinary` by default, or `backblaze`) and routed through `IFileStorageRouter`. Configure the credentials for the selected provider. Direct uploads are supported by both adapters. `IFileStorage` separates upload/delete handling from each provider implementation; deletes automatically route to the provider recorded on the `UploadRecord`.

## Run locally

```powershell
dotnet restore
dotnet run
```

The HTTP launch profile listens at `http://localhost:5105`. Run the HTTPS profile with:

```powershell
dotnet run --launch-profile https
```

### Swagger and OpenAPI

Swagger UI is available at `/swagger` and the OpenAPI JSON is at `/openapi/v1.json` in all environments. Swagger UI includes a bearer authorization control for protected endpoints. Paste the API key itself; Swagger adds the `Bearer` prefix.

## Initialize the database and bootstrap account

Run the bootstrap command once against the configured database:

```powershell
dotnet run -- --bootstrap
```

The command applies pending EF Core migrations, prompts for the first account name, and creates its initial API key with `uploads:read`, `uploads:write`, and `keys:manage`. Save the displayed key securely; its secret is shown only at creation. Bootstrap refuses to create another initial account if one already exists.

For an existing deployment, apply pending migrations before deploying code that depends on the new schema. The bootstrap command is not a routine deployment command and must not be run again after the first account is created.

## Authentication and scopes

Send an API key in the `Authorization` header:

```http
Authorization: Bearer upl_live_YOUR_KEY
```

| Scope | Purpose |
| --- | --- |
| `uploads:write` | Upload files |
| `uploads:read` | List and retrieve uploads belonging to the account |
| `keys:manage` | Create, list, inspect, update, and revoke API keys |

Keys created through `POST /v1/api-keys` may only have `uploads:read` and `uploads:write`. They cannot grant `keys:manage`; key-management access is provisioned on the bootstrap key and on the initial key issued during account creation. A caller can grant only upload scopes that its own key has.

There is no public signup route. Only the bootstrap owner can create accounts. The initial key returned for a new account includes upload and key-management scopes, but account creation also requires the bootstrap-owner claim; `keys:manage` alone does not grant that account-level permission.

## Endpoints

| Method | Route | Access | Purpose |
| --- | --- | --- | --- |
| `GET` | `/health` | Public | Liveness response; does not check database or storage dependencies |
| `GET` | `/v1/auth/whoami` | Any valid key | Return account ID, key ID, and scopes |
| `POST` | `/v1/accounts` | Bootstrap owner | Create an account and issue its initial API key |
| `POST` | `/v1/uploads` | `uploads:write` | Upload one multipart file in the `file` field |
| `POST` | `/v1/uploads/batch` | `uploads:write` | Upload up to five files in repeated `files` fields |
| `POST` | `/v1/uploads/direct` | `uploads:write` | Initialize a direct-to-storage upload and return a signed upload URL |
| `POST` | `/v1/uploads/{id}/complete` | `uploads:write` | Verify a direct upload and mark it ready |
| `GET` | `/v1/uploads?limit=25&offset=0` | `uploads:read` | List this account's uploads |
| `GET` | `/v1/uploads/{id}` | `uploads:read` | Retrieve one of this account's uploads |
| `DELETE` | `/v1/uploads/{id}` | `uploads:write` | Delete one of this account's uploads; returns `204 No Content` on success |
| `GET` | `/v1/api-keys` | `keys:manage` | List key metadata |
| `GET` | `/v1/api-keys/{id}` | `keys:manage` | Retrieve one key's metadata |
| `POST` | `/v1/api-keys` | `keys:manage` | Create a key with allowed upload scopes |
| `PATCH` | `/v1/api-keys/{id}` | `keys:manage` | Update a key's label and/or scopes |
| `DELETE` | `/v1/api-keys/{id}` | `keys:manage` | Revoke a key; returns `204 No Content` on success |

Upload and key-management queries are scoped to the authenticated account. A key ID belonging to another account is treated as not found.

### Create an account

Use the bootstrap owner's key and a unique `Idempotency-Key` value (a UUID is suitable):

```http
POST /v1/accounts
Authorization: Bearer upl_live_YOUR_BOOTSTRAP_OWNER_KEY
Idempotency-Key: 6b3724a1-7999-49a0-b316-e8c079f567b3
Content-Type: application/json

{"name":"Customer account"}
```

The `201 Created` response includes the account ID and its initial API key. Retrying the same request with the same idempotency key and body replays that response. Reusing the key with a different body returns `409 Conflict`. Use a new idempotency key for every new account. The original key is encrypted in PostgreSQL for replay; keep the configured encryption key stable.

### Create an API key

The caller needs `keys:manage`. New keys can receive only upload scopes, and only scopes the caller already has:

```json
{
  "label": "Read-only uploads key",
  "scopes": ["uploads:read"]
}
```

The full secret appears only in the successful creation response. List, detail, and update endpoints return metadata and the key prefix, not the secret.

## Upload behavior and limits

Uploads use `multipart/form-data`. The single-upload field is `file`; batch uploads use repeated `files` fields. Batch uploads accept at most five files, process them sequentially, and return a result for each file, including per-file failures.

FileBeam's current limits are:

| Limit | Maximum |
| --- | ---: |
| Non-video file | 10 MiB |
| Video file | 25 MiB |
| Single multipart request | 26 MiB |
| Batch multipart request | 126 MiB |

The multipart request caps include form boundaries and headers. The configured storage provider may impose additional limits. `POST /v1/uploads/direct` creates a signed upload request so the client sends file bytes directly to the selected provider. After uploading, the client calls `POST /v1/uploads/{id}/complete`; FileBeam verifies the stored object and marks it ready. The initialization body contains the filename and optional content type, not the file size. Backblaze uses a presigned `PUT`; Cloudinary uses a signed multipart `POST` with the form fields returned by initialization. Direct uploads are available when the selected provider is configured. The server records the actual byte count when it verifies the object; the direct upload does not currently apply the regular-upload per-file limits. Retrieving a pending upload does not complete it; `GET /v1/uploads/{id}` returns `409 Conflict` until completion succeeds.

Example single upload:

```powershell
curl.exe -X POST "http://localhost:5105/v1/uploads" `
  -H "Authorization: Bearer upl_live_YOUR_KEY" `
  -F "file=@C:\path\to\file.pdf"
```

## Responses

JSON endpoints use a shared envelope:

```json
{
  "success": true,
  "message": "File uploaded successfully.",
  "data": {},
  "errors": [],
  "meta": { "traceId": "..." }
}
```

Errors set `success` to `false` and include a summary in `message` plus any field-specific details in `errors`:

```json
{
  "success": false,
  "message": "Validation failed.",
  "data": null,
  "errors": [
    { "field": "scopes", "message": "One or more scopes are not supported." }
  ],
  "meta": { "traceId": "..." }
}
```

The successful key-revocation response is bodyless (`204 No Content`).

## Storage and database

`IFileStorage` defines the provider-facing upload, delete, download URL, direct-upload, and verification operations. `CloudinaryStorage` and `BackblazeStorage` implement the contract. Upload records store the provider name, provider object ID, storage key, URL, and file metadata, allowing records to continue using the correct provider when the active provider setting changes.

PostgreSQL stores accounts, API keys, upload metadata, and encrypted account-creation idempotency records. API-key rows contain a hash and prefix, not the plaintext secret. The idempotency record separately keeps an encrypted copy of the initial key so a retry can replay the original account-creation response. Uploaded file bytes live in the configured storage provider.

## Health endpoint

`GET /health` is public and returns HTTP 200 with `status: "healthy"` while the app is responding. It is a liveness check only; it does not verify PostgreSQL or the storage provider.

## Logging and rate limiting

Serilog writes structured logs to standard output and daily files under `logs/` (`filebeam-YYYYMMDD.log`), retaining 14 local files. Request summaries include method, path, status, elapsed time, and trace ID. Authorization headers and request bodies are not logged.

Controller API routes use a fixed-window rate limit of 60 requests per minute per authenticated account (falling back to client IP for unauthenticated requests). Requests over the limit receive `429 Too Many Requests`. The public health route is not covered by the controller rate-limit policy.

## Docker and deployment

Build and run locally:

```powershell
docker build -t filebeam .
docker run --rm -p 10000:10000 `
  -e ConnectionStrings__DefaultConnection="YOUR_CONNECTION_STRING" `
  -e Cloudinary__CloudName="YOUR_CLOUD_NAME" `
  -e Cloudinary__ApiKey="YOUR_CLOUDINARY_API_KEY" `
  -e Cloudinary__ApiSecret="YOUR_CLOUDINARY_API_SECRET" `
  -e AccountCreation__EncryptionKey="YOUR_BASE64_32_BYTE_KEY" `
  filebeam
```

The container listens on port `10000`. Do not bake secrets into the image.

For Render, create a Web Service from the repository, use the included Dockerfile, and set the environment variables above in the service settings. The app uses the port configured by the Dockerfile. Set `ASPNETCORE_ENVIRONMENT=Production` (or leave it unset outside local launch profiles). Render captures standard output, while local rolling log files on an ephemeral service filesystem do not persist through restarts or deploys.

Apply pending EF Core migrations as a deployment step before serving code that needs the changed schema. For a new database, the one-time bootstrap command applies migrations before creating the first account.
