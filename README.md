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

- **Jobs**: upload a STEP model, a print (PDF, PNG, JPG), or both. A STEP assembly is split into components
  with instance counts; each component is quoted on its own and can be excluded from the quote with a reason.
- **Features**: edited by hand, or read from the print by the vision model chosen in AI settings
  (always marked unconfirmed until a person checks them).
- **Routing**: drafted by the plan drafter chosen in AI settings, or started empty with "Human only",
  then edited as operations and tool passes.
- **Pricing** (`EstimatePricer`): per-tool minutes, per-operation run and setup cost, stock cost, markup and
  the minimum order charge. Missing machines, tools or cutting data are reported, never guessed, and an
  estimate with warnings cannot be approved.

Limits to know about:

- Feature recognition from STEP has been checked on generated test parts with known geometry, not on real
  customer models yet. Without the Open CASCADE worker the basic reader gives only the assembly tree and cylinder
  diameters.
- The Bedrock plan drafter and print reader are wired in but have not been run against a real model yet.
- Uploaded files are kept in a folder (`FileStore:RootPath`); S3 is a later `IFileStore` implementation.

Quote output: `GET /api/jobs/{id}/quote/pdf` gives a customer-facing PDF (prices only) and `/quote/xlsx` gives an
Excel workbook with the cost, operation and per-tool breakdown. Both need every included component to be fully
priced, and are marked DRAFT until every estimate is approved. The minimum order charge applies once to the quote
total. Company name, validity days and terms come from the `Quote` section of `appsettings.json`. PDFsharp-MigraDoc
is pinned to 6.2.2 (MIT); later versions need a paid license.

Print to model matching: when a part has both a solid model and a print, "Read print with AI" pairs each hole, bore
and thread callout with a model hole by diameter (threads by tap drill to nominal size). The model keeps the
geometry; the print supplies tolerance, GD&T, thread, finish and count. Disagreements, callouts with no model hole
and model holes with no callout are flagged for review. Nothing is confirmed automatically.

Part chat: the job page has an "Ask the AI" panel for each component. The model set for the Chat step under AI
settings answers from the part's features, the saved routing with per-tool times and costs, the machines and
rates, and the tool library. It suggests; it never changes the estimate. Conversations are stored per component.
Estimators only, and controlled (ITAR/CUI) jobs only go to providers approved for them.

Feedback loop: once an estimate is approved, the job page takes actual times from the shop floor (setup minutes per
operation, minutes per part per tool pass, quantity made, a note). Saving them locks that routing version. From those
actuals the app learns a correction factor per tool, material, operation and feature type (median of actual over
calculated, used from 3 measurements, kept between 0.5 and 3, most specific match wins). New routings start with the
learned factors, "Apply learned times" updates an existing one, and the Learning page shows the factors and quoted
versus actual accuracy. The most similar finished parts are also passed to the plan drafter as examples.

Similar earlier parts: the job page lists earlier parts like the one being quoted, taken from components with an
approved estimate or actual times, with why they match, what they were quoted at and how they ran. The match always
compares material, shape, size and features, which needs no AI model. When an Embedding model is chosen under AI
settings, a description of each part (never the part number, job or customer) is embedded once, stored in the
`PartEmbeddings` table and blended in at a quarter of the score. Vectors are stored as bytes and compared in the
API, which works on SQLite and SQL Server alike and is fast enough for a few thousand parts; SQL Server 2025's
native vector search can replace it if the history grows past that. Parts of controlled jobs are only sent to a
provider approved for controlled data, and are left out of the examples given to an unapproved drafter or chat
model. Not yet checked: any real embedding model, and whether the ranking matches an estimator's judgement on real
job history. The weights in `PartSimilarity` are first guesses to tune once SyteLine jobs are loaded.

STEP feature recognition: uploading a solid model measures it with Open CASCADE. For every part, including each
part of an assembly, it finds the bounding size, volume, material to remove from a block that size, the smallest
inside corner radius, the sides a tool must reach, holes (diameter, depth, through or blind, count, which side) and
pocket or step floors (depth, area, volume). Everything arrives unconfirmed for the estimator to check, and feeds
the plan drafter and the chat. It also finds countersinks (diameter, angle, which holes), straight edge chamfers
(size, angle, total edge length), and whether the part is turned, with each turned diameter and its length; a
turned part is marked for the drafter to put on a lathe. STEP files do not normally carry threads, so a thread is
never read from the model: a hole whose diameter is a standard tap drill size gets a note to check the print for
that thread, and the print callout still supplies it. Not recognised yet: chamfers on curved edges, fillets on
outside edges, grooves and tapers on turned parts, and freeform surfaces.

The engine sits behind `IStepGeometryEngine` (`src/MfgEstimator.Core/Cad/StepGeometry.cs`), so a commercial kernel
such as CAD Exchanger can replace it. Open CASCADE runs as a separate worker process,
`tools/step-features/step_features.py`, which reads one local file and makes no network calls. Set it up once:

```
python3 -m venv tools/step-features/.venv
tools/step-features/.venv/bin/pip install -r tools/step-features/requirements.txt
```

`Cad:OpenCascade:PythonPath` points at that Python (already set for development). If the worker is missing or
cannot read a model, the upload still works with the basic text reader and says so. `Cad:Engine` = `Basic` turns
Open CASCADE off.

TODO (deferred, to be handed off): set the company name and terms shown on the quote PDF. They are blank today and
come from `Quote:CompanyName` and `Quote:Terms` in `appsettings.json`.

Not built yet: embedding search over past jobs, SyteLine and tool-library connectors, Entra sign-in in the web app.

## Database migrations

The API applies pending migrations when it starts, so a deploy upgrades the database without losing data.
SQL Server and SQLite each have their own set, in `src/MfgEstimator.Api/Data/Migrations/SqlServer` and
`.../Sqlite`, because a migration written for one does not run on the other.

- After changing the model, run `scripts/add-migration.sh NameOfChange`. It adds the migration to both sets.
  Commit the generated files.
- `dotnet ef migrations has-pending-model-changes --project src/MfgEstimator.Api --context SqlServerDbContext`
  tells you whether a model change is missing its migration.
- To review or hand the SQL to a DBA instead of letting the API apply it:
  `dotnet ef migrations script --idempotent --project src/MfgEstimator.Api --context SqlServerDbContext`.
- A database made before migrations existed (by `EnsureCreated`) has no migration history and the API refuses to
  start on it. Delete a local `mfgestimator.dev.db`. If such a database ever holds data worth keeping, create the
  `__EFMigrationsHistory` table and insert the `Initial` migration's id so later migrations apply on top.

The SQL Server migrations have been generated and scripted but not yet run against a real SQL Server.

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
  `Database:ConnectionString`: required. The schema is created and upgraded by EF migrations at startup
  (see Database migrations below).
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
