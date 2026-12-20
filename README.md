# PlugPlay Calendar

Booking and reservation software for businesses that never needed appointments until they
suddenly did. The hairdresser who always took walk-ins, the garage that ran on phone
calls, the practice that now has to spread arrivals out.

One line on their existing website:

```html
<script src="https://cdn.plugplay.app/w.js" data-key="pk_live_…" async></script>
```

Bookings then appear in the Google or Outlook calendar they already use.

## Status

Early development. [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) has the
decisions, the reasoning, and what is deliberately left out for now.

| Phase | Scope | State |
|---|---|---|
| 1 | Foundation: solution, build config, dev stack | Done |
| 2 | Data model, persistence, availability engine | Done |
| 3 | Booking API | Done |
| 4 | Embeddable widget | Done |
| 5 | Demo site, and the widget previewed on any public page | In progress |
| 6 | Dashboard and onboarding | |
| 7 | Google / Microsoft / ICS sync | |
| 8 | Billing, observability, CI/CD | |

A booking taken from a plain HTML page was the first thing that counted as working, and
it does.

## Layout

```
src/
  PlugPlay.Domain/          entities and scheduling rules, no package references
  PlugPlay.Infrastructure/  EF Core, Identity storage, migrations
  PlugPlay.Api/             booking API
  PlugPlay.Widget/          the embeddable widget, TypeScript and Vite
  PlugPlay.DemoSite/        a salon site that installs it, and the preview tool
tests/
  PlugPlay.Domain.Tests/    availability and time-zone tests
  PlugPlay.Api.Tests/       endpoint tests
  PlugPlay.DemoSite.Tests/  the address checks preview relies on
  PlugPlay.Widget.E2E/      the widget driven in a browser, end to end
```

## Seeing it work

Everything in containers, nothing else installed but Docker:

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml up -d --build
```

In Visual Studio: set `docker-compose` as the startup project and press F5, which runs
the same two files and opens the salon site.

That brings up Postgres and Mailpit, applies the migrations, seeds one salon, and starts
the API on `http://localhost:5080` and the demo site on `http://localhost:5090`. First
build takes a few minutes, mostly pulling the browser image that preview needs.

| | |
|---|---|
| `http://localhost:5090` | Salon Maria, with the widget installed and themed |
| `http://localhost:5090/preview` | Put in any public URL, see the widget on it |
| `http://localhost:8025` | Mailpit, which catches mail nothing sends yet |

[`docs/WALKTHROUGH.md`](docs/WALKTHROUGH.md) is ten minutes through all of it, including
what is deliberately missing. The same command with `down -v` instead of `up -d --build`
takes it all away again, database included.

Plain `docker compose up -d` still starts only Postgres and Mailpit, which is what the
development loop below expects.

## Getting started

Needs the [.NET 11 SDK](https://dotnet.microsoft.com/download), pinned in `global.json`,
Docker, and Node 22 or later for the widget.

```bash
docker compose up -d                                     # Postgres :5432, Mailpit :8025
dotnet restore PlugPlay.slnx
dotnet tool restore                                      # the EF CLI, pinned in .config
dotnet dotnet-ef database update --project src/PlugPlay.Infrastructure
dotnet run --project src/PlugPlay.Api -- --seed          # one salon, prints its key
dotnet test PlugPlay.slnx
```

Name the solution on `dotnet` commands that take one. `docker-compose.dcproj` sits beside
`PlugPlay.slnx` so Visual Studio can offer Compose as a startup project, and with two
buildable things in the folder a bare `dotnet build` does not know which you meant.

Then run the API and the widget together:

```bash
dotnet run --project src/PlugPlay.Api --urls http://localhost:5080
npm --prefix src/PlugPlay.Widget install
npm --prefix src/PlugPlay.Widget run dev                 # harness on :5173
```

Open `http://localhost:5173/demo/?key=<the key the seeder printed>`. That page is a
harness for developing the widget against, not a salon site; the demo site is
`src/PlugPlay.DemoSite`, and `CLAUDE.md` has how to run it outside Docker.

### Windows, macOS or Linux

Nothing here is platform specific. Time zones are IANA ids such as
`Europe/Amsterdam`, which .NET resolves on every platform, so the Windows-only
`W. Europe Standard Time` style of id appears nowhere. Both container images
(`postgres:18-alpine`, `axllent/mailpit`) publish `linux/arm64`, so Apple Silicon pulls
native images and needs no emulation. The integration tests start their own Postgres
through Testcontainers and need only a running Docker daemon. Every image Compose uses
publishes `linux/arm64` too, the Playwright image that preview's headless browser comes
from included.

## Two things to know before reading the code

Double-booking is prevented by the database, not by application code. Two customers can
be shown the same slot and both press book, and no check before the insert closes that
gap. A Postgres GiST exclusion constraint refuses the overlap and the API turns the error
into "that slot has just gone". See
`src/PlugPlay.Infrastructure/Persistence/Migrations/*_BookingOverlapExclusionConstraint.cs`.

Tenant isolation fails closed. Query filters are applied to every `ITenantScoped` entity
by reflection, and with no tenant resolved they match nothing. A handler that forgets to
set a tenant returns an empty list rather than another business's diary.

The schema is eight application tables. The plan lists what was deliberately left out and
when it comes back.
