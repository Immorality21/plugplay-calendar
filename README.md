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
| 3 | Booking API | In review |
| 4 | Embeddable widget | Next, and the target for a working demo |
| 5 | Dashboard and onboarding | |
| 6 | Google / Microsoft / ICS sync | |
| 7 | Billing, observability, CI/CD | |

## Layout

```
src/
  PlugPlay.Domain/          entities and scheduling rules, no package references
  PlugPlay.Infrastructure/  EF Core, Identity storage, migrations
  PlugPlay.Api/             booking API
tests/
  PlugPlay.Domain.Tests/    availability and time-zone tests
  PlugPlay.Api.Tests/       endpoint tests
```

## Getting started

Needs the [.NET 11 SDK](https://dotnet.microsoft.com/download), pinned in `global.json`,
Docker, and Node 22 or later for the widget.

```bash
docker compose up -d                                     # Postgres :5432, Mailpit :8025
dotnet restore
dotnet tool restore                                      # the EF CLI, pinned in .config
dotnet dotnet-ef database update --project src/PlugPlay.Infrastructure
dotnet run --project src/PlugPlay.Api -- --seed          # one salon, prints its key
dotnet test
```

Then run the API and the widget together:

```bash
dotnet run --project src/PlugPlay.Api --urls http://localhost:5080
npm --prefix src/PlugPlay.Widget install
npm --prefix src/PlugPlay.Widget run dev                 # harness on :5173
```

Open `http://localhost:5173/demo/?key=<the key the seeder printed>`.

### Windows, macOS or Linux

Nothing here is platform specific. Time zones are IANA ids such as
`Europe/Amsterdam`, which .NET resolves on every platform, so the Windows-only
`W. Europe Standard Time` style of id appears nowhere. Both container images
(`postgres:18-alpine`, `axllent/mailpit`) publish `linux/arm64`, so Apple Silicon pulls
native images and needs no emulation. The integration tests start their own Postgres
through Testcontainers and need only a running Docker daemon.

## Two things to know before reading the code

Double-booking is prevented by the database, not by application code. Two customers can
be shown the same slot and both press book, and no check before the insert closes that
gap. A Postgres GiST exclusion constraint refuses the overlap and the API turns the error
into "that slot has just gone". See
`src/PlugPlay.Infrastructure/Persistence/Migrations/*_BookingOverlapExclusionConstraint.cs`.

Tenant isolation fails closed. Query filters are applied to every `ITenantScoped` entity
by reflection, and with no tenant resolved they match nothing. A handler that forgets to
set a tenant returns an empty list rather than another business's diary.

The schema is seven application tables. The plan lists what was deliberately left out and
when it comes back.
