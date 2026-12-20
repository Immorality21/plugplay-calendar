# Technical implementation plan

## The problem

A hairdresser who has always run a walk-in policy suddenly has to take appointments. They
have a website, a Google account, and no appetite for a three-week integration project.
They need to paste one line into their site and start taking bookings that afternoon,
with those bookings showing up in the calendar they already use.

That is the whole product. Everything below follows from it.

## Three surfaces

The booking widget runs on somebody else's website, inside their HTML, next to their CSS.
It has to be a small vanilla-JS bundle in a shadow DOM. Blazor WebAssembly would mean a
multi-megabyte download on a customer's homepage, so it is out.

That one constraint decides the rest. Because the widget cannot be served from our own
rendered pages, the backend has to be an API with a real HTTP contract that a third-party
origin can call. The admin dashboard then has a free choice of technology, since only the
business's own staff ever load it.

## Decisions

### Blazor Server for the dashboard

One language across dashboard and backend, and no second build pipeline to maintain. Live
calendar updates come over the SignalR circuit that is already there.

The cost is a persistent connection per signed-in user. Fine for a dashboard used by a few
staff per business. Not fine for the widget, which is why the widget is separate.

### PostgreSQL

Chosen for `EXCLUDE USING gist`. Stopping two customers from taking the same slot is the
one genuinely hard correctness problem here, and Postgres can hold that rule in the table:

```sql
EXCLUDE USING gist (
    "ResourceId" WITH =,
    tstzrange("BlockedStartUtc", "BlockedEndUtc", '[)') WITH &&
) WHERE ("Status" = ANY (ARRAY[0, 1, 4]))
```

SQL Server has nothing equivalent. The same guarantee there means serializable
transactions or application locks, hand-written and re-tested under load. Postgres also
costs less to host: Neon, Supabase, Railway and Azure Flexible Server all have a usable
free tier.

### ASP.NET Core Identity

Self-hosted, with no per-user fee as the tenant count grows, and full control of the
sign-up flow. Sign-up is the first thing a customer sees, so it matters that we can shape
it.

What we take on in exchange: password reset, email deliverability and lockout policy are
ours to get right. A managed provider (Clerk, Auth0, Entra) stays available if a customer
ever needs enterprise SSO.

Only the storage side exists so far. The extras the .NET template ships with are listed
under "Left out for now".

### Modular monolith, vertical slices

One deployable, organised by feature instead of by technical layer. Changing how
availability is computed touches one folder instead of four projects.

```
src/
  PlugPlay.Domain/          entities and scheduling rules, zero package references
  PlugPlay.Infrastructure/  EF Core, Identity storage, migrations
  PlugPlay.Api/             Features/{Availability,Booking,Tenancy}
tests/
  PlugPlay.Domain.Tests/    unit tests, no database
  PlugPlay.Api.Tests/       endpoint tests against a real Postgres container
```

`PlugPlay.Domain` has no package references at all. The availability rules are the part
most likely to be wrong and the most expensive to debug once live, so they stay testable
without a database, a host or a clock.

Microservices were considered and rejected. The operational cost is not worth paying
before the first customer, and these module boundaries would allow an extraction later if
one were ever needed.

### Minimal APIs, not controllers

Controllers would be the more conventional choice and would work fine. Three things
decided it the other way here.

The architecture is organised by feature, not by layer. A `BookingsController` holding
create-and-cancel, next to an `AvailabilityController`, groups code by technical shape
again, which is the thing the project structure was chosen to avoid. With an endpoint per
file, the route, the handler, the request and the response for one use case sit together,
and a change to how booking works touches one file.

The widget key check is a group concern, and groups are what minimal APIs are good at.
`MapGroup("/v1/public").AddEndpointFilter<WidgetKeyFilter>()` applies it to every endpoint
inside and is visible on the line that creates the group. The two groups differ in exactly
one respect, which credential they accept, and that difference is readable in four lines.
The controller equivalent is a filter attribute plus a convention for where it is applied.

The usual argument for controllers is `[ApiController]`'s automatic model validation,
which is a real advantage over hand-written checks. .NET 10 closed that gap:
`AddValidation()` gives minimal APIs the same DataAnnotations-driven 400 with field
errors, so `CreateBookingRequest` carries `[Required]` and `[EmailAddress]` and the
handler is left with the rules an attribute cannot express, such as whether the slot is
free.

What minimal APIs cost, and how it is paid: controllers are discovered automatically,
whereas endpoints have to be registered somewhere. Left alone that turns `Program` into a
list of every route in the system. Each area therefore exposes one extension
(`MapPublicApi`, `MapHealthEndpoints`), so `Program` names areas and the routes stay in
the feature folders.

One thing attributes still do better: a value type cannot be checked for absence, so an
omitted `start` arrives as `default` and needs an explicit guard. Worth knowing rather
than worth switching for.

### Shared database, fail-closed tenant filters

Every tenant-scoped entity implements `ITenantScoped`. `AppDbContext` attaches a
`TenantId` filter to all of them by reflection, so a new table cannot quietly miss one.

With no tenant resolved, the filter compares against `NULL` and matches no rows. A handler
that forgets to set a tenant returns an empty list. It does not return another business's
diary. Anything that legitimately crosses tenants, such as sign-up or a background job,
has to say so with `IgnoreQueryFilters()`.

Database-per-tenant was rejected because it makes migrations and the free tier painful. It
stays an option for a customer with a contractual isolation requirement.

Be clear about what this is and is not. The database enforces nothing: every tenant shares
the same tables under the same role, there is no row level security, and no policy would
stop a stray `IgnoreQueryFilters()` or a hand-written `SELECT` from returning everything.
The separation is one query filter in application code.

Three things keep that honest. The filter is attached by reflection to every entity
implementing `ITenantScoped`, so a new table cannot quietly miss it. It fails closed, so a
forgotten tenant yields nothing instead of everything. And `TenantIsolationTests` seeds a
second business and asserts, from both sides, that neither can see the other, with each
assertion paired with a check that the other tenant's rows really are in the table. An
isolation test against an empty database passes for the wrong reason.

The failure mode left open is a new entity that forgets `ITenantScoped` entirely. It then
gets no filter and is silently global.

Moving enforcement into Postgres means row level security with a policy per table and
`SET LOCAL app.tenant_id` per transaction. Two details make it more than a one-liner: the
application currently connects as a superuser, and superusers bypass RLS outright; it also
owns the tables, and owners bypass RLS unless the policy is declared `FORCE`. Doing it
properly means a separate, unprivileged application role, which belongs with phase 8.

### Instants, not local times

Every stored timestamp is UTC (`timestamptz`). Each tenant stores an IANA zone id such as
`Europe/Amsterdam`, and opening hours are wall-clock times read in that zone.

Storing a fixed UTC offset per tenant is the usual mistake. An offset cannot express "we
open at 09:00" on both sides of a daylight-saving change. `TimeZoneExtensions` handles the
two difficult cases: wall-clock times that never happen in spring, and times that happen
twice in autumn. Both have tests.

### .NET 11

Current release, matching the EF Core 11 and Npgsql 11 packages. It is an STS release
supported to May 2028. Moving to .NET 12 (LTS, November 2027) is planned and will be cheap
on a codebase this young. The SDK is pinned in `global.json`, the EF tool in
`dotnet-tools.json`.

## Schema

Eight application tables, plus the seven standard ASP.NET Identity ones.

| Table | Holds |
|---|---|
| `Tenants` | One business. Name, slug, IANA time zone. |
| `TenantMembers` | Which users administer which business, and in what role. A user can belong to more than one. |
| `Services` | A bookable service: duration, plus prep and teardown buffers. |
| `Resources` | A member of staff who takes bookings. |
| `OpeningHours` | Recurring weekly windows in local time. A split day is two rows, so lunch closures need no special case. |
| `TimeOff` | One-off closures that override opening hours. |
| `Bookings` | The appointment, plus the wider blocked window including buffers. |
| `WidgetKeys` | Publishable keys and the origins each is allowed on. Public by design: the key ships in the page source of every site running the widget. |

Buffers are copied onto the booking instead of being read from the service. Editing a service's
buffer later must not retroactively invalidate appointments already in the diary.

`AppDbContext` declares no `DbSet` properties. Entity types reach the model through
`ApplyConfigurationsFromAssembly`, callers use `Set<T>()`, and adding a table means adding
one configuration class. Table names are pinned with `ToTable` in those configurations
instead of being inherited from property names on the context, so the schema does not move when
the context changes shape, and the hand-written constraint SQL keeps matching.

## Phases

Phase 4 was the target for the first working version: a real booking taken from a plain
HTML page. That works, and is covered by a browser suite rather than by having been seen to
work once.

There is a one-page visual of this schedule at
<https://claude.ai/artifact/XYHfx5KwL629UwuPwmVi5t>. It carries no detail of its own and
exists only to show where the work stands at a glance. Its source is
[`roadmap.html`](roadmap.html) in this folder, so editing it is an ordinary repository
change, not something only the person who first published it can do.

**Keep it in step with this table.** Whenever a phase changes state here, update the
artifact in the same change, and whenever something moves into or out of "Left out for
now", move its chip too. A roadmap picture that disagrees with the plan is worse than no
picture, because it is the one people look at first and the one nobody thinks to check.

| # | Phase | State |
|---|---|---|
| 1 | Foundation | Done |
| 2 | Data model and availability engine | Done |
| 3 | Booking API | Done |
| 4 | Embeddable widget | Done |
| 5 | The demo site, and preview | Done |
| 6 | Dashboard and onboarding | Planned |
| 7 | Google / Microsoft / ICS sync | Planned |
| 8 | Billing, observability, CI/CD | Planned |

### Phase 3, booking API

Built. Four endpoints across two surfaces, split by which credential they accept.

`/v1/public`, behind the widget key:

- `GET /availability`, slot list for a service over a date range, capped at 62 days.
- `POST /bookings`, which re-runs availability as a courtesy check and turns Postgres
  `23P01` into 409 "that slot has just gone".

`/v1/manage`, behind the manage token in the path, because a link in an inbox is not
opened from a page running the widget:

- `GET /bookings/{manageToken}`.
- `DELETE /bookings/{manageToken}`, which flips the status and keeps the row.

The two live under different prefixes so that prefix, route group and credential line up.
They were both under `/v1/public` to begin with, told apart by group alone, which left
`POST /v1/public/bookings` needing a key while `DELETE /v1/public/bookings/{token}` did
not, with nothing in the URL to say so. The prefix is the only part of a request a reader
sees before making it, so it is the right place for that boundary. `PublicApi.ManagePrefix`
is a constant because phase 6 has to build the same link into an email.

The key carries an origin allow-list and a per-key rate limit. The allow-list stops a key
lifted from one salon's page source being embedded on another site; it does not stop a
script calling the API with no `Origin` header at all, and is not meant to. Rate limiting
and the key's low privilege bound the rest.

Bookings are created `Confirmed`, because nothing sends mail yet. Phase 6 adds the
confirmation email and `Pending` becomes the state a booking waits in for it. Phase 5 shows
a booking without one: the widget's manage link is what the customer leaves with until
then.

Reschedule is deliberately not here. Cancel-and-rebook covers it for now, and the open
question below has to be settled before a real reschedule endpoint is worth writing.

Eighteen integration tests run against a Postgres container started per run, applying the
real migrations so the exclusion constraint is present. One fires eight concurrent
bookings at a single slot and asserts exactly one winner, seven clean 409s and no 5xx.

### Phase 4, widget

Built, apart from the two gaps listed at the end of this section.

A custom element in a shadow DOM, bundled by Vite into one classic script with no runtime
dependencies. 18 kB raw, 5.9 kB gzipped against a 20 kB gzipped budget. Install is the
single tag:

```html
<script src=".../w.js" data-key="pk_live_..." async></script>
```

`data-mode` chooses the presentation, and both are built:

- `inline` inserts the panel after the script tag, so it sits in the page.
- `modal` renders a button that opens a native `<dialog>` with `showModal()`. The platform
  then supplies the focus trap, Escape to close, inertness of the page behind and the
  backdrop. Hand-building those is a lot of code, and getting any one wrong strands a
  keyboard user inside somebody else's website.

Flow is service, day, time, details, confirmation. There is no staff picker: the API
assigns whoever is free, and a salon with a single service skips the first screen.

Two decisions worth keeping:

The widget does no time-zone arithmetic. The API answers in the salon's own offset, so the
date is the first ten characters of a slot and the time is the next five. Week navigation
does its date arithmetic in UTC on plain date strings, because adding a day to a local
`Date` lands on the wrong day across a daylight-saving boundary.

Theming goes through CSS custom properties, the only thing that crosses the shadow
boundary. A host sets `--pp-accent`, `--pp-font`, `--pp-radius` and friends on any
ancestor. Declaring defaults directly on `:host` looks right and is wrong: a property set
on an element beats one inherited from its ancestors, so the page could never win. Each
public name is read into a private one with a fallback, which keeps the public names
unset. This was found by running it, not by reading it.

Two prerequisites the API needed first, both found by asking what the widget would call:

- `GET /v1/public/services`. Availability takes a service id, so without a list the widget
  has nothing to open with. Phase 3 never needed it because its tests knew the id.
- A development seeder, because a clean checkout had a correct schema and nothing in it.

`demo/index.html` is a harness: a blank page with a script tag, for developing against. It
is not the salon site in phase 5 and should not stand in for it.

**Closed since.** Both of the things this phase left open are done.

`tests/PlugPlay.Widget.E2E` drives the widget in Chromium against the real API and a real
database: service, day, time, details, confirmation, and then the manage link, because the
confirmation screen saying a booking exists is not the same as one existing. Five specs,
and the suite brings up its own stack rather than expecting a developer to have followed
the quickstart first. Fixtures were considered and rejected: intercepting the three
endpoints would prove the element's state machine works, which it could do while the API
answers something else entirely.

The seeder now creates time off, in both shapes the availability query branches on: the
whole salon shut for a day, and each chair out for one afternoon. Both dates are relative
to the day the seed runs, since the widget only shows seven days from today and a fixed
Christmas would be invisible for eleven months of the year.

One thing surfaced in the doing. A single chair being away changes no answer the public
endpoint gives, because any resource can perform any service and the other chair covers
those hours. So the per-resource rows are seeded on the same afternoon as each other, or
they would exercise the branch and leave nothing to see. A service only one person performs
would be the real fix, and there is no way to express that yet.

### Phase 5, the demo site, and preview

Two halves of one thing: showing that the widget works on somebody else's website.

- A demo site: a page that looks like a real hairdresser's website, with the widget
  installed the way a customer would install it. Showing the product in a plausible context
  rather than on a blank page, which is also the only honest way to find out whether the
  widget really does inherit a host site's look. The phase 4 harness does not cover this
  and should not be allowed to stand in for it.
- Preview: a public page that takes any URL and shows the widget on that site. No sign-in,
  because the question it answers is the one somebody has before they have an account.

Ahead of the dashboard, and deliberately. Neither half needs it: the demo site is a static
page carrying a script tag, preview is a public page, and both authenticate with a seeded
publishable key. What they do between them is demonstrate the product end to end, from a
stranger pointing at their own site to a booking taken on a page that looks like a real
business. The dashboard is how an owner runs the business afterwards, which matters more in
the long run and demonstrates nothing until there is something to run.

**Built so far.** `src/PlugPlay.DemoSite` is one application serving both halves, on
`http://localhost:5090`. The salon page carries two literal script tags, a modal opener in
the masthead and an inline panel in the booking section, and themes the inline one through
all ten `--pp-*` custom properties into a warm brown that looks nothing like the widget's
own slate. Preview takes a URL, screenshots it headlessly and runs the real widget over the
image.

The key is substituted into both pages server-side from `appsettings.Local.json`, which is
not checked in and is watched for changes, so reseeding does not also mean restarting. The
alternative was the harness trick of assembling the script tag in JavaScript, which works
and would have meant the demo site never showing what a salon actually pastes.

**Screenshot, not rehosting.** Settled before the work started. Fetching the page and
rehosting it from our origin is interactive and is also a small browser to maintain: a
client-rendered site comes back blank, the site's own API calls fail CORS from our origin,
and its content security policy refuses our script. A screenshot was taken by a browser
that really visited the page, so it is right whatever the page is built with. What it
cannot do is scroll or be clicked behind the widget, which the page says rather than
leaving someone to find out. Framing the target was never a candidate: `X-Frame-Options`
and `frame-ancestors` refuse most sites, and the same origin policy stops a parent page
injecting into the frame on the rest.

**The origin check turned out not to be a problem**, which an earlier draft of this plan
got wrong. That draft assumed preview would show the visitor's own salon, which needs an
account they do not have yet. A public preview can only show the seeded demo salon, so the
only origin involved is the demo site's own, and it goes in the seeded key's allow-list
like the harness ports already do. No preview-scoped key, and nothing weakened.

**Fetching a URL a stranger typed is still the sharp edge.** `TargetUrl` resolves the host
and refuses the answer unless every address it gets back is routable on the public
internet: loopback, RFC 1918, carrier-grade NAT, link-local and the cloud metadata endpoint
at `169.254.169.254` among them. Checking the hostname alone would not do, because a name
resolves to whatever its owner wants, including `127.0.0.1`. Redirects are checked again
inside the browser through a route handler, since a redirect is a second URL that the first
check never saw. `tests/PlugPlay.DemoSite.Tests` is 55 cases over that, including the
addresses either side of each private block.

**Theming, which the screenshot cannot give you.** The widget cannot inherit anything from
the page behind it, because that page is a picture: no DOM, no stylesheet. So the browser
that takes the screenshot also reads the page's computed styles while it is standing
there, and the preview offers what it found as a suggestion with a button rather than
applying it. Reading the live DOM rather than parsing CSS is the whole trick: by then the
stylesheets are fetched, the custom properties resolved and any client-side rendering
finished.

The accent is the guess in it. Nothing in markup says "this is our brand colour", so it
counts the background colours of things that look like buttons, throws away the greys and
near-whites every page is full of, and takes the most popular of what is left. It reads
GitHub as `#08872b` and a Haarlem barber as `#1032cf`, which are both right. It will
sometimes be wrong, which is why it suggests rather than applies.

**What it does not do.** None of these are unfinished work; they are where the approach
stops.

Preview shows the demo salon's services rather than the visitor's own, which is the only
thing it can do before accounts exist. The capture is desktop width: a phone preview is a
second capture at a second viewport and nobody has asked for one. Pages are cut at 4000px,
which is about two screens past where the widget sits. A cookie banner on the target site
is photographed along with everything else, and there is no general way to dismiss one.

The theme read is a set of heuristics over a stranger's markup and will sometimes be
wrong. That is why the controls sit next to it, and why the CSS it produces is shown
rather than hidden: the output of a guess should be editable.

### Phase 6, dashboard and onboarding

- Sign-up creates the tenant, the owner's membership and a test publishable key in one
  transaction.
- Guided setup: business details, opening hours, services, then copy the snippet.
- Day and week calendar, manual booking entry, booking detail, cancellation.
- Transactional email for confirmation, reminder and cancellation, via Postmark or SES.

### Phase 7, calendar sync

- Google Calendar and Microsoft Graph OAuth, refresh tokens encrypted at rest.
- Import external events as busy time, export bookings as events.
- Incremental sync with `syncToken` and `deltaLink`, push notification channels, a renewal
  job, polling as the fallback.
- Authenticated read-only ICS feed for every other calendar client.

### Phase 8, production

- Stripe billing, plan limits, hosted booking page at `/book/{slug}`.
- OpenTelemetry traces and metrics, structured logs, health checks.
- CI running build, tests and a migration check, then deploy to a container host.
- Backup and restore rehearsal, GDPR export and deletion.

## Left out for now

Each of these was built or scaffolded and then removed again. They are all reasonable, and
none of them is needed to take a booking. Anything that lands has to be reviewed, tested
and kept working, so they wait until there is a reason.

| Left out | Why it was cut | Comes back at |
|---|---|---|
| Two-factor auth, authenticator apps, recovery codes | Template default, not asked for | Phase 8, or sooner on request |
| Passkeys / WebAuthn | Needs the Identity v3 schema, so it is a migration | After phase 8 |
| External login providers | Belongs with the sign-up flow | Phase 6 |
| Personal data download and delete pages | Belongs with the rest of GDPR | Phase 8 |
| `CalendarConnection` table, external event ids | Phase 7 work sitting in the phase 2 schema | Phase 7 |
| Group bookings (`Capacity`, `SeatIndex`) | A second concept in the overlap constraint, for a case no customer has | When a customer runs classes |
| Staff-to-service matrix, rooms and equipment as resources | A single-location salon needs neither | When a tenant has either |
| Billing plan on the tenant | No billing yet | Phase 8 |
| Service prices and currency | This takes reservations; money is not part of it | Only if a customer needs it |
| Blazor dashboard project | Phase 6 work. `dotnet new blazor` regenerates the shell | Phase 6 |

## Open questions

These need an answer before the phase that depends on them.

1. Reschedule, phase 6. Does moving a booking keep its id and manage token, or cancel and
   recreate? This decides what the customer's emailed link resolves to afterwards. Phase 3
   ships cancel only and phase 4 did not revisit it, so the question is still open.
2. Widget versioning, phase 8. Is `w.js` evergreen, so fixes are instant but a bad release
   breaks live sites, or pinned per tenant, which is safe but leaves old versions running
   forever? Phase 4 ships the bundle without answering this, because nothing is hosted on
   a CDN yet. It has to be settled before the first customer installs the tag.
3. Sync conflicts, phase 7. If an owner drags a booking to a new time inside Google
   Calendar, do we follow it or put it back?
4. Data residency, phase 8. EU-only hosting is likely needed. Worth settling before picking
   a region and a mail provider.

Question 5, how preview is built, was answered when phase 5 started: a screenshot with the
real widget over it. The reasoning is in the phase 5 section rather than here, because it
is a decision now and not a question.

## Running it

```bash
docker compose up -d                                     # Postgres :5432, Mailpit :8025
dotnet tool restore                                      # the EF CLI, pinned in .config
dotnet dotnet-ef database update --project src/PlugPlay.Infrastructure
dotnet run --project src/PlugPlay.Api -- --seed          # one salon, prints its key
dotnet test
dotnet run --project src/PlugPlay.Api --urls http://localhost:5080
```

Or the whole thing in containers, which is what `docs/WALKTHROUGH.md` walks through:

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml up -d --build
```

Widget:

```bash
npm --prefix src/PlugPlay.Widget ci
npm --prefix src/PlugPlay.Widget run dev                 # harness on :5173
```

Needs the .NET 11 SDK, Node 22 or later, and a running Docker daemon.

`dotnet tool restore` is easy to leave out of instructions and then everything fails at
the first `dotnet dotnet-ef` with a message about an unknown command. `dotnet restore`
does not cover local tools.

Nothing is tied to one operating system. Time zones are IANA ids, which .NET resolves
everywhere, so no Windows-only id such as `W. Europe Standard Time` appears. Both images
publish `linux/arm64`, so Apple Silicon runs them natively.
