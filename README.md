# SCM-4119: Equipment Rental / Rental Credits

| Item                  | Value                                                                 |
| --------------------- | --------------------------------------------------------------------- |
| Assignment number (N) | 4119                                                                  |
| Project               | Equipment: Rental / Rental credits                                    |
| Business rule         | credits = quantity x days; rental days must be 1 to 4                 |
| Initial capacity      | 4139 (resources `4119-R1` = 4139, `4119-R2` = 4144, `4119-R3` = 4149) |
| Kubernetes namespace  | `scm-4119`                                                            |
| Images                | `scm-4119-service-a:1.0.0`, `scm-4119-service-b:1.0.0`                |

Config is saved in `assignment-config.json`.

## Architecture

- **Service A** (port 5001): owns rental transactions. Exposes REST, SOAP 1.1 and WebSocket. Calls Service B over gRPC for every availability read or change.
- **Service B** (port 5002, h2c): owns capacity. Exposes gRPC only (`ServiceA/Protos/capacity.proto`, same contract in `ServiceB/Protos`).
- In-memory storage, one replica per service. `POST /api/reset` (admin) restores the initial data.

| Interface         | Endpoint                                                                                                           |
| ----------------- | ------------------------------------------------------------------------------------------------------------------ |
| REST              | `POST /api/rentals`, `GET/PUT/DELETE /api/rentals/{id}`, `GET /api/resources/{id}/availability`, `POST /api/reset` |
| OpenAPI / Swagger | `/openapi/v1.json`, `/swagger`                                                                                     |
| SOAP              | `POST /soap` (operation `GetAvailability`), WSDL at `GET /soap`                                                    |
| WebSocket         | `/ws` (send `{"action":"subscribe","resourceId":"4119-R1"}`)                                                       |

Business rule enforced on create and update: `days` in 1..4, `quantity` >= 1, customer name required. Failed operations leave capacity unchanged; B unavailable returns 503; deleting an already cancelled rental returns 409 (no duplicate release).

## Versions

.NET SDK 10.0.405, Docker 29.10.2, kubectl v1.36.1 (Kubernetes v1.36.1 on Docker Desktop), Git 2.50.1, Python 3 (token script), macOS.

NuGet packages (see `*.csproj`): Google.Protobuf 3.37.1, Grpc.Net.ClientFactory 2.85.0, Grpc.Tools 2.86.0, Microsoft.AspNetCore.Authentication.JwtBearer 10.\*, Microsoft.AspNetCore.OpenApi 10.0.16, Grpc.AspNetCore 2.64.0. Base images: `mcr.microsoft.com/dotnet/sdk:10.0` and `aspnet:10.0`.

## Secrets and tokens

The JWT signing secret is never committed. Create `~/.scm-secret` (outside the repo):

export JWT_SECRET="<long random string>"

Then `source ~/.scm-secret`. Tokens (dummy accounts, issuer/audience/expiry validated):

python3 tools/make_token.py admin # admin role
python3 tools/make_token.py user # non-admin role
python3 tools/make_token.py admin -5 # expired token

PUT, DELETE and reset require the admin role. SOAP and gRPC are internal: Kubernetes Services are ClusterIP only; use `kubectl port-forward` for testing. HTTP, ws and h2c are used only in this isolated local environment.

## Run locally

source ~/.scm-secret
dotnet build SCM.slnx -c Release
GRPC_PORT=5002 dotnet run --project ServiceB -c Release --no-build --no-launch-profile &
HTTP_PORT=5001 CAPACITY_GRPC_URL=http://localhost:5002 dotnet run --project ServiceA -c Release --no-build --no-launch-profile &

## Docker

source ~/.scm-secret
docker build -f ServiceB/Dockerfile -t scm-4119-service-b:1.0.0 .
docker build -f ServiceA/Dockerfile -t scm-4119-service-a:1.0.0 .
docker network create scm-net
docker run -d --name service-b --network scm-net scm-4119-service-b:1.0.0
docker run -d --name service-a --network scm-net -p 5001:5001
-e CAPACITY_GRPC_URL=http://service-b:5002 -e JWT_SECRET="$JWT_SECRET" scm-4119-service-a:1.0.0

## Kubernetes and pipeline

Requires a local cluster (Docker Desktop Kubernetes, context `docker-desktop`).

./tools/pipeline.sh # build, test, build images, load images, deploy; stops on first failure; log in logs/
kubectl -n scm-4119 get pods
kubectl -n scm-4119 port-forward svc/service-a 5001:5001

The Secret `scm-secrets` is created at deploy time from `JWT_SECRET`. Service A reaches B at `http://service-b:5002`. Pod replacement demo: `kubectl -n scm-4119 delete pod -l app=service-a`.

## Testing

BASE=http://localhost:5001 tools/run_tests.sh # 32 checks on containers (gRPC failure included)
./tools/collect_evidence.sh # contracts, JWT, SOAP and WebSocket evidence
TOKEN=$(python3 tools/make_token.py user) dotnet WsClient/bin/Release/net10.0/WsClient.dll 4119-R1 # WebSocket console client

`tools/run_tests.sh` covers REST CRUD, rule boundaries, insufficient capacity (409, state unchanged), gRPC failure (503), SOAP response and Fault, JWT rejection (401), role restriction (403).

## Evidence in this repository

| Task            | File                                                                                                                           |
| --------------- | ------------------------------------------------------------------------------------------------------------------------------ |
| Contracts       | `docs/openapi.json`, `docs/RentalService.wsdl`, `docs/capacity.proto`                                                          |
| 6a Docker tests | `logs/docker-tests.log`                                                                                                        |
| 6b Kubernetes   | `logs/k8s-before.log`, `logs/k8s-after.log` (pod replacement), `logs/k8s-tests.log`, `logs/k8s-grpc-failure.log`               |
| 6c Pipeline     | `logs/pipeline-*.log` (includes one run that stopped at the deploy step before the cluster was enabled, then a successful run) |
| JWT and roles   | `evidence/jwt-and-roles.log`                                                                                                   |
| SOAP            | `evidence/soap.log`                                                                                                            |
| WebSocket       | `evidence/websocket-valid-subscription.log`, `evidence/websocket-validation-error.log`                                         |
| REST            | `evidence/rest-create-response.json`, `evidence/rest-update-response.json`                                                     |

## Sources of external code and tools

- ASP.NET Core, gRPC for .NET, Protobuf, JwtBearer (NuGet packages above).
- Swagger UI (`swagger-ui-dist@5`, loaded from the unpkg CDN by the `/swagger` page).
- AI assistance: Claude .

## Known issue

The build prints warning NU1903 for transitive package `Microsoft.Bcl.Cryptography 10.0.2` (known vulnerability advisory). It does not affect the local demo.
