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
```

The same values can be provided as environment variables. Render uses double underscores for nested .NET configuration keys:

| Setting | Environment variable |
| --- | --- |
| PostgreSQL connection | `ConnectionStrings__DefaultConnection` |
| Cloudinary cloud name | `Cloudinary__CloudName` |
| Cloudinary API key | `Cloudinary__ApiKey` |
| Cloudinary API secret | `Cloudinary__ApiSecret` |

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

## Endpoints

| Method | Route | Required scope | Purpose |
| --- | --- | --- | --- |
| `GET` | `/v1/auth/whoami` | Any valid key | Show the authenticated account, key ID, and scopes |
| `POST` | `/v1/uploads` | `uploads:write` | Upload one multipart file using field name `file` |
| `GET` | `/v1/uploads?limit=25&offset=0` | `uploads:read` | List this account's uploads |
| `GET` | `/v1/uploads/{id}` | `uploads:read` | Retrieve one of this account's uploads |
| `GET` | `/v1/api-keys` | `keys:manage` | List key metadata |
| `POST` | `/v1/api-keys` | `keys:manage` | Create an API key |
| `PATCH` | `/v1/api-keys/{id}` | `keys:manage` | Update a key label and/or scopes |
| `DELETE` | `/v1/api-keys/{id}` | `keys:manage` | Revoke a key; success returns `204 No Content` |

Upload requests use `multipart/form-data` with a single file field named `file`. For example:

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

Errors set `success` to `false`, put a human-readable summary in `message`, and include details in `errors`. `meta` may contain pagination information and a trace ID. The successful API key delete response is intentionally bodyless (`204`).

## Upload size limits

FileBeam currently allows a file up to 25 MiB and a complete multipart request up to 26 MiB. The larger request cap leaves room for multipart boundaries and headers. These are application settings in `UploadsController` and `Program.cs`, not a Render plan limit. Raising them requires changing both file/request checks and considering memory, temporary disk, request duration, and Cloudinary's account limits.

Cloudinary's current Free plan allows up to 10 MB for image and raw assets and 100 MB for video assets. The actual Cloudinary limit depends on its resource type and your product environment plan. Cloudinary requires chunked API uploads above 100 MB, and chunking does not override your account limit.

For larger files, a future signed direct-to-Cloudinary flow can avoid sending file bytes through Render. The API would authorize the caller and issue a short-lived signature; the client would upload directly to Cloudinary, then notify FileBeam so it can record ownership and metadata. Keep the API secret on the server; never expose it to the client.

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
