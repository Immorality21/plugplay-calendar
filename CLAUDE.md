# Working in this repository

Read [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) first. It holds the
decisions and the reasons behind them, which phase the work is in, what has been
deliberately left out, and the questions still open. This file covers only the house
rules that are easy to break by accident.

## Running it

Everything in containers, which is the quickest way to see it working and the thing to
point someone else at:

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml up -d --build
```

Or press F5 in Visual Studio with `docker-compose` set as the startup project, which runs
the same two files.

That project lives at `docker/docker-compose.dcproj`, one folder down rather than beside
the compose files where Visual Studio would put it. Its SDK ships inside Visual Studio,
under `MSBuild\Sdks\Microsoft.Docker.Sdk`, and is not on NuGet, so nothing outside Visual
Studio can evaluate the file. In the repository root that breaks `dotnet dotnet-ef`, which
scans the working directory and refuses when it finds a project it cannot read; one folder
down, the `dotnet` CLI skips it and every command works on a clean clone with no Visual
Studio anywhere.

Four things in that file are easy to get wrong, and all four were got wrong first:

- The SDK is `Microsoft.Docker.Sdk` and is referenced without a version. A version sends
  MSBuild to NuGet, which does not have it, and the project will not load.
- `DockerComposeBaseFilePath` is a path with no extension. The tooling appends `.yml`
  itself, so pointing it at `..\docker-compose.yml` looks for `docker-compose.yml.yml`.
- Without `DockerComposeProjectName`, Visual Studio generates one per machine, and F5 and
  `docker compose` from a terminal then run two separate sets of containers that fight
  over the same ports. It has to agree with the `name:` at the top of
  `docker-compose.yml`, which is there for the same reason: Compose would otherwise name
  the project after whatever folder the repository was cloned into.
- `DockerDevelopmentMode` must be `Regular`. Visual Studio defaults Debug builds to Fast
  mode, which builds one early stage of the Dockerfile, bind-mounts the project folder
  over `/app` and runs the binary built on the host. That assumes the Dockerfile shape
  Visual Studio generates, with a `base` stage. Ours have no such stage, so it guesses:
  for the demo site it picked `widget`, the Node stage, and tried to run a .NET
  application inside a Node image. The error that surfaces is a tag collision on
  `demo:dev`, which says nothing about any of this.

It builds: `MSBuild.exe docker\docker-compose.dcproj` from a Visual Studio install exits
zero, with one warning that the one-shot `seed` service cannot be attached to, which is
true and does not matter.

The second file is what keeps this separate from the development loop: plain
`docker compose up -d` still starts only Postgres and Mailpit. An overlay rather than a
profile inside one file, because Visual Studio's tooling is handed a list of compose files
and starts what is in them, and a profile it did not pass through would mean F5 quietly
bringing up the database and nothing else.

Compose seeds with a fixed publishable key so the API and the demo site can both be handed
it without anyone reading it off the seeder output.
[`docs/WALKTHROUGH.md`](docs/WALKTHROUGH.md) is the tour.

For the development loop:

```bash
docker compose up -d                                     # Postgres :5432, Mailpit :8025
dotnet tool restore                                      # the EF CLI, pinned in .config
dotnet dotnet-ef database update --project src/PlugPlay.Infrastructure
dotnet run --project src/PlugPlay.Api -- --seed          # one salon, prints its key
dotnet run --project src/PlugPlay.Api --urls http://localhost:5080
npm --prefix src/PlugPlay.Widget ci
npm --prefix src/PlugPlay.Widget run dev                 # harness on :5173
```

For the phase 5 demo site and the preview tool, on `http://localhost:5090`:

```bash
npm --prefix src/PlugPlay.Widget run build               # it serves the built bundle
dotnet run --project src/PlugPlay.DemoSite
```

It needs the seeded publishable key in
`src/PlugPlay.DemoSite/appsettings.Local.json`, which is not checked in:

```json
{ "PlugPlay": { "PublishableKey": "pk_test_..." } }
```

That file is watched, so a reseed means editing it and refreshing, not restarting. Without
it both pages still render and the widget on them does not, and the log says so.

`ci` rather than `install`: npm's `--prefix` sets where `node_modules` goes but not
where the manifest is read from, so `install` run from the repository root looks for a
`package.json` beside it and fails. `ci` honours the prefix, and on a fresh clone it is
the right command anyway.

Then open `http://localhost:5173/demo/?key=<the key the seeder printed>`. Add
`&mode=modal` or `&theme=1` to exercise the other paths.

`dotnet test` needs a running Docker daemon: the integration tests start their own
Postgres through Testcontainers and apply the real migrations. `PlugPlay.DemoSite.Tests` is
the exception and needs nothing: it is 55 cases over the address checking that stands
between preview and the cloud metadata endpoint.

## The end-to-end suite

```bash
npm --prefix tests/PlugPlay.Widget.E2E ci
npm --prefix tests/PlugPlay.Widget.E2E run browsers                  # once
npm --prefix tests/PlugPlay.Widget.E2E test
```

That last command is the whole thing: it brings up Postgres, builds and starts the API on
:5080, the harness on :5173 and the demo site on :5090, reseeds the salon and runs Chromium
against all of it. Nothing has to be running first, and nothing is left running after.

Global setup reseeds with `--fresh` every time and writes the publishable key and the two
time-off dates to `tests/PlugPlay.Widget.E2E/seed.json` for the specs to read. Those dates
move with the day the seed ran, so a spec asks for them rather than hard-coding one. It also
writes the key to the demo site's `appsettings.Local.json` and then waits for the demo site
to serve it, because that file reaches a process which is already running and a
configuration watcher is not instant.

Playwright has both servers answering before it runs global setup, which is why the API
server's own command is the one that compiles the project. A `dotnet build` in global setup
would fail on a file lock the moment any source file had changed, because by then the
server is holding its own output assembly open.

## Conventions

**No `DbSet` properties on `AppDbContext`.** Entities reach the model through
`ApplyConfigurationsFromAssembly`; callers use `Set<T>()`. Adding a table means adding one
`IEntityTypeConfiguration`.

**Pin table names with `ToTable`** in those configurations. Without the `DbSet` property
names, EF would otherwise derive singular names and silently rename five tables.

**Primary constructors, with no `private readonly` field mirroring the parameter.**
Reference the parameter directly. Skip them where a constructor body is needed for
validation, or where a type has more than one construction path.

**Plain prose in comments, docs and commit messages.** No em dashes; use a colon, a comma
or a full stop. Avoid the usual machine-written vocabulary and formulaic openers, and
watch repetition as much as word choice. Real typography stays, such as an en dash in
`10:00-11:30`.

**Keep the roadmap artifact in step with the plan.** The phase table in the plan and
[`docs/roadmap.html`](docs/roadmap.html) change in the same commit. The artifact is
published from that file; its URL is in the plan.

## Traps worth knowing before touching the code

**Every tenant shares one set of tables and the database enforces nothing.** There is no
row level security. Separation is a query filter attached by reflection to everything
implementing `ITenantScoped`. A new entity that forgets that interface gets no filter and
is silently global. `TenantIsolationTests` is what stands between a refactor and a leak;
if you change `AppDbContext`, run it.

**Npgsql rejects a `DateTimeOffset` whose offset is not zero** for a `timestamptz` column.
`TimeZoneExtensions.ToInstant` normalises to UTC for this reason. Anything taking an
instant from a caller should do the same before it reaches a query.

**Double-booking is prevented by a GiST exclusion constraint, not by application code.**
The availability check before an insert is a courtesy. Postgres raises SQLSTATE 23P01 and
the handler turns it into a 409. Hand-written SQL in its own migration, since EF cannot
model it.

**Two script tags on one page means the bundle is evaluated twice.** Each evaluation gets
its own `BookingElement` class and only the first is the one `customElements` knows about,
so `createWidget` asks the registry for the constructor instead of using the class in
scope. Constructing the unregistered one throws "Illegal constructor" and the second widget
silently never appears. The harness cannot catch this, because a module script has no
`document.currentScript` and can therefore only ever carry one widget; the demo site specs
are what cover it.

**In the widget, do not declare theme defaults on `:host`.** A custom property set on an
element beats one inherited from its ancestors, so the host page could never override it.
Each public `--pp-*` name is read into a private `--_*` name with a fallback.

**The widget does no time-zone arithmetic.** The API answers in the salon's own offset, so
a slot's date is its first ten characters and its time the next five. Date arithmetic for
the week strip runs in UTC on plain date strings.

## Before committing

`dotnet build` and `dotnet test` from the root, and
`npm --prefix src/PlugPlay.Widget run build` if the widget changed. After any model
change, `dotnet dotnet-ef migrations has-pending-model-changes` should report none.

Run the end-to-end suite too if the widget, the public endpoints or the seeder changed. It
is the only thing that checks the three of them agree with each other, and it is the only
thing that would notice the widget asking for a field the API stopped sending.
