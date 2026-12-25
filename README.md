# AssetCare | Equipment Maintenance Operations

A full-stack portfolio demo for maintaining equipment in a fictional industrial facility. AssetCare helps maintenance teams track asset condition, plan service, assign work orders, and identify urgent or overdue work.

> **Portfolio disclosure:** This is an original AI-assisted demonstration prepared for Sai Rithwik Godasi. All equipment, facilities, personnel and operational records are synthetic. It is not connected to an employer, railway system, customer, or real-world equipment. Review and understand the implementation before presenting it in an interview.

## Features

- Maintenance overview: live asset-health counts, active/overdue/critical order metrics, order pipeline, upcoming service.
- Asset directory: searchable/filterable equipment records with create, update and guarded delete operations.
- Work order queue: create, edit, filter and assign; explicit **Open → In progress → Completed** workflow.
- Validation: required fields, case-insensitive unique equipment codes, valid enum-like choices, asset reference integrity, read-only completed orders, invalid-transition conflicts.
- File-backed persistence: JSON state written atomically, with a single-process lock to protect concurrent updates.
- Responsive, keyboard-accessible interface with clear empty states, labelled forms, API error handling and confirmation dialogs.

## Run locally

Prerequisites: [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0). No database service, npm install, API keys or external NuGet packages are required.

```bash
dotnet run --project src/AssetCare/AssetCare.csproj --urls http://localhost:5188
```

Open [http://localhost:5188](http://localhost:5188). The first launch creates fictional data automatically in `src/AssetCare/data/assetcare.json`. To reset, stop the application and remove that generated data file. To use a different local data file, add `--AssetCare:DataFile /absolute/path/to/demo.json` to the run command.

## Try it

1. Open Overview to inspect the dashboard.
2. Visit Asset directory, filter by Maintenance, then add an equipment record with a unique asset code.
3. Create a work order for that asset with an assignee, priority and due date.
4. Start and complete the work order. Notice that completed work is immutable and no longer counted among active work orders.
5. Restart the server and confirm the records persist.

## Architecture

```mermaid
flowchart LR
    A["Browser dashboard<br/>HTML • CSS • JavaScript"] <-->|"HTTPS/HTTP JSON"| B["ASP.NET Core 8<br/>Minimal Web API"]
    B --> C["AssetStore<br/>validation + business rules"]
    C --> D["Local JSON data file<br/>atomic replace"]
```

| Layer | Technology | Why |
|---|---|---|
| UI | Semantic HTML, responsive CSS, native JS | Small setup, no build or external CDN dependencies |
| API | ASP.NET Core 8 Minimal APIs | Typed DTOs, routing and HTTP responses |
| Domain | C# records and locked store operations | Clear, testable validation and state transitions |
| Persistence | System.Text.Json with atomic file replacement | Easy review and reproducible demo setup |
| Verification | Python standard-library HTTP integration tests | Tests the actual running .NET server, not mocked endpoints |

## API

| Method | Endpoint | Purpose |
|---|---|---|
| GET | `/api/health` | Application health |
| GET | `/api/dashboard` | Aggregated metrics and upcoming service |
| GET | `/api/assets?q=&status=` | Search / filter assets |
| GET | `/api/assets/{id}` | Asset detail |
| POST | `/api/assets` | Create asset |
| PUT | `/api/assets/{id}` | Update asset |
| DELETE | `/api/assets/{id}` | Delete unreferenced asset |
| GET | `/api/work-orders?q=&status=&priority=` | Filter work orders |
| GET | `/api/work-orders/{id}` | Work order detail |
| POST | `/api/work-orders` | Create order |
| PUT | `/api/work-orders/{id}` | Update non-completed order |
| PATCH | `/api/work-orders/{id}/status` | Advance workflow |

Example:

```bash
curl -X POST http://localhost:5188/api/assets \
  -H 'Content-Type: application/json' \
  -d '{"code":"DEMO-101","name":"Demo motor","location":"Fictional plant","status":"Operational","nextService":"2027-01-15"}'
```

Errors use standard HTTP status codes (400 validation, 404 missing record, 409 conflict). Dates are ISO 8601 strings, and new work orders begin in Open status.

## Verification

```bash
dotnet build src/AssetCare/AssetCare.csproj --configuration Release
python3 tests/integration.py
node --check src/AssetCare/wwwroot/app.js
```

The included integration suite launches the real compiled app with isolated temporary seed data and validates the initial page and JS delivery, KPI aggregation, asset CRUD, filtering, duplicate-code rejection, order validation, reference integrity, status transitions, completed-order protection, unknown route behavior, and persistence across restart. CI is configured to run these checks on pushes and pull requests. A CI run is not claimed until the repository actually runs it.

Local verification: SDK 8.0.408 / ASP.NET Core 8.0.15, Python 3.12.16, Node 24.24.0; release build completed with no warnings or errors and all six HTTP integration cases passed. The separate cloud browser could not connect to the local loopback server, so visual layout and manual UI flows have not been independently browser-tested. The HTML and JavaScript entry points were verified by HTTP, and JavaScript syntax passed.

## Production evolution

The application is deliberately a single-user, single-process local demo. Before real deployment: replace JSON storage with a transactional relational database (e.g., EF Core and PostgreSQL), introduce authentication and authorization, audit events, input limits, backup/restore, observability, and concurrency testing. Never connect this demo to live equipment.

## License

MIT — see [LICENSE](LICENSE).
