namespace PlugPlay.DemoSite.Preview;

/// <summary>Theme values read off a real page, as the widget's own property names.</summary>
/// <remarks>
/// Every field is nullable because every one of them can fail to be found, and a guess
/// presented as a reading is worse than nothing. The page offers these as a suggestion
/// with a button rather than applying them, so a bad read is one click to ignore.
/// </remarks>
public sealed record SiteTheme(
    string? Accent,
    string? AccentText,
    string? Text,
    string? Muted,
    string? Surface,
    string? Sunk,
    string? Line,
    string? Radius,
    string? Font)
{
    public bool IsEmpty => Accent is null && Text is null && Surface is null && Font is null;

    /// <summary>Builds one from what the probe returned, treating empty as not found.</summary>
    public static SiteTheme From(IReadOnlyDictionary<string, string> probe)
    {
        ArgumentNullException.ThrowIfNull(probe);

        string? Value(string key) =>
            probe.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

        return new SiteTheme(
            Value("accent"),
            Value("accentText"),
            Value("text"),
            Value("muted"),
            Value("surface"),
            Value("sunk"),
            Value("line"),
            Value("radius"),
            Value("font"));
    }
}

/// <summary>The script that reads a page's design decisions out of its computed styles.</summary>
/// <remarks>
/// This runs inside the target page, in the same browser visit that takes the screenshot,
/// so it costs nothing extra and sees the site exactly as a visitor's browser rendered it:
/// a stylesheet fetched and parsed, custom properties resolved, client-side rendering
/// finished. Parsing the CSS ourselves would mean doing all of that again, worse.
/// <para>
/// It is a set of heuristics and will sometimes be wrong. The accent in particular is a
/// guess: there is no markup that says "this is our brand colour", so it looks for the
/// colour a site paints its buttons and takes the most popular one, ignoring the greys and
/// near-whites that every page is full of.
/// </para>
/// </remarks>
internal static class ThemeProbe
{
    public const string Script = """
      () => {
        const parse = (value) => {
          const match = /rgba?\(([^)]+)\)/.exec(value || '');
          if (!match) return null;
          const parts = match[1].split(',').map((n) => parseFloat(n));
          const [r, g, b, a = 1] = parts;
          // Anything mostly see-through tells us about the layer underneath, not this one.
          if (a < 0.6) return null;
          return [r, g, b];
        };

        const hex = (c) =>
          '#' + c.slice(0, 3).map((n) => Math.round(n).toString(16).padStart(2, '0')).join('');

        const luminance = (c) => {
          const f = (n) => {
            const v = n / 255;
            return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
          };
          return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]);
        };

        const saturation = (c) => {
          const max = Math.max(...c), min = Math.min(...c);
          return max === 0 ? 0 : (max - min) / max;
        };

        const mix = (a, b, amount) => a.map((n, i) => n + (b[i] - n) * amount);

        const body = getComputedStyle(document.body);
        const text = parse(body.color) ?? [17, 24, 39];
        const surface =
          parse(body.backgroundColor) ??
          parse(getComputedStyle(document.documentElement).backgroundColor) ??
          [255, 255, 255];

        // ---- Accent -----------------------------------------------------------------
        // The colour a site paints the thing it wants clicked. No markup declares this, so
        // the most popular saturated button background wins, and failing that a link.
        const clickable = document.querySelectorAll(
          'button, a[class*="btn"], a[class*="button"], .btn, .button, ' +
          'input[type="submit"], [role="button"], [class*="cta"]',
        );

        const tally = new Map();
        const radii = new Map();

        for (const el of clickable) {
          const box = el.getBoundingClientRect();
          if (box.width < 40 || box.height < 18) continue;

          const style = getComputedStyle(el);
          const background = parse(style.backgroundColor);

          if (background) {
            const light = luminance(background);
            // Near-white and near-black are the page, not the brand, and every site has
            // plenty of both.
            if (light < 0.9 && light > 0.02 && saturation(background) > 0.15) {
              const key = hex(background);
              tally.set(key, (tally.get(key) ?? 0) + 1);
            }
          }

          const radius = Math.round(parseFloat(style.borderTopLeftRadius) || 0);
          if (radius >= 0 && radius <= 40) {
            radii.set(radius, (radii.get(radius) ?? 0) + 1);
          }
        }

        const popular = (map) =>
          [...map.entries()].sort((a, b) => b[1] - a[1])[0]?.[0];

        let accent = popular(tally);

        if (!accent) {
          for (const link of document.querySelectorAll('a[href]')) {
            const colour = parse(getComputedStyle(link).color);
            if (colour && saturation(colour) > 0.2 && luminance(colour) < 0.75) {
              accent = hex(colour);
              break;
            }
          }
        }

        // ---- Lines ------------------------------------------------------------------
        let line = null;
        for (const el of document.querySelectorAll('input, textarea, table, td, hr, [class*="card"]')) {
          const style = getComputedStyle(el);
          if (parseFloat(style.borderTopWidth) > 0) {
            const colour = parse(style.borderTopColor);
            if (colour) { line = hex(colour); break; }
          }
        }

        // ---- Muted text -------------------------------------------------------------
        // Secondary text sits between the body colour and the background. Taking the
        // first colour that merely differs picks up headings and pure black just as
        // happily, and a "muted" darker than the text it is muted against is wrong.
        let muted = null;
        const textLight = luminance(text), surfaceLight = luminance(surface);

        for (const el of document.querySelectorAll('p, li, small, footer, figcaption, time')) {
          const colour = parse(getComputedStyle(el).color);
          if (!colour) continue;

          const light = luminance(colour);
          const between = surfaceLight > textLight
            ? light > textLight && light < surfaceLight
            : light < textLight && light > surfaceLight;

          if (between && Math.abs(light - textLight) > 0.02) { muted = hex(colour); break; }
        }

        const dark = luminance(surface) < 0.4;

        // Strings throughout, empty where nothing was found. Playwright's .NET value
        // converter builds the result with a parameterless constructor and plain
        // properties, so nulls and records do not survive the trip; the caller turns
        // empty back into "not found".
        return {
          accent: accent ?? '',
          accentText: accent
            ? (luminance(parse('rgb(' + [
                parseInt(accent.slice(1, 3), 16),
                parseInt(accent.slice(3, 5), 16),
                parseInt(accent.slice(5, 7), 16),
              ].join(',') + ')')) > 0.4 ? '#111827' : '#ffffff')
            : '',
          text: hex(text),
          muted: muted ?? hex(mix(text, surface, 0.45)),
          surface: hex(surface),
          sunk: hex(mix(surface, dark ? [255, 255, 255] : [0, 0, 0], 0.05)),
          line: line ?? hex(mix(surface, dark ? [255, 255, 255] : [0, 0, 0], 0.16)),
          radius: radii.size ? popular(radii) + 'px' : '',
          font: body.fontFamily || '',
        };
      }
      """;
}
