import { expect, test } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';

import { harness, readSeed } from '../seed';

const seed = readSeed();

/**
 * The widget's shadow root is open, so Playwright's locators reach inside it without any
 * help. Going through the element rather than the page is still worth it: the harness page
 * has a form of its own, and getByRole on the page would find its Reload button alongside
 * the widget's.
 */
function widget(page: Page): Locator {
  return page.locator('plugplay-booking');
}

/** The first day in the strip with times on it, whichever day that turns out to be. */
function firstOpenDay(page: Page): Locator {
  return widget(page).locator('button.day:not([disabled])').first();
}

test.describe('the booking flow', () => {
  test('takes a booking from service through to a confirmation', async ({ page, request }) => {
    await page.goto(harness(seed));

    const panel = widget(page);

    await expect(panel.getByRole('heading', { name: 'What would you like booked?' })).toBeVisible();
    await panel.getByRole('button', { name: /Cut and blow-dry/ }).click();

    // The day heading carries the service through, which is the one piece of state a
    // customer can check without going back a step.
    await expect(panel.getByRole('heading', { name: 'Pick a day' })).toBeVisible();
    await expect(panel.getByText('Cut and blow-dry, 30 minutes.')).toBeVisible();

    const day = firstOpenDay(page);
    const chosenDate = await day.getAttribute('data-value');
    await day.click();

    await expect(panel.getByRole('heading', { name: 'Pick a time' })).toBeVisible();

    const slot = panel.locator('button.time').first();
    const chosenTime = (await slot.textContent())?.trim();
    await slot.click();

    // The summary is built from the slot in hand rather than refetched, so it is worth
    // asserting that it is the slot that was clicked.
    await expect(panel.getByRole('heading', { name: 'Your details' })).toBeVisible();
    await expect(panel.locator('.summary')).toContainText('Cut and blow-dry');
    await expect(panel.locator('.summary')).toContainText(chosenTime!);

    await panel.locator('input[name="name"]').fill('Willemijn de Vries');
    await panel.locator('input[name="email"]').fill(`e2e-${Date.now()}@example.test`);
    await panel.locator('input[name="phone"]').fill('+31 6 12345678');
    await panel.locator('textarea[name="notes"]').fill('Second time here.');

    await panel.getByRole('button', { name: 'Confirm booking' }).click();

    await expect(panel.getByRole('heading', { name: 'You are booked in' })).toBeVisible();
    await expect(panel.locator('.summary')).toContainText('Cut and blow-dry');
    await expect(panel.locator('.summary')).toContainText(chosenTime!);

    // Whichever of them the salon put on it, but it has to be one: an empty "With" would
    // mean the booking came back without its resource loaded.
    await expect(panel.locator('.summary')).toContainText(/Maria|Joran/);

    // The screen says a row was written. This is the part that checks one was. The manage
    // link is the only handle a customer without an account ever gets, so it had better
    // resolve to their appointment.
    const manageUrl = await panel.locator('.manage a').getAttribute('href');
    expect(manageUrl).toContain('/v1/manage/bookings/');

    const response = await request.get(manageUrl!);
    expect(response.ok()).toBeTruthy();

    const booking = (await response.json()) as {
      start: string;
      status: string;
      serviceName: string;
      customerName: string;
    };

    expect(booking.serviceName).toBe('Cut and blow-dry');
    expect(booking.customerName).toBe('Willemijn de Vries');
    expect(booking.start).toContain(chosenDate!);
    expect(booking.start).toContain(chosenTime!);
  });

  test('offers a way back out of every step', async ({ page }) => {
    await page.goto(harness(seed));

    const panel = widget(page);

    await panel.getByRole('button', { name: /Fringe trim/ }).click();
    await firstOpenDay(page).click();
    await panel.locator('button.time').first().click();

    await expect(panel.getByRole('heading', { name: 'Your details' })).toBeVisible();

    await panel.getByRole('button', { name: 'Change time' }).click();
    await expect(panel.getByRole('heading', { name: 'Pick a time' })).toBeVisible();

    await panel.getByRole('button', { name: 'Choose another day' }).click();
    await expect(panel.getByRole('heading', { name: 'Pick a day' })).toBeVisible();

    await panel.getByRole('button', { name: 'Change service' }).click();
    await expect(panel.getByRole('heading', { name: 'What would you like booked?' })).toBeVisible();
  });

  test('will not submit details it cannot use', async ({ page }) => {
    await page.goto(harness(seed));

    const panel = widget(page);

    await panel.getByRole('button', { name: /Fringe trim/ }).click();
    await firstOpenDay(page).click();
    await panel.locator('button.time').first().click();

    // The form carries novalidate, so this is the widget's own checking rather than the
    // browser's, and it has to mark the field as well as refuse the submit.
    await panel.locator('input[name="name"]').fill('Willemijn de Vries');
    await panel.locator('input[name="email"]').fill('not-an-email');
    await panel.getByRole('button', { name: 'Confirm booking' }).click();

    await expect(panel.getByRole('heading', { name: 'Your details' })).toBeVisible();
    await expect(panel.locator('input[name="email"]')).toHaveAttribute('aria-invalid', 'true');
  });
});

/**
 * Time off is the only thing that can take away a day opening hours said was open, and until
 * the seeder put rows in that table there was nothing on screen to look at. Both shapes are
 * covered here: the whole salon shut, and both chairs out for one afternoon.
 */
test.describe('time off', () => {
  test('a closed day cannot be picked, and says why', async ({ page }) => {
    await page.goto(harness(seed));

    const panel = widget(page);
    await panel.getByRole('button', { name: /Cut and blow-dry/ }).click();
    await expect(panel.getByRole('heading', { name: 'Pick a day' })).toBeVisible();

    const closed = panel.locator(`button.day[data-value="${seed.closedDate}"]`);

    await expect(closed).toBeVisible();
    await expect(closed).toBeDisabled();

    // The count renders as an em dash, which says nothing out loud. The label is where the
    // reason has to be.
    await expect(closed).toHaveAccessibleName(/no times available$/);
  });

  test('an afternoon off leaves the morning bookable', async ({ page }) => {
    await page.goto(harness(seed));

    const panel = widget(page);
    await panel.getByRole('button', { name: /Cut and blow-dry/ }).click();
    await expect(panel.getByRole('heading', { name: 'Pick a day' })).toBeVisible();

    const shortened = panel.locator(`button.day[data-value="${seed.shortenedDate}"]`);
    await expect(shortened).toBeEnabled();
    await shortened.click();

    await expect(panel.getByRole('heading', { name: 'Pick a time' })).toBeVisible();

    const offered = (await panel.locator('button.time').allTextContents()).map((t) => t.trim());

    expect(offered.length).toBeGreaterThan(0);

    // Both chairs are out from 13:30 and the salon shuts for lunch at 12:30, so every start
    // left on this day is a morning one. Compared as strings, which is what a zero-padded
    // 24-hour clock is for. Asserted as a list so a failure names the times that got
    // through rather than only the last one.
    expect(offered.filter((t) => t >= '13:00')).toEqual([]);
  });
});
