# PlugPlay Calendar

A plug-and-play booking and reservation system for businesses that suddenly need
appointments — the hairdresser who always ran a walk-in policy, the garage that took
phone calls, the practice that needs to spread arrivals out.

One line of HTML on their existing website:

```html
<script src="https://cdn.plugplay.app/w.js" data-key="pk_live_…" async></script>
```

…and bookings land in the Google or Outlook calendar they already use.

## Status

Early development. See [`docs/IMPLEMENTATION_PLAN.md`](docs/IMPLEMENTATION_PLAN.md) for
the architecture decisions and the phase-by-phase delivery plan.

| Phase | Scope | State |
| --- | --- | --- |
| 1 | Foundation: solution, build config, dev stack | Done |
| 2 | Data model, persistence, availability engine | Done |
| 3 | Public booking API | Not started |
| 4 | Embeddable widget | Not started |
| 5 | Dashboard and onboarding | Not started |
| 6 | Google / Microsoft / ICS calendar sync | Not started |
| 7 | Billing, observability, CI/CD | Not started |

## Layout

```
src/
  PlugPlay.Domain/          entities and scheduling algorithms — no package references
  PlugPlay.Infrastructure/  EF Core, Identity, migrations
  PlugPlay.Api/             public booking API
  PlugPlay.Admin/           Blazor Server dashboard
tests/
  PlugPlay.Domain.Tests/    availability and time-zone unit tests
  PlugPlay.Api.Tests/       endpoint tests
```

## Getting started

Requires the [.NET 11 SDK](https://dotnet.microsoft.com/download) (pinned in `global.json`)
and Docker Desktop.

```bash
docker compose up -d                                    # Postgres :5432, Mailpit UI :8025
dotnet restore
dotnet dotnet-ef database update --project src/PlugPlay.Infrastructure
dotnet test
dotnet run --project src/PlugPlay.Admin
```

## Two things worth knowing before reading the code

**Double-booking is prevented by the database, not by application code.** Two customers
can be shown the same slot and both press "book"; no amount of checking before the insert
closes that window. A Postgres GiST exclusion constraint rejects the overlap outright and
the API turns the resulting error into "that slot has just gone". See
`20261219084715_BookingOverlapExclusionConstraint.cs`.

**Tenant isolation fails closed.** Query filters are applied to every `ITenantScoped`
entity by reflection, and when no tenant has been resolved they match nothing. A handler
that forgets to set a tenant returns an empty list, never another business's diary.
