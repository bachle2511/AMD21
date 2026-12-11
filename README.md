# PollPulse + Backend Phase 9 — Local Docker Edition

This repository keeps the **PollPulse React/Vite frontend** and uses **PollSurvey.Api (Backend Phase 9, .NET 10, EF Core, SQL Server)** as the backend. The React pages are retained. The API compatibility adapter is implemented in `backend/PollSurvey.Api/Controllers/FrontendPollsController.cs`.

## 1. Architecture

```text
Browser
  |
  | http://localhost:62520
  v
Nginx (PollPulse React static build)
  |-- /api/*  ----------------------> ASP.NET Core 10 API
  |-- /hubs/* (WebSocket) ----------> SignalR Hub
                                      |
                                      v
                                SQL Server 2022
```

Docker Compose runs all three services locally. Nginx preserves the browser's `Host` header so the backend can enforce the local-origin transport policy.

## 2. Requirements

For the recommended Docker workflow:

- Docker Desktop with Docker Compose v2.
- Windows 10/11 with WSL2 enabled, macOS, or Linux.
- At least 6 GB RAM available to Docker (SQL Server needs memory).
- Internet access for the first image build.

For running services separately during development:

- .NET SDK 10.0.
- Node.js 22 or newer and npm.
- SQL Server 2022 (the Compose `db` service can be reused).

## 3. First-time setup (PowerShell)

Open PowerShell in the repository root (the folder containing `docker-compose.yml`).

```powershell
Copy-Item .env.example .env
```

Open `.env` and set a strong local SQL Server password. It must contain uppercase and lowercase letters, a number, and a symbol. Example:

```dotenv
SQLSERVER_SA_PASSWORD=PollPulse_Local_2026!
```

Do not commit `.env` to Git.

## 4. Start the complete application

```powershell
docker compose up --build -d
```

Check the services:

```powershell
docker compose ps
```

Follow backend startup and migration logs:

```powershell
docker compose logs -f api
```

The API waits for the SQL Server health check, then applies the existing EF Core migrations because `Database__ApplyMigrationsOnStartup=true` is set for the local Compose environment.

Open:

| Service | URL |
|---|---|
| PollPulse web app | http://localhost:62520 |
| Backend API (direct local port) | http://localhost:5000 |
| OpenAPI document | http://localhost:5000/openapi/v1.json |
| Readiness health check | http://localhost:5000/health/ready |
| SignalR hub (used by the frontend) | http://localhost:62520/hubs/poll |
| SQL Server | `localhost,1433` |

The backend currently publishes an OpenAPI JSON document, not a Swagger UI page.

## 5. Test a poll and live updates

1. Open `http://localhost:62520` in Browser A.
2. Create a Multiple Choice poll and copy its share link.
3. Open the share link in Browser B (an incognito/private window is useful because it has a separate voter token).
4. Submit a vote in Browser B.
5. Keep the Results page open in Browser A. The live result should update through SignalR without a manual refresh. The connection indicator should show **SignalR Live Connected**.
6. Submit a second vote from another browser profile and confirm the total and option counts update again.
7. Try voting again with the same voter token. The backend should reject the duplicate with HTTP `409`.

For OpenText:

1. Create an OpenText poll in Browser A.
2. Submit a response from Browser B.
3. The creator browser can read `textResponses`; a non-creator browser receives an empty list.
4. The creator secret is checked against the Phase 9 `OwnerHash` before private answers are returned.

## 6. API contract used by the unchanged frontend

The compatibility controller is mounted at `/api/polls`:

- `POST /api/polls`
- `GET /api/polls/{code}`
- `POST /api/polls/{code}/vote`
- `GET /api/polls/{code}/results`
- `POST /api/polls/{code}/close`
- `GET /api/polls/{code}/analytics`

The create payload accepts `MultipleChoice`, `YesNo`, `Rating`, and `OpenText`, plus `expiresInMinutes`. It returns `code`, `creatorSecret`, `sharePath`, and `question`.

The vote payload accepts `optionIndex`, `textResponse`, and `voterToken`. For option polls, `optionIndex` is zero-based. For OpenText, `optionIndex` is `null` and `textResponse` contains the answer.

The close payload is `{ "creatorSecret": "..." }`. API errors use `{ "error": "..." }`.

The results DTO contains the fields consumed by PollPulse: `optionResults`, `isExpired`, `textResponses`, `analytics.timeline`, `analytics.peakVotingMinute`, and `analytics.topOptionTrend`.

Creator-only data is returned only after the creator credential cookie is validated against the poll's stored owner hash. A code-specific HttpOnly cookie is used for REST reads and is checked again by `JoinPoll`; creator-only analytics and OpenText payloads are broadcast only to the authenticated creator SignalR group. OpenText responses and analytics are not returned to anonymous visitors.

### Q&A status

The existing React Q&A UI is retained but hidden by the API response (`allowQa: false`). Phase 9 does not currently have the Q&A persistence model, voter anti-upvote constraint, or pin authorization flow. Q&A is deliberately not simulated or stored in memory; agree on those rules before adding migrations.

## 7. Stop, restart, and reset

Stop containers but keep database data:

```powershell
docker compose down
```

Start again:

```powershell
docker compose up -d
```

Rebuild after source changes:

```powershell
docker compose up --build -d
```

Delete containers **and permanently delete the local SQL Server data volume**:

```powershell
docker compose down -v
```

## 8. Run frontend/backend separately (developer mode)

Start only SQL Server:

```powershell
docker compose up -d db
```

Set the backend connection string and local settings in PowerShell:

```powershell
$env:ConnectionStrings__PollSurvey = "Server=localhost,1433;Database=PollSurvey;User Id=sa;Password=PollPulse_Local_2026!;Encrypt=True;TrustServerCertificate=True"
$env:Database__ApplyMigrationsOnStartup = "true"
$env:PublicUrls__FrontendBaseUrl = "http://localhost:62520"
$env:FrontendCompatibility__AllowedOrigins__0 = "http://localhost:62520"
$env:ASPNETCORE_ENVIRONMENT = "Development"
```

Run the API in terminal 1:

```powershell
dotnet run --project .\backend\PollSurvey.Api --launch-profile frontend-compat
```

Run the frontend in terminal 2:

```powershell
cd .\frontend
npm install
npm run dev
```

Vite listens on `http://localhost:62520` and proxies `/api` and `/hubs` to `http://localhost:5000`.

## 9. Tests and CI

Run frontend lint and production build:

```powershell
cd frontend
npm install
npm run lint
npm run build
cd ..
```

Run .NET unit and SQL Server integration tests (requires SQL Server 2022 and a test connection string):

```powershell
$env:POLLSURVEY_TEST_CONNECTION_STRING = "Server=localhost,1433;Database=master;User Id=sa;Password=PollPulse_Local_2026!;Encrypt=True;TrustServerCertificate=True"
dotnet test .\backend\PollSurveyBuilder.slnx --configuration Release
```

The integration test fixture creates isolated test databases and applies the existing migrations. Use a SQL Server login permitted to create databases. The test fixture does not use the application database name.

GitHub Actions (`.github/workflows/ci-cd.yml`) runs:

- Frontend ESLint and Vite production build.
- .NET 10 restore/build.
- Unit and SQL Server integration tests against a SQL Server service container.
- On push to `main`, builds and pushes `pollpulse-api` and `pollpulse-frontend` images to GHCR using `GITHUB_TOKEN`.

The workflow uses two Render Deploy Hooks to deploy the images published for the commit on `main`. Store the API and frontend hooks as `RENDER_API_DEPLOY_HOOK` and `RENDER_FRONTEND_DEPLOY_HOOK` in GitHub Actions Secrets.

### Render service configuration

Create an image-backed Private Service for the API and an image-backed Web Service for the frontend in the same workspace and region. The API uses the AWS RDS connection string supplied by `ConnectionStrings__PollSurvey` with encrypted connections and certificate validation. Set `ASPNETCORE_ENVIRONMENT=Production` and apply database migrations before releasing the API.

Issue a server certificate with the API's Render internal hostname in its DNS SAN. Add its certificate and private key as Render Secret Files for the API. Add the issuing CA certificate as a Secret File for the frontend. Store private keys outside the repository.

| Service | Environment variable | Value |
| --- | --- | --- |
| API | `ASPNETCORE_URLS` | `https://0.0.0.0:10000` |
| API | `Kestrel__Certificates__Default__Path` | `/etc/secrets/pollpulse-api.crt` |
| API | `Kestrel__Certificates__Default__KeyPath` | `/etc/secrets/pollpulse-api.key` |
| API | `PublicUrls__FrontendBaseUrl` | Public HTTPS URL of the frontend |
| Frontend | `PORT` | `80` |
| Frontend | `POLLPULSE_API_UPSTREAM` | `https://<api-internal-hostname>:10000` |
| Frontend | `POLLPULSE_API_CA` | `/etc/secrets/pollpulse-internal-ca.crt` |

The frontend container renders its Nginx configuration at startup. Local Compose uses `http://api:8080` by default. Render uses the HTTPS upstream and validates the API certificate. Nginx preserves the public origin for browser requests and forwards WebSocket upgrades for SignalR.

After deployment, create a poll on the public frontend. Vote from a second browser and verify the results update without reloading.

## 10. Existing backend routes

The original Phase 9 routes under `/polls` remain registered. The original hub route `/hubs/polls` is retained as an alias; PollPulse uses `/hubs/poll`.

The SQL Server schema and migration history are owned by Backend Phase 9. The compatibility layer maps request/response shapes and delegates voting, expiry, creator credential validation, and analytics to the existing backend services.
