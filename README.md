# FileBeam

FileBeam is a standalone ASP.NET Core API for authenticated file uploads. It stores uploaded files in Cloudinary, records file metadata and ownership in PostgreSQL, and returns a URL for accessing each stored asset.

## Features

- API key authentication using `Bearer upl_live_...` keys
- Per-key scopes for upload read/write and API key management
- Cloudinary-backed uploads and PostgreSQL upload history
- API key creation, listing, updating, and revocation
- Per-account upload listing and detail lookup
- Consistent JSON response envelope
- Rate limiting, structured request logs, and daily rolling log files
- OpenAPI document and Swagger UI in Development

## Project structure

- `Contracts/` contains HTTP request and response DTOs, grouped by feature.
- `Controllers/` defines routes and coordinates request handling.
- `Data/` contains the EF Core database context.
- `Migrations/` contains PostgreSQL schema changes.
- `Models/` contains persisted entities.
- `Responses/` contains the shared API response envelope.
- `Security/` contains API-key authentication.
- `Services/` contains file-storage, API-key, and encryption services. `IFileStorage` isolates provider-specific upload handling; Cloudinary is the current adapter.
- `Validation/` contains request validators and the MVC filter that runs them before controller actions.
- `Setup/` contains the one-time bootstrap command.

## Requirements

- .NET 10 SDK
- PostgreSQL for local development, or a PostgreSQL connection string such as Neon
- Cloudinary product environment credentials

## Configuration

Do not commit credentials. For local development, use .NET User Secrets from the project directory:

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

The same values can be provided as environment variables. Render uses double underscores for nested .NET configuration keys:

| Setting | Environment variable |
| --- | --- |
| PostgreSQL connection | `ConnectionStrings__DefaultConnection` |
| Cloudinary cloud name | `Cloudinary__CloudName` |
| Cloudinary API key | `Cloudinary__ApiKey` |
| Cloudinary API secret | `Cloudinary__ApiSecret` |
| Account-creation idempotency encryption key | `AccountCreation__EncryptionKey` |

Keep Cloudinary credentials and database passwords in User Secrets locally and Render Environment settings in production, not in source control.

## Run locally

```powershell
dotnet restore
dotnet run
```

The HTTP launch profile listens at `http://localhost:5105`. To run with the HTTPS profile, use:

```powershell
dotnet run --launch-profile https
```

### Swagger and OpenAPI

When the environment is `Development`, Swagger UI is available at:

```text
http://localhost:5105/swagger
```

The OpenAPI JSON document is at `/openapi/v1.json`. Swagger UI is disabled in Production by default.

## Initialize the database and first account

The bootstrap command applies EF Core migrations, prompts for an initial account name, and creates the initial API key with `uploads:read`, `uploads:write`, and `keys:manage` scopes. Run it once against the configured database:

```powershell
dotnet run -- --bootstrap
```

Save the displayed API key securely. Its secret is only displayed at creation and cannot be recovered later. Bootstrap refuses to create another account if one already exists.

## Authentication and scopes

Send API keys in the Authorization header:

```http
Authorization: Bearer upl_live_YOUR_KEY
```

| Scope | Allows |
| --- | --- |
| `uploads:write` | Upload files |
| `uploads:read` | List and retrieve the account's uploads |
| `keys:manage` | Create, list, update, and revoke API keys |

Keys can grant only scopes permitted by the API's key-management rules. A key's secret is returned once when created; other key endpoints expose metadata, not the full secret.

There is no public signup route. The account created by the one-time bootstrap command is marked as the bootstrap owner and is the only account allowed to create accounts. Its keys inherit that account-level permission; `keys:manage` alone does not grant account-creation rights. Creating an account also creates an initial API key with upload read/write and key-management scopes. The secret appears only in the create-account response, so deliver it securely to the new account owner.

## Endpoints

| Method | Route | Required scope | Purpose |
| --- | --- | --- | --- |
| `GET` | `/v1/auth/whoami` | Any valid key | Show the authenticated account, key ID, and scopes |
| `POST` | `/v1/accounts` | Bootstrap owner account | Create an account and issue its initial API key |
| `POST` | `/v1/uploads` | `uploads:write` | Upload one multipart file using field name `file` |
| `POST` | `/v1/uploads/batch` | `uploads:write` | Upload up to five multipart files using repeated `files` fields |
| `GET` | `/v1/uploads?limit=25&offset=0` | `uploads:read` | List this account's uploads |
| `GET` | `/v1/uploads/{id}` | `uploads:read` | Retrieve one of this account's uploads |
| `GET` | `/v1/api-keys` | `keys:manage` | List key metadata |
| `GET` | `/v1/api-keys/{id}` | `keys:manage` | Retrieve one key's metadata |
| `POST` | `/v1/api-keys` | `keys:manage` | Create an API key |
| `PATCH` | `/v1/api-keys/{id}` | `keys:manage` | Update a key label and/or scopes |
| `DELETE` | `/v1/api-keys/{id}` | `keys:manage` | Revoke a key; success returns `204 No Content` |

Create an account with the bootstrap owner's API key and a unique `Idempotency-Key` (a UUID is suitable):

```http
POST /v1/accounts
Authorization: Bearer upl_live_YOUR_BOOTSTRAP_OWNER_KEY
Idempotency-Key: 6b3724a1-7999-49a0-b316-e8c079f567b3
Content-Type: application/json

{"name":"Customer account"}
```

The `201 Created` response contains the account ID and its initial API key. Repeating the same request with the same key and same body replays that response; reusing the key with a different body returns `409 Conflict`. Use a new idempotency key for each new account. The encrypted replay record is retained in PostgreSQL, so configure a stable 32-byte base64 encryption key in User Secrets and Render. Keep that value safe and unchanged across restarts and deployments; losing or rotating it prevents replaying the original API key. Run the `AddBootstrapOwner` EF migration before using this endpoint on an existing database. It marks the earliest existing account as the bootstrap owner.

Single upload requests use `multipart/form-data` with one file field named `file`. Batch upload requests use repeated file fields named `files` (up to five files), process files sequentially, and return per-file success/failure results. Each non-video file has a 10 MiB limit, each video has a 25 MiB FileBeam limit, and the batch request has a 126 MiB total request limit. The upload endpoints validate actual multipart file sizes before forwarding files to Cloudinary. For example:

```powershell
curl.exe -X POST "http://localhost:5105/v1/uploads" `
  -H "Authorization: Bearer upl_live_YOUR_KEY" `
  -F "file=@C:\path\to\file.pdf"
```

### Response envelope

JSON responses use this shape:

```json
{
  "success": true,
  "message": "File uploaded successfully.",
  "data": {},
  "errors": [],
  "meta": null
}
```

Errors set `success` to `false`, put a human-readable summary in `message`, and include structured field details in `errors`:

```json
{
  "field": "name",
  "message": "Name must contain between 1 and 200 characters."
}
```

`field` is `null` for errors that do not belong to a particular input field. `meta` may contain pagination information and a trace ID. The successful API key delete response is intentionally bodyless (`204`).

## Upload size limits

FileBeam allows non-video files up to 10 MiB and video files up to 25 MiB. A complete single multipart request is limited to 26 MiB, including boundaries and headers. A batch request is limited to 126 MiB. Cloudinary account limits also apply; the Cloudinary Free plan currently lists 10 MB maximum image/raw assets and 100 MB maximum video assets. These are separate Cloudinary plan limits. Chunking does not bypass them.

Uploads use the server-mediated endpoint: the client sends file bytes to FileBeam, which uploads them to Cloudinary and records metadata in PostgreSQL. Batch requests process up to five files sequentially and report results per file.
## Logging

FileBeam uses Serilog to write structured logs to both standard output and daily files under `logs/` (`filebeam-YYYYMMDD.log`). The local file sink retains 14 files. Request logs include method, path, status, elapsed time, and trace ID; credentials, headers, and request bodies should not be logged.

### Render logs

No additional Render logging SDK is needed: Render captures the service's standard output and standard error. The Serilog console sink is already configured, so logs appear in the service's **Logs** view in the Render Dashboard. Render's current log retention is 7 days for Hobby, 14 days for Pro, and 30 days for Scale/Enterprise workspaces. For longer retention or alerting, configure a log stream in Render's service settings to a supported external logging provider.

The daily files written under `logs/` are useful locally, but Render's filesystem is ephemeral by default, so those files do not survive a redeploy or restart. Free Render web services cannot attach a persistent disk. A paid service can use a disk mounted at a path such as `/var/data`; to persist files there, make the log path configurable and point it at that mount. For most production setups, Render's built-in logs or an external log stream are preferable to keeping application logs on the service disk.

## Deploy on Render

1. Push this repository to GitHub and create a Render Web Service from the repository.
2. Use the included Dockerfile as the service's runtime configuration.
3. Set the environment variables listed above in the service's Environment settings.
4. Set the Render service region near the Neon database region to reduce database latency.
5. Ensure `ASPNETCORE_ENVIRONMENT` is `Production` (or leave it unset, since Production is the default outside local launch profiles).
6. Deploy. Render routes traffic to the port configured by the Dockerfile (`10000`).
7. Run the bootstrap command once against the production database, using the same environment variables. Use a one-off job/shell or a controlled local command configured with production secrets; do not put the API key in deployment logs or source control.
8. Verify `/v1/auth/whoami` with an HTTPS URL and the full API key, including its `upl_live_` prefix.

Apply future EF Core migrations as a deliberate deployment step before serving code that depends on the new schema. Do not run the bootstrap command again after the first account is created.

## Docker

Build and run the container locally:

```powershell
docker build -t filebeam .
docker run --rm -p 10000:10000 `
  -e ConnectionStrings__DefaultConnection="YOUR_CONNECTION_STRING" `
  -e Cloudinary__CloudName="YOUR_CLOUD_NAME" `
  -e Cloudinary__ApiKey="YOUR_CLOUDINARY_API_KEY" `
  -e Cloudinary__ApiSecret="YOUR_CLOUDINARY_API_SECRET" `
  filebeam
```

The container listens on port `10000`. Do not bake secrets into the image.
