# MfgEstimator

CNC manufacturing estimator: upload a solid model and/or a 2D print, get a manufacturing plan,
per-tool time and a quote. A React website on a C# API. The LLM is swappable; cost and time are
computed in C#, never by the model.

## What is built so far

- **Shop data admin**: shop rates, machines, and a calculated hourly rate per machine
  (ownership + floor and power + labor + overhead, with an optional override).
- **Excel import** of `shop-data-template.xlsx` (Shop Rates, Machines, Machine Rates override, Tools, Cutting Data).
- **Tool library** with cutting data per tool x material x operation x feature type, seeded with
  placeholder data (not cutting recommendations). RPM, feed and MRR are calculated and capped per machine.
- **Per-tool time engine** (`ToolPassTimeCalculator`) for roughing, finishing and hole operations.
- **AI settings**: which provider and model handles each pipeline step, or "Human only" for plan drafting.
  Providers sit behind `IChatClient` (Microsoft.Extensions.AI); Bedrock and Ollama are wired in.
- **Roles** from Active Directory (Entra ID) groups, and a customer-access switch.
- Data model for assemblies, components, parts, features, estimates, operations and tool passes.

Not built yet: file upload and feature extraction, plan drafting flow, pricing and quote outputs,
part chat, feedback loop, SyteLine and tool-library connectors, Entra sign-in in the web app.

## Layout

| Path | What |
| --- | --- |
| `src/MfgEstimator.Core` | Domain model, rate and time calculators, tool library, plan drafter interfaces. No web or database code. |
| `src/MfgEstimator.Api` | ASP.NET Core minimal API, EF Core, auth, AI provider factory, Excel import. |
| `tests/MfgEstimator.Tests` | xUnit tests for the calculators and plan parsing. |
| `web` | React + TypeScript (Vite). Brand colors live in `web/src/theme.css`. |

## Run locally

Requires .NET 10 SDK and Node 22.

```bash
# API on http://localhost:5281 (SQLite file, built-in dev user with the Admin role)
cd src/MfgEstimator.Api && dotnet run

# Web on http://localhost:5173 (proxies /api to the API)
cd web && npm install && npm run dev

# Tests
dotnet test
```

## Configuration (`appsettings.json`, environment variables or a secret store)

- `Database:Provider`: `SqlServer` (on-prem SQL Server 2025, RDS or Azure SQL) or `Sqlite` (dev).
  `Database:ConnectionString`: required. The schema is created with `EnsureCreated` for now;
  switch to EF migrations before the first production deploy.
- `AzureAd:*`: Entra ID app registration. When `ClientId` is empty the API only starts in Development,
  using the dev user in `Auth:DevUser`.
- `Auth:RoleGroups:<Role>`: the AD group object id for each role
  (Admin, Estimator, Engineer, ShopFloor, Viewer, Customer). The token must carry the `groups` claim.
- `Ai:Providers`: the model providers admins can choose from. `Type` is `Bedrock` (AWS credentials from
  the default chain; region defaults to `us-gov-west-1`) or `Ollama`. `ApprovedForControlledData` gates
  ITAR/CUI parts. Keys and credentials never go in the database.

## Brand colors

Orizon Orange `#FF6A00`, Carbon Gray `#545759`, Airframe Gray `#A3A9AC`. Orange is for buttons and accents
with near-black text on it; it does not have enough contrast for small text on white.
