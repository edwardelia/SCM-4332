# SCM-4332 Individual Demonstration

## 1. Assignment and services

My project is Events Booking, assignment 4332. Resources 4332-R1, R2, and R3 start with capacities 4352, 4357, and 4362. A booking can reserve at most three seats. Show `assignment-config.json` and explain that Service A owns bookings while Service B owns the capacity ledger.

Show `Proto/capacity.proto`, `ServiceA/Services/BookingManager.cs`, and `Shared/CapacityManager.cs`. Service A calls Service B over gRPC before changing its booking record.

## 2. REST, SOAP, and WebSockets

Set `JWT_SIGNING_KEY` as shown in README.md, start Service B and Service A in separate terminals, and open Swagger at `http://localhost:5101/swagger`.

Generate a demo user and admin token:

```powershell
$userToken = & .\Scripts\New-Token.ps1 -Role user -Subject demo-user
$adminToken = & .\Scripts\New-Token.ps1 -Role admin -Subject demo-admin
```

In Swagger, use **Authorize** with `Bearer <token>`. Demonstrate POST and GET with the user token, then show that user PUT and DELETE return 403 while the same operations with the admin token return 200 and 204. A missing or invalid token returns 401. Run `Scripts/Test-Security.ps1` to exercise missing, garbage, expired, wrong issuer/audience, and bad-signature tokens on REST and the WebSocket handshake; its output is in `Evidence/security-tests.log`.

Show that four seats are rejected and a fresh R1 booking for two seats leaves 4350. SOAP `GetAvailability` reflects the REST booking and an unknown resource returns a SOAP Fault; SOAP itself has no token. Show the WebSocket client subscribing with `WS_TOKEN` or a token argument, then create, update, and cancel a booking. The created, updated, and cancelled events arrive on the same open connection with `transactionId`, `resourceId`, `eventType`, and `remainingCapacity`.

Demonstrate the admin-only `POST /admin/reset`: it restores Service B capacity, clears Service A bookings, sends reset availability to current subscribers, and keeps their sockets open.

## Professor demonstration

From a PowerShell terminal at the repository root, run:

```powershell
.\Scripts\Start-Demo.ps1
```

The script starts Service B, waits for port 5102, then starts Service A with the same JWT environment. If no environment key is present, it creates a random 48-character key for this PowerShell session only; no key file is written. Keep the terminal open. Open `http://localhost:5101/swagger`, click **Authorize**, and paste the printed admin token without adding `Bearer `.

In Swagger:

1. POST `/transactions` with `{"resourceId":"4332-R1","seats":2}` and copy the returned `id`.
2. GET `/transactions/{id}` using that id.
3. PUT `/transactions/{id}` with `{"resourceId":"4332-R1","seats":3}`.
4. DELETE `/transactions/{id}`.
5. To show 401, click **Authorize > Logout** and repeat POST.
6. Authorize with the printed user token and PUT a transaction to show 403.

For a terminal demonstration of all expected status codes, run `Scripts/Demo-Lifecycle.ps1` in the same PowerShell session. It checks no-token POST 401, admin POST 201, GET 200, PUT to 3 seats 200, PUT to 4 seats 400, user PUT/DELETE 403, admin DELETE 204, and GET after deletion 404.

## 3. Tests and deployment evidence

Run `dotnet test SCM-4332.sln -c Release`. The complete output is `Evidence/tests.log`; focused capacity and gRPC failure runs are `Evidence/capacity-tests.log` and `Evidence/grpc-failure-tests.log`.

Show `Evidence/docker-containers.log` and `Evidence/docker-rest-integration.log` for the versioned Docker images and protected REST lifecycle. Show `Evidence/local-pipeline.log`, `Evidence/kubernetes-restart.log`, and `Evidence/kubernetes-pods.log` for Secret creation, port-forward smoke test, rolling replacement, and pod status. Kubernetes Services are ClusterIP; SOAP and gRPC can be tested using the port-forward commands in README.md.

**Jenkins handoff:** Run the `SCM-4332` Jenkins job with `DEPLOY_LOCAL=true` and the configured `scm-4332-jwt-key` string credential. Save the full successful console output to `Evidence/jenkins-success.log`, overwriting the existing skipped-deployment log.

## 4. Practice a small security change

Practice changing the expected API audience to `scm-4332-practice-api`: update the Service A fallback audience in `ServiceA/Program.cs`, the test-host audience in `Tests/ServiceAFactory.cs`, and the default audience used by its token helper. Run the focused security integration tests:

```powershell
dotnet test Tests/Tests.csproj -c Release --filter FullyQualifiedName~ServiceAIntegrationTests
```

The tests prove matching-audience tokens still work and wrong-audience tokens remain unauthorized. Restore the original `scm-4332-api` values afterward unless the requested change is part of the submission.

## Possible questions

**Why use two services?** Service A owns booking records; Service B owns capacity, so capacity mutations have one authority.

**Why gRPC?** The protobuf contract generates typed client/server messages and methods for the internal service boundary.

**What happens when a reservation fails?** Service A only records the booking after Service B confirms the reservation.

**Why prevent duplicate cancellation?** Releasing the same booking twice would incorrectly increase available capacity.

**Why keep the WebSocket open?** Subscribers receive booking events as changes happen without reconnecting.

**What does a rolling restart show?** Kubernetes replaces the pods; because the application state is in memory, a restart can reset state.

