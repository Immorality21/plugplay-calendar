import { expect, test } from '@playwright/test';

import { DEMO } from '../playwright.config';

/**
 * The phase 5 demo site, which is the first page to carry the built bundle rather than
 * Vite's module graph, and the first to carry two script tags.
 *
 * That second thing is why this file exists. The widget mounted only once per page until
 * phase 5 found it: each script tag evaluates the bundle again, each evaluation gets its
 * own element class, and only the first is the one the registry knows about, so
 * constructing the second threw and the second widget never appeared. Nothing caught it
 * because the harness can only ever carry one tag.
 */
test.describe('the demo site', () => {
  test('mounts a widget for every script tag on the page', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (error) => errors.push(error.message));

    await page.goto(DEMO);

    // Two tags, two widgets: the modal opener in the masthead and the panel in the
    // booking section. One of these is the regression.
    await expect(page.locator('plugplay-booking')).toHaveCount(2);

    // "Illegal constructor" is what the failure looked like, and it was only ever visible
    // in the console: the page itself rendered perfectly well with one widget missing.
    expect(errors).toEqual([]);
  });

  test('the inline widget reaches the salon\'s real availability', async ({ page }) => {
    await page.goto(DEMO);

    const panel = page.locator('#book plugplay-booking');

    await expect(panel.getByRole('heading', { name: 'What would you like booked?' })).toBeVisible();
    await panel.getByRole('button', { name: /Cut and blow-dry/ }).click();

    await expect(panel.getByRole('heading', { name: 'Pick a day' })).toBeVisible();

    // Days with times on them. A 403 from the origin allow-list renders an error here
    // instead, which is the thing most likely to break when the demo site moves ports.
    await expect(panel.locator('button.day:not([disabled])').first()).toBeVisible();
  });

  test('the masthead button opens the widget in a dialog', async ({ page }) => {
    await page.goto(DEMO);

    const dialog = page.locator('dialog.plugplay-dialog');
    await expect(dialog).toBeHidden();

    await page.getByRole('button', { name: 'Book now' }).click();

    await expect(dialog).toBeVisible();
    await expect(
      dialog.getByRole('heading', { name: 'What would you like booked?' }),
    ).toBeVisible();
  });

  test('the host page theme reaches through the shadow boundary', async ({ page }) => {
    await page.goto(DEMO);

    // The salon sets --pp-accent on the booking section, and the widget reads each public
    // name into a private one so a host value wins. Checking the computed value rather
    // than a screenshot: this is about inheritance working, not about how it looks.
    const accent = await page
      .locator('#book plugplay-booking')
      .evaluate((el) => getComputedStyle(el).getPropertyValue('--pp-accent').trim());

    expect(accent).toBe('#8a5a3c');
  });
});

test.describe('the preview tool', () => {
  test('renders with the widget ready and no capture yet', async ({ page }) => {
    await page.goto(`${DEMO}/preview`);

    await expect(page.getByRole('heading', { name: 'See the widget on your own site' })).toBeVisible();

    // The stage is hidden until something has been captured, but the widget inside it has
    // already mounted, so a preview does not then wait on a cold API call.
    await expect(page.locator('#stage')).toBeHidden();
    await expect(page.locator('plugplay-booking')).toHaveCount(1);
  });

  /**
   * The capture endpoint is not driven against a real website here. That would put the
   * public internet inside the suite, and someone else's homepage changing would turn into
   * a failure of ours. What is worth pinning down is the refusal, which is the part with
   * security consequences and the part that needs no network at all.
   */
  test('refuses to fetch an address that is not on the public internet', async ({ page, request }) => {
    for (const target of [
      'http://169.254.169.254/latest/meta-data/',
      'http://127.0.0.1:5080/openapi/v1.json',
      'http://192.168.1.1/',
    ]) {
      const response = await request.get(
        `${DEMO}/preview/capture?url=${encodeURIComponent(target)}`,
      );

      expect(response.status(), `should have refused ${target}`).toBe(400);
      expect((await response.json()).detail).toContain('not reachable from the public internet');
    }

    // And the page says so in its own words rather than failing silently.
    await page.goto(`${DEMO}/preview`);
    await page.fill('#url', 'http://169.254.169.254/');
    await page.click('#go');

    await expect(page.locator('#status')).toContainText('not reachable from the public internet');
  });
});
