# Walking through it

Ten minutes, in containers, from nothing. What to look at, in what order, and what is
deliberately not there yet.

Docker is the only prerequisite. The ports used are 5080, 5090, 5432, 8025 and 1025; if
something of yours already holds one, stop it first or the stack will not start. Preview
needs outbound internet, since it visits real websites.

## Start it

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml up -d --build
```

In Visual Studio, set `docker-compose` as the startup project and press F5 instead. It
runs the same two files and opens the salon site.

First run pulls a browser image for the preview tool and takes a few minutes. After that
it is seconds. Check it came up:

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml logs seed
```

Both `-f` flags every time: `seed` lives in the second file, and plain
`docker compose logs seed` answers that it has no such service.

Expect three lines: the publishable key, a closed date and a shortened date. Those two
dates are computed from the day you ran it, and both matter later.

Nothing is running on your machine outside Docker. If you already had the API or the demo
site running locally, stop them first; they want the same ports.

## 1. The salon site

<http://localhost:5090>

A fictional hairdresser in Haarlem. Serif headings, warm brown, its own stylesheet. The
point is that it looks nothing like the widget's own design, because that is the only
honest way to find out whether the widget takes on a host site's look.

Two things on this page are the widget, loaded from one `<script>` tag each, exactly as a
salon would paste them:

- **Book now**, top right, which opens it in a dialog.
- The panel under **Book a chair**, inline in the page.

View source. Both tags are literal, with the key in them. The page does not build them in
JavaScript, which it easily could, because then the demo would not be showing you what a
salon actually pastes.

Worth knowing: until this page existed, the second widget on a page never appeared. Each
tag evaluates the bundle again and gets its own element class, only the first is
registered, and constructing the second threw a console error nobody saw. The page looked
completely fine with one widget silently missing.

## 2. Take a booking

In the inline panel, pick **Cut and blow-dry**, then look at the week strip before
clicking anything.

- One day shows an em dash and cannot be clicked. That is the closed date the seeder
  printed: a shop-wide closure, which is time off with no staff member attached.
- One day shows a noticeably smaller number than its neighbours, around 13 against 28.
  That is the shortened date: both chairs are out from 13:30, so the morning is bookable
  and the afternoon is not. Click it and the times stop at 12:00.
- Sunday shows an em dash too, but for an ordinary reason: no opening hours.
- Saturday is slightly short, because the salon shuts at 16:00 rather than 17:30.

Pick any open day, pick a time, fill the form in and confirm.

You get a confirmation with a **manage link**. Open it. It returns JSON, not a page: the
customer-facing booking management screen is not built. That link is the only handle a
customer without an account has, and it is what phase 6 will send in an email.

No email arrives. Mailpit at <http://localhost:8025> is in the stack and will stay empty.
Transactional email is phase 6 and deliberately out of phase 5.

## 3. Book the same slot twice

Worth doing once, because it is the one piece of correctness that is not in application
code.

Open the salon page in two tabs. Walk both to the same service, the same day and the same
time. Confirm in one, then confirm in the other.

The second gets "that slot has just gone". There is an availability check before the
insert, and it is a courtesy; what actually refuses is a Postgres exclusion constraint,
which the API turns into a 409. Two customers racing cannot both get the chair even if
the check passes for both.

## 4. Preview on any site

<http://localhost:5090/preview>

Put in a real public URL. Your own site, your employer's, anything.

A few seconds later you get the real widget running over a picture of that page, already
wearing that page's colours.

**The theme is read, not guessed from the image.** The browser that takes the screenshot
is standing on the live page, so while it is there it reads the real computed styles:
what colour the site paints its buttons, how round they are, what it sets as its body
font. Reading the rendered page rather than parsing its CSS is the whole trick, because by
then the stylesheets are fetched, the custom properties resolved and any client-side
rendering finished.

The accent is the one real guess. Nothing in markup says "this is our brand colour", so it
counts the backgrounds of things that look like buttons, throws away the greys and
near-whites every page is full of, and takes the most popular survivor. It reads GitHub as
`#08872b` and a Haarlem barber as `#1032cf`, which are both right, and it will sometimes
be wrong, which is why the controls underneath let you change any of it and why the CSS it
produces is shown rather than hidden.

Things to try:

- **A client-rendered site.** It works, because the screenshot was taken by a browser that
  ran the JavaScript. Fetching the HTML and re-serving it from our origin, which is the
  other way to build this, returns a blank page for these.
- **Make it yours.** Change the accent, corners, typeface or surface and watch the widget
  follow. The controls sit above the picture because the widget sits at the top of it.
  "Use the plain look" goes back to how the widget ships.
- **Left, Centre, Right.** The widget is live, not part of the image. Click through the
  booking flow on top of someone else's homepage.
- **`http://169.254.169.254/`.** Refused, in plain words. So are `localhost`, `10.x`,
  `192.168.x` and anything else that only resolves inside a network. Preview opens a URL a
  stranger typed, from inside our server, so every resolved address is checked, and
  redirects are checked again because a redirect is a second URL the first check never
  saw. `tests/PlugPlay.DemoSite.Tests` is 55 cases over exactly this.
- **A site behind Cloudflare's challenge page.** You get a picture of the challenge page.
  That is honest, and there is no general way around it.

What preview cannot do: scroll, or be clicked behind the widget. It is a picture. The page
says so rather than letting you find out. It also shows the demo salon's services rather
than yours, because you do not have an account yet; accounts are phase 6. Capture is
limited to ten a minute per address, which is the other thing you will notice if you try
to break it.

## 5. Where the data is

```bash
docker compose exec postgres psql -U plugplay -d plugplay -c '\dt'
docker compose exec postgres psql -U plugplay -d plugplay \
  -c 'select "StartUtc", "EndUtc", "Reason", "ResourceId" from "TimeOff";'
```

Three rows: one shop-wide closure with a null resource, and one per chair for the
shortened afternoon. Eight application tables in all, plus the seven ASP.NET Identity
ones that nothing uses yet.

## Stop it

```bash
docker compose -f docker-compose.yml -f docker-compose.demo.yml down -v
```

`-v` drops the database too, so the next start seeds a fresh salon. Leave it off to keep
your bookings.

## What is not here

- **No dashboard.** No sign-up, no login, no diary, no settings. Phase 6.
- **No email.** Bookings are created `Confirmed` because nothing sends mail yet.
- **No calendar sync.** Phase 7.
- **No billing, no hosted booking page, no CI.** Phase 8.
- **Reschedule.** Cancel and rebook covers it; the open question in the plan has to be
  settled before a real endpoint is worth writing.

[`IMPLEMENTATION_PLAN.md`](IMPLEMENTATION_PLAN.md) has the reasoning for all of it, and
the questions still open.
