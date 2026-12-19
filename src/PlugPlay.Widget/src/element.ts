import styles from './styles.css?inline';
import { Api, ApiError } from './api';
import type { Availability, CreatedBooking, Service, Slot } from './api';
import type { WidgetConfig } from './config';

type Step = 'service' | 'day' | 'time' | 'details' | 'done';

const STEPS: readonly Step[] = ['service', 'day', 'time', 'details'];

/** Days shown at once in the day strip. */
const WEEK = 7;

export class BookingElement extends HTMLElement {
  private readonly root = this.attachShadow({ mode: 'open' });
  private api!: Api;
  private config!: WidgetConfig;

  private step: Step = 'service';
  private services: Service[] = [];
  private service: Service | null = null;
  private weekStart = localToday();
  private availability: Availability | null = null;
  private date: string | null = null;
  private chosenSlot: Slot | null = null;
  private booking: CreatedBooking | null = null;

  private busy = false;
  private error = '';
  private fieldErrors: Record<string, string> = {};

  /** Abandons an in-flight request when the customer moves on before it lands. */
  private inflight: AbortController | null = null;

  configure(config: WidgetConfig): void {
    this.config = config;
    this.api = new Api(config);
  }

  connectedCallback(): void {
    const sheet = document.createElement('style');
    sheet.textContent = styles;
    this.root.append(sheet);

    const host = document.createElement('div');
    host.className = 'panel';
    this.root.append(host);

    this.root.addEventListener('click', this.onClick);
    this.root.addEventListener('submit', this.onSubmit);

    void this.loadServices();
  }

  disconnectedCallback(): void {
    this.inflight?.abort();
  }

  /** True once a booking has been made, so a reopened dialog knows to start over. */
  get complete(): boolean {
    return this.step === 'done';
  }

  /** Puts the flow back to the beginning, for reopening a dialog after a booking. */
  reset(): void {
    this.step = 'service';
    this.service = null;
    this.availability = null;
    this.date = null;
    this.chosenSlot = null;
    this.booking = null;
    this.error = '';
    this.fieldErrors = {};
    this.weekStart = localToday();
    this.render();

    if (this.services.length === 0) {
      void this.loadServices();
    }
  }

  // ---- data ----------------------------------------------------------------------

  private async loadServices(): Promise<void> {
    await this.run(async (signal) => {
      const { services } = await this.api.services(signal);
      this.services = services;

      // A salon with exactly one service should not be asked to pick it.
      if (services.length === 1) {
        this.service = services[0]!;
        this.step = 'day';
        await this.loadWeek();
      }
    });
  }

  private async loadWeek(): Promise<void> {
    const service = this.service;

    if (!service) {
      return;
    }

    await this.run(async (signal) => {
      this.availability = await this.api.availability(
        service.id,
        this.weekStart,
        addDays(this.weekStart, WEEK - 1),
        signal,
      );
    });
  }

  /**
   * Runs one request at a time, keeping the busy flag, cancellation and error wording in
   * a single place so no step has to remember to do it.
   */
  private async run(work: (signal: AbortSignal) => Promise<void>): Promise<void> {
    this.inflight?.abort();
    const controller = new AbortController();
    this.inflight = controller;

    this.busy = true;
    this.error = '';
    this.render();

    try {
      await work(controller.signal);
    } catch (cause) {
      if (controller.signal.aborted) {
        return;
      }

      this.error =
        cause instanceof ApiError
          ? cause.message
          : 'Could not reach the booking service. Please try again.';
    } finally {
      if (!controller.signal.aborted) {
        this.busy = false;
        this.render();
      }
    }
  }

  // ---- events --------------------------------------------------------------------

  private readonly onClick = (event: Event): void => {
    const target = (event.target as HTMLElement | null)?.closest<HTMLElement>('[data-action]');

    if (!target) {
      return;
    }

    const { action, value } = target.dataset;

    switch (action) {
      case 'service':
        this.service = this.services.find((s) => s.id === value) ?? null;
        this.step = 'day';
        void this.loadWeek();
        break;

      case 'week':
        this.weekStart = addDays(this.weekStart, Number(value));
        void this.loadWeek();
        break;

      case 'day':
        this.date = value ?? null;
        this.step = 'time';
        this.render();
        break;

      case 'time':
        this.chosenSlot = this.slotsForDate().find((s) => s.start === value) ?? null;
        this.step = 'details';
        this.render();
        break;

      case 'back':
        this.goBack();
        break;

      case 'restart':
        this.reset();
        break;

      default:
        break;
    }
  };

  private readonly onSubmit = (event: Event): void => {
    event.preventDefault();

    const form = event.target as HTMLFormElement;
    const data = new FormData(form);
    const name = String(data.get('name') ?? '').trim();
    const email = String(data.get('email') ?? '').trim();

    this.fieldErrors = {};

    if (!name) {
      this.fieldErrors['name'] = 'Please tell us your name.';
    }

    // Deliberately permissive. The API validates properly; a widget that argues with a
    // real address because it does not match a clever pattern is worse than one that
    // lets the server decide.
    if (!email.includes('@')) {
      this.fieldErrors['email'] = 'Please enter an email address.';
    }

    if (Object.keys(this.fieldErrors).length > 0) {
      this.render();
      return;
    }

    const slot = this.chosenSlot;
    const service = this.service;

    if (!slot || !service) {
      return;
    }

    void this.run(async (signal) => {
      this.booking = await this.api.book(
        {
          serviceId: service.id,
          start: slot.start,
          customerName: name,
          customerEmail: email,
          customerPhone: String(data.get('phone') ?? '').trim() || undefined,
          notes: String(data.get('notes') ?? '').trim() || undefined,
        },
        signal,
      );
      this.step = 'done';
    });
  };

  private goBack(): void {
    this.error = '';

    switch (this.step) {
      case 'day':
        // Nothing to go back to when the salon offers a single service.
        this.step = this.services.length > 1 ? 'service' : 'day';
        break;
      case 'time':
        this.step = 'day';
        break;
      case 'details':
        this.step = 'time';
        break;
      default:
        break;
    }

    this.render();
  }

  // ---- rendering ------------------------------------------------------------------

  private slotsForDate(): Slot[] {
    return (this.availability?.slots ?? []).filter((s) => s.start.slice(0, 10) === this.date);
  }

  private render(): void {
    const panel = this.root.querySelector('.panel');

    if (!panel) {
      return;
    }

    panel.innerHTML = this.step === 'done' ? this.renderDone() : this.renderFlow();

    // Move focus to the new heading so a keyboard or screen-reader user is not left at
    // the top of the host page after each step.
    const heading = panel.querySelector<HTMLElement>('h2');
    if (heading && this.step !== 'service') {
      heading.focus();
    }
  }

  private renderFlow(): string {
    const body = (() => {
      switch (this.step) {
        case 'service':
          return this.renderServices();
        case 'day':
          return this.renderDays();
        case 'time':
          return this.renderTimes();
        case 'details':
          return this.renderDetails();
        default:
          return '';
      }
    })();

    return `
      ${this.renderSteps()}
      ${this.error ? `<p class="error" role="alert">${esc(this.error)}</p>` : ''}
      <div aria-live="polite">${body}</div>
    `;
  }

  private renderSteps(): string {
    const current = STEPS.indexOf(this.step);
    const items = STEPS.map((_, i) => {
      const state = i < current ? 'done' : i === current ? 'current' : 'todo';
      return `<li data-state="${state}"></li>`;
    }).join('');

    return `<ol class="steps" aria-hidden="true">${items}</ol>`;
  }

  private renderServices(): string {
    if (this.busy && this.services.length === 0) {
      return this.renderSkeleton('What would you like booked?');
    }

    if (this.services.length === 0) {
      return `
        <h2 tabindex="-1">Not taking bookings</h2>
        <p class="sub">This salon has not set up any services yet.</p>`;
    }

    const choices = this.services
      .map(
        (s) => `
        <button type="button" class="choice" data-action="service" data-value="${esc(s.id)}">
          <span class="swatch" style="background:${esc(s.color)}"></span>
          <span>
            <span class="name">${esc(s.name)}</span>
            ${s.description ? `<span class="desc">${esc(s.description)}</span>` : ''}
          </span>
          <span class="meta">${s.durationMinutes} min</span>
        </button>`,
      )
      .join('');

    return `
      <h2 tabindex="-1">What would you like booked?</h2>
      <p class="sub">Choose a service to see when we are free.</p>
      <div class="choices">${choices}</div>`;
  }

  private renderDays(): string {
    if (this.busy) {
      return this.renderSkeleton('Pick a day');
    }

    const counts = new Map<string, number>();
    for (const slot of this.availability?.slots ?? []) {
      const day = slot.start.slice(0, 10);
      counts.set(day, (counts.get(day) ?? 0) + 1);
    }

    const days = Array.from({ length: WEEK }, (_, i) => addDays(this.weekStart, i))
      .map((day) => {
        const count = counts.get(day) ?? 0;
        return `
          <button type="button" class="day" data-action="day" data-value="${day}"
                  ${count === 0 ? 'disabled' : ''}
                  aria-label="${esc(longDate(day))}${count === 0 ? ', no times available' : `, ${count} times available`}">
            <span class="dow">${esc(weekday(day))}</span>
            <span class="dom">${Number(day.slice(8, 10))}</span>
            <span class="count">${count === 0 ? '&mdash;' : count}</span>
          </button>`;
      })
      .join('');

    // Never offer to walk backwards past today: those slots cannot be booked anyway.
    const atStart = this.weekStart <= localToday();

    return `
      <h2 tabindex="-1">Pick a day</h2>
      <p class="sub">${esc(this.service?.name ?? '')}, ${this.service?.durationMinutes ?? 0} minutes.</p>
      <div class="week">
        <button type="button" class="icon" data-action="week" data-value="${-WEEK}"
                ${atStart ? 'disabled' : ''} aria-label="Previous week">&lsaquo;</button>
        <span class="range">${esc(rangeLabel(this.weekStart))}</span>
        <button type="button" class="icon" data-action="week" data-value="${WEEK}"
                aria-label="Next week">&rsaquo;</button>
      </div>
      <div class="days">${days}</div>
      ${this.services.length > 1 ? '<div class="actions"><button type="button" class="link" data-action="back">Change service</button></div>' : ''}`;
  }

  private renderTimes(): string {
    const slots = this.slotsForDate();

    const times = slots
      .map(
        (s) => `
        <button type="button" class="time" data-action="time" data-value="${esc(s.start)}">
          ${esc(s.start.slice(11, 16))}
        </button>`,
      )
      .join('');

    return `
      <h2 tabindex="-1">Pick a time</h2>
      <p class="sub">${esc(longDate(this.date ?? ''))}</p>
      ${slots.length > 0 ? `<div class="times">${times}</div>` : '<p class="note">No times left on this day.</p>'}
      <div class="actions"><button type="button" class="link" data-action="back">Choose another day</button></div>`;
  }

  private renderDetails(): string {
    const slot = this.chosenSlot;

    return `
      <h2 tabindex="-1">Your details</h2>
      ${this.renderSummary(slot?.start ?? '', slot?.end ?? '')}
      <form novalidate>
        ${this.renderField('name', 'Name', 'text', { required: true, autocomplete: 'name' })}
        ${this.renderField('email', 'Email', 'email', { required: true, autocomplete: 'email' })}
        ${this.renderField('phone', 'Phone (optional)', 'tel', { autocomplete: 'tel' })}
        <label class="field">
          <span>Anything we should know? (optional)</span>
          <textarea name="notes" maxlength="2000"></textarea>
        </label>
        <div class="actions">
          <button type="submit" class="primary" ${this.busy ? 'disabled' : ''}>
            ${this.busy ? 'Booking…' : 'Confirm booking'}
          </button>
          <button type="button" class="link" data-action="back">Change time</button>
        </div>
      </form>`;
  }

  private renderField(
    name: string,
    label: string,
    type: string,
    options: { required?: boolean; autocomplete?: string } = {},
  ): string {
    const error = this.fieldErrors[name];

    return `
      <label class="field">
        <span>${esc(label)}</span>
        <input name="${name}" type="${type}" maxlength="200"
               ${options.required ? 'required' : ''}
               ${options.autocomplete ? `autocomplete="${options.autocomplete}"` : ''}
               ${error ? 'aria-invalid="true"' : ''} />
        ${error ? `<span class="err">${esc(error)}</span>` : ''}
      </label>`;
  }

  private renderSummary(start: string, end: string): string {
    return `
      <div class="summary">
        <dl>
          <dt>Service</dt><dd>${esc(this.service?.name ?? '')}</dd>
          <dt>When</dt><dd>${esc(longDate(start.slice(0, 10)))}, ${esc(start.slice(11, 16))}&ndash;${esc(end.slice(11, 16))}</dd>
        </dl>
      </div>`;
  }

  private renderDone(): string {
    const booking = this.booking;

    if (!booking) {
      return '';
    }

    const manageUrl = `${this.config.apiBase}/v1/manage/bookings/${booking.manageToken}`;

    return `
      <h2 tabindex="-1">You are booked in</h2>
      <p class="sub">We have sent nothing yet &mdash; confirmation emails arrive in a later release.</p>
      <div class="summary">
        <dl>
          <dt>Service</dt><dd>${esc(booking.serviceName)}</dd>
          <dt>When</dt><dd>${esc(longDate(booking.start.slice(0, 10)))}, ${esc(booking.start.slice(11, 16))}</dd>
          <dt>With</dt><dd>${esc(booking.resourceName)}</dd>
        </dl>
      </div>
      <p class="note">Keep this link to check or cancel your appointment:</p>
      <p class="manage"><a href="${esc(manageUrl)}">${esc(manageUrl)}</a></p>
      <div class="actions">
        <button type="button" class="link" data-action="restart">Book another appointment</button>
      </div>`;
  }

  private renderSkeleton(heading: string): string {
    return `
      <h2 tabindex="-1">${esc(heading)}</h2>
      <p class="sub">Loading…</p>
      <div class="skeleton"></div>
      <div class="skeleton"></div>
      <div class="skeleton"></div>`;
  }
}

// ---- small helpers -----------------------------------------------------------------

/**
 * Everything interpolated into markup goes through here. The values come from the salon's
 * own records rather than from a stranger, but a service called `<script>` should render
 * as text either way.
 */
function esc(value: string): string {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

/** Today in the browser's own zone, as YYYY-MM-DD. */
function localToday(): string {
  const now = new Date();
  return [
    now.getFullYear(),
    String(now.getMonth() + 1).padStart(2, '0'),
    String(now.getDate()).padStart(2, '0'),
  ].join('-');
}

/**
 * Date arithmetic done in UTC on a plain date string. Adding days to a local Date can
 * land on the wrong day across a daylight-saving boundary, and the widget has no business
 * doing time-zone work when the API already answers in the salon's own offset.
 */
function addDays(date: string, days: number): string {
  const [y, m, d] = date.split('-').map(Number);
  return new Date(Date.UTC(y!, m! - 1, d! + days)).toISOString().slice(0, 10);
}

function asUtc(date: string): Date {
  const [y, m, d] = date.split('-').map(Number);
  return new Date(Date.UTC(y!, m! - 1, d!));
}

const weekdayFormat = new Intl.DateTimeFormat(undefined, { weekday: 'short', timeZone: 'UTC' });
const longFormat = new Intl.DateTimeFormat(undefined, {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  timeZone: 'UTC',
});
const rangeFormat = new Intl.DateTimeFormat(undefined, {
  day: 'numeric',
  month: 'short',
  timeZone: 'UTC',
});

function weekday(date: string): string {
  return weekdayFormat.format(asUtc(date));
}

function longDate(date: string): string {
  return date ? longFormat.format(asUtc(date)) : '';
}

function rangeLabel(start: string): string {
  return `${rangeFormat.format(asUtc(start))} – ${rangeFormat.format(asUtc(addDays(start, WEEK - 1)))}`;
}
