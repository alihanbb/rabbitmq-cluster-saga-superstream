<div align="center">

# Shop · Reliable Order Tracking with RabbitMQ

**A .NET 10 microservices sample built on a 3-node RabbitMQ cluster, super streams and MassTransit sagas**

![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-4.4-FF6600?logo=rabbitmq&logoColor=white)
![MassTransit](https://img.shields.io/badge/MassTransit-8.5-1F6FEB)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![Kubernetes](https://img.shields.io/badge/Kubernetes-kind-326CE5?logo=kubernetes&logoColor=white)
![NGINX](https://img.shields.io/badge/NGINX_Gateway_Fabric-2.9-009639?logo=nginx&logoColor=white)
![Docker](https://img.shields.io/badge/Docker_Hub-images-2496ED?logo=docker&logoColor=white)

</div>

This project shows, end to end, how microservices can use a RabbitMQ cluster **without losing messages and without processing the same message twice**. The business logic is intentionally simple; the focus is on the messaging infrastructure, fault tolerance and running everything on Kubernetes.

![Architecture](docs/kubernetes-architecture.svg)

> A request enters through a NodePort into the NGINX Gateway, then reaches the `order` Service and its 2 Order pods.
> Order sends commands to the **exchange → quorum queue** pair owned by each service (green). Each service processes them with the pods behind its own Service and writes to its own database (blue, dashed).
> Events published by the services flow back to the `order-saga` queue through `Shop.Contracts:<Event>` (red), and the same events flow through `IOrderEvent` into a 3-partition super stream and on to Tracking (purple). The orange arrow is the Quartz scheduler.
> Teal dashed arrows carry telemetry (OTLP) from all services to the Aspire Dashboard. The service databases in PostgreSQL are created by the `db-init` Job.

## Table of contents

- [Highlights](#highlights)
- [Tech stack](#tech-stack)
- [Services](#services)
- [Messaging architecture](#messaging-architecture)
- [Order flow and business rules](#order-flow-and-business-rules)
- [Reliability and fault tolerance](#reliability-and-fault-tolerance)
- [Project structure](#project-structure)
- [Getting started (development, kind)](#getting-started-development-kind)
- [Production](#production)
- [Test scenarios](#test-scenarios)

## Highlights

- **Saga orchestration:** A MassTransit state machine in the Order service drives each order step by step: stock → payment → invoice + shipping. On failure or timeout it triggers the compensating steps itself (stock release, payment refund).
- **Transactional outbox / inbox:** Messages are written in the same transaction as the database changes. Publishes are never lost, and redelivered messages are not processed twice.
- **Quorum queues:** Every queue is replicated to 3 nodes with Raft. Losing a RabbitMQ node causes no data loss.
- **Super stream:** All order events are written to the 3-partition `order-events` super stream. Events of the same order always land in the same partition, so their order is preserved. The Tracking service uses this history as a replayable log.
- **Clustered scheduler:** Quartz.NET runs in cluster mode on PostgreSQL. Even if one Order pod goes down, each timeout fires exactly once.
- **Kubernetes-ready:** Kustomize base + dev/prod overlays, a Deployment + Service per service, startup/readiness/liveness probes, PodDisruptionBudgets, replicas spread across nodes, non-root containers, and a single entry point via NGINX Gateway Fabric.
- **End-to-end observability:** Services emit traces, metrics and logs with OpenTelemetry. In dev, everything shows up in the Aspire Dashboard, and an order's journey across services can be followed as a single trace.

## Tech stack

| Layer | Technology | Purpose |
|---|---|---|
| Application | **.NET 10**, ASP.NET Core, C# | Services, HTTP API, health endpoints |
| Messaging | **MassTransit 8.5** | Saga state machine, EF outbox/inbox, message scheduler, topology |
| Message broker | **RabbitMQ 4.4** (3 nodes) | Quorum queues, fanout/direct exchanges, super stream |
| Stream client | **RabbitMQ.Stream.Client 1.13** | Super stream readers (single active consumer) |
| Data access | **EF Core 10** + Npgsql | Saga state, outbox/inbox, service data |
| Database | **PostgreSQL 17** | A separate database per service; the `db-init` Job creates them |
| Scheduler | **Quartz.NET 3** | Payment and fulfillment timeouts (cluster mode) |
| Observability | **OpenTelemetry**, **Aspire Dashboard 13.6** | Traces/metrics/logs (OTLP) from ASP.NET Core, MassTransit and the stream readers; viewed in the Aspire Dashboard in dev |
| Containers | **Docker** (multi-stage), **Docker Hub** | Build with `sdk:10.0`, run on `aspnet:10.0`, `USER $APP_UID` |
| Orchestration | **Kubernetes**, **kind**, **Kustomize** | Development cluster, base + overlay manifests |
| Operators | **RabbitMQ Cluster Operator**, **cert-manager** | Installing and managing the RabbitMQ cluster |
| Ingress | **Gateway API 1.7**, **NGINX Gateway Fabric 2.9** | External traffic via `Gateway` + `HTTPRoute` |
| Testing | `.http` files | Scenarios for VS Code REST Client / Rider / Visual Studio |

## Services

| Service | Replicas | Responsibility | Database |
|---|:---:|---|---|
| **order** | 2 | HTTP API, saga, schedulers (Quartz cluster mode) | `orderdb` |
| **stock** | 2 | Reserve / release stock | `stockdb` |
| **payment** | 1 | Payment simulation and refunds | `paymentdb` |
| **invoice** | 1 | Invoice creation | `invoicedb` |
| **shipping** | 1 | Shipment creation | `shippingdb` |
| **support** | 1 | Support tickets for cancelled orders | `supportdb` |
| **tracking** | 3 | Super stream readers (`audit_log`, `order_timeline`) | `trackingdb` |

Each service has a Kubernetes **Service** object (`<service>.shop.svc:80` → pod `8080`), and all replicas run behind it.
- Every pod exposes `/health` (readiness) and `/alive` (liveness) on port 8080.
- Only Order is exposed externally (`/orders`, through the gateway).
- When an HTTP API is added to another service, its Service is already in place: just add an `HTTPRoute` to the gateway, or call it by name from inside the cluster (`http://stock`).

## Messaging architecture

The system uses four messaging patterns (the panels in the diagram above).

### 1. Commands: Send · Work Queue

When the saga needs work from a service, it sends the command directly to that service's queue. **Only one** of the pods listening on the queue processes the message (competing consumers); the message is deleted after the ack.

```
Order Saga ──Send──► stock-commands (fanout exchange) ──► stock-commands (quorum queue) ──► Stock pod 1 | Stock pod 2
```

The same pattern applies to `payment-commands`, `invoice-commands`, `shipping-commands` and `support-commands`.

### 2. Events: Publish / Subscribe · Fanout

Services publish an event when they finish a piece of work. MassTransit creates a fanout exchange per event type, and a copy of the event goes to **every** bound destination:

```
Service ──Publish──► Shop.Contracts:<Event> (fanout)
                        ├──► order-saga (quorum queue) ──► Order Saga
                        └──► Shop.Contracts:IOrderEvent (fanout) ──► super stream
```

### 3. Super stream: event history

Every event that implements `IOrderEvent` is written to the `order-events` super stream. The partition is selected by a routing key computed as `FNV-1a(OrderId) % 3`:

```
IOrderEvent (fanout) ──► order-events (direct, x-super-stream) ──┬─ rk 0 ─► order-events-0
                                                                 ├─ rk 1 ─► order-events-1
                                                                 └─ rk 2 ─► order-events-2 ──► Tracking (audit, timeline)
```

- All events of the same order land in the same partition, so their order is preserved.
- The partition count (3) is fixed. If it changed, old and new events of the same order would land in different partitions; to scale out, create a new super stream and move the readers to it.
- Streams are **logs**, not queues: consumed messages are not deleted and are retained for 7 days (`x-max-age: 7D`).
- In Tracking, only one pod is active per (reader group, partition) pair (**single active consumer**). Offsets are stored in `trackingdb`.

### 4. Scheduler: Quartz · Timeout

```
Order Saga ──Schedule──► quartz (quorum queue) ──► Quartz.NET (orderdb, cluster)
                 ... after 30 s / 2 min ... ──► Shop.Order:<Timeout> (fanout) ──► order-saga
```

Timeout events (`PaymentTimeoutExpired`, `FulfillmentTimeoutExpired`) are not `IOrderEvent`s, so they are not written to the super stream.

### Topology summary

| Resource | Type | Purpose |
|---|---|---|
| `stock-commands`, `payment-commands`, `invoice-commands`, `shipping-commands`, `support-commands` | Quorum queue | Commands; each message is processed by a single pod |
| `order-saga` | Quorum queue | Events and timeouts consumed by the saga |
| `quartz` | Quorum queue | Scheduler requests |
| `Shop.Contracts:<EventName>` | Fanout exchange | One exchange per event type; one copy per subscriber |
| `Shop.Contracts:IOrderEvent` | Fanout exchange | Routes all order events to the super stream |
| `order-events` | Direct exchange (super stream) | Selects the partition by routing key |
| `order-events-0/1/2` | Stream | Event history (7 days) |

## Order flow and business rules

```
Submitted → StockPending → PaymentPending → Fulfilling → Completed
     └────────────┴──────────────┴──────────────┴──────► Cancelled
```

| Condition | Outcome |
|---|---|
| Insufficient stock or unknown product | `Cancelled` |
| Payment declined (`amount >= 10000`) | Stock is released, a support ticket is opened, `Cancelled` |
| Payment does not respond within 30 s | `Cancelled` |
| Invoice/shipping not completed within 2 min | Payment is refunded automatically (`RefundPayment`), `Cancelled` |

Initial stock: `p-1` = 1000, `p-2` = 5.

## Reliability and fault tolerance

| Failure | Behavior |
|---|---|
| A RabbitMQ pod is deleted | Raft elects a new queue leader; the data lives on the other 2 nodes, so there is no message loss or duplication |
| A service crashes while publishing | Thanks to the outbox, the message waits in the DB and is sent once the service is back up |
| The same message is delivered twice | The inbox recognizes it and does not process it again |
| An Order pod is deleted | The other pod takes over the Quartz jobs; each timeout fires exactly once |
| A Tracking pod is deleted | Single active consumer hands the partition to another pod; reading resumes from the offset stored in the DB |
| A pod stops responding | The readiness probe removes it from the Service and the liveness probe restarts it. At startup, the startup probe waits up to 2 min |
| A worker node goes down | Replicas are spread across nodes (`topologySpreadConstraints`), so the service stays up |
| Maintenance (node drain) | PodDisruptionBudgets allow at most 1 pod at a time to be evicted from Order/Stock/Tracking and RabbitMQ |
| Poison message | Moved to `<queue>_error` after retries; the saga timeout triggers compensation |

## Project structure

```
src/
  Shop.Contracts/            command and event types (IOrderEvent)
  Shop.Infrastructure/       MassTransit + outbox, super stream topology, partition key,
                             health endpoints, OpenTelemetry
  Services/Shop.<Service>/   each service with its own Dockerfile (multi-stage, non-root user)
k8s/
  kind-cluster.yaml          development cluster (1 control-plane + 3 workers)
  base/                      namespace, RabbitmqCluster, db-init Job, Deployments + Services,
                             PodDisruptionBudgets, Gateway + HTTPRoute
  overlays/dev/              kind: in-cluster PostgreSQL, NodePorts, Aspire Dashboard, Docker Hub "dev" images
  overlays/prod/             managed PostgreSQL, versioned images, production resources
docs/kubernetes-architecture.svg  architecture diagram
http/orders.http             test scenarios
```

## Getting started (development, kind)

**Prerequisites:** Docker Desktop (signed in to Docker Hub), [`kind`](https://kind.sigs.k8s.io/), `kubectl`.

### 1. Cluster

```powershell
kind create cluster --name rabbitmq-shop --config k8s/kind-cluster.yaml
```

### 2. Infrastructure components (one time)

cert-manager:
```powershell
kubectl --context kind-rabbitmq-shop apply -f https://github.com/cert-manager/cert-manager/releases/latest/download/cert-manager.yaml
```
```powershell
kubectl --context kind-rabbitmq-shop -n cert-manager wait deployment --all --for=condition=Available --timeout=300s
```

RabbitMQ Cluster Operator:
```powershell
kubectl --context kind-rabbitmq-shop apply -f https://github.com/rabbitmq/cluster-operator/releases/latest/download/cluster-operator.yml
```

Gateway API CRDs and NGINX Gateway Fabric:
```powershell
kubectl --context kind-rabbitmq-shop apply -f https://github.com/kubernetes-sigs/gateway-api/releases/download/v1.7.0/standard-install.yaml
```
```powershell
kubectl --context kind-rabbitmq-shop apply --server-side -f https://raw.githubusercontent.com/nginx/nginx-gateway-fabric/v2.9.2/deploy/crds.yaml
```
```powershell
kubectl --context kind-rabbitmq-shop apply -f https://raw.githubusercontent.com/nginx/nginx-gateway-fabric/v2.9.2/deploy/nodeport/deploy.yaml
```

### 3. Images

From the repo root, for each service (`order`, `stock`, `payment`, `invoice`, `shipping`, `support`, `tracking`):
```powershell
docker build -f src/Services/Shop.Order/Dockerfile -t docker.io/kozmozinovasyon/shop-order:dev .
```
```powershell
docker push docker.io/kozmozinovasyon/shop-order:dev
```

> [!NOTE]
> If the repo lives in OneDrive, BuildKit may fail with `invalid file request`, because OneDrive stores files as reparse points. In that case, copy `src/`, `Directory.Build.props`, `Directory.Packages.props` and `.dockerignore` to a folder outside OneDrive and run the build from there.

### 4. Deployment

```powershell
kubectl --context kind-rabbitmq-shop apply -k k8s/overlays/dev
```

This command also:
- Runs the **`db-init` Job**, which creates the service databases (`orderdb`, `stockdb`, `paymentdb`, `invoicedb`, `shippingdb`, `supportdb`, `trackingdb`) if they don't exist and leaves existing ones untouched. The Job is deleted 10 min after it finishes; the next `apply` runs it again. Tables are created by each service at startup.
- Installs the **Aspire Dashboard**, and the services send their telemetry to it (`OTEL_EXPORTER_OTLP_ENDPOINT=http://aspire-dashboard:18889`, with the service name taken from the pod's `app` label).

When the code changes, push the images again and restart the pods (the dev overlay uses `imagePullPolicy: Always`):
```powershell
kubectl --context kind-rabbitmq-shop -n shop rollout restart deployment order stock payment invoice shipping support tracking
```

### Endpoints

| What | Address |
|---|---|
| Order API (through the gateway) | http://localhost:5100/orders |
| RabbitMQ Management UI | http://localhost:15672 |
| Aspire Dashboard (traces, metrics, logs) | http://localhost:18888 (while the port-forward below is running) |

The Aspire Dashboard is not exposed through a kind port mapping, so it is reached via port-forward:
```powershell
kubectl --context kind-rabbitmq-shop -n shop port-forward svc/aspire-dashboard 18888:18888
```
> [!NOTE]
> The dashboard is for dev only: it runs without authentication and keeps data in memory (lost when the pod restarts).

The RabbitMQ UI username and password are in the Secret created by the Cluster Operator:
```powershell
kubectl --context kind-rabbitmq-shop -n shop get secret shop-rabbitmq-default-user -o go-template='{{range $k,$v := .data}}{{$k}}: {{$v | base64decode}}{{"\n"}}{{end}}'
```

### Teardown

```powershell
kind delete cluster --name rabbitmq-shop
```

## Production

Prerequisites for `k8s/overlays/prod`:
- cert-manager, the RabbitMQ Cluster Operator, the Gateway API CRDs and NGINX Gateway Fabric (`deploy/default/deploy.yaml`; the Gateway's Service becomes a LoadBalancer).
- At least 3 worker nodes. RabbitMQ pods are placed on separate nodes, and service replicas are spread across nodes.
- A managed PostgreSQL instance and a user allowed to create databases (`CREATEDB`). The `db-init` Job creates the service databases (`orderdb`, `stockdb`, ...) and leaves existing ones untouched.
- Images tagged `1.0.0` on Docker Hub (`docker.io/kozmozinovasyon/shop-<service>:1.0.0`).

Installation order: namespace, the PostgreSQL Secret (never committed to the repo), then the manifests.
```powershell
kubectl create namespace shop
```
```powershell
kubectl -n shop create secret generic shop-postgres --from-literal=host=<db-host> --from-literal=username=<user> --from-literal=password=<password>
```
```powershell
kubectl apply -k k8s/overlays/prod
```

Differences from dev:

| | Dev (`overlays/dev`) | Prod (`overlays/prod`) |
|---|---|---|
| PostgreSQL | Single in-cluster pod (StatefulSet) | Managed PostgreSQL |
| Image tag | `dev`, re-pulled on every start | `1.0.0`, immutable |
| External access | NodePort (kind port mapping) | LoadBalancer |
| RabbitMQ resources | 1 Gi memory, 2 Gi disk | 4 Gi memory, 50 Gi disk |
| Service resources | 128 Mi request / 384 Mi limit | 256 Mi request / 512 Mi limit |

## Test scenarios

The [`http/orders.http`](http/orders.http) file can be run with VS Code REST Client, Rider or Visual Studio.

| # | Scenario | Expected result |
|:---:|---|---|
| 1 | Happy path | `Completed`; all 6 events in the same partition |
| 2 | Insufficient stock (`p-2`, quantity 50) | `Cancelled`, payment is never called |
| 3 | Payment declined (`amount: 15000`) | `Cancelled`, stock is released, a support ticket is opened |
| 4 | `testScenario: PaymentTimeout` | `Cancelled` after 30 s |
| 5 | `testScenario: InvoicePoison` | Message lands in `invoice-commands_error`; refund + `Cancelled` after 2 min |
| 6 | Delete a RabbitMQ pod (`kubectl -n shop delete pod shop-rabbitmq-server-N`) | No loss or duplication; queue leaders move to another node |
| 7 | Delete an Order pod while a timeout is pending | The timeout fires exactly once on the other pod |
