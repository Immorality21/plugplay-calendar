import type { WidgetConfig } from './config';

export interface Service {
  readonly id: string;
  readonly name: string;
  readonly description: string | null;
  readonly durationMinutes: number;
  readonly color: string;
}

export interface SlotResource {
  readonly id: string;
  readonly name: string;
}

export interface Slot {
  /**
   * ISO instant carrying the salon's own UTC offset, for example
   * `2026-03-02T09:00:00+01:00`. The API converts to the tenant's zone before replying,
   * which is why this widget does no time-zone arithmetic at all: the date and the time a
   * customer should see are already the first 10 and the 11th to 16th characters.
   */
  readonly start: string;
  readonly end: string;
  readonly resources: readonly SlotResource[];
}

export interface Availability {
  readonly timeZone: string;
  readonly slots: readonly Slot[];
}

export interface CreatedBooking {
  readonly id: string;
  readonly manageToken: string;
  readonly start: string;
  readonly end: string;
  readonly resourceName: string;
  readonly serviceName: string;
}

export interface BookingRequest {
  readonly serviceId: string;
  readonly start: string;
  readonly customerName: string;
  readonly customerEmail: string;
  readonly customerPhone?: string;
  readonly notes?: string;
}

/** An error the customer can be shown. `slotTaken` is the one worth wording carefully. */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
  ) {
    super(message);
  }

  /** 409: someone else committed this slot first, or it was never on offer. */
  get slotTaken(): boolean {
    return this.status === 409;
  }
}

export class Api {
  constructor(private readonly config: WidgetConfig) {}

  services(signal: AbortSignal): Promise<{ services: Service[] }> {
    return this.get('/v1/public/services', signal);
  }

  availability(serviceId: string, from: string, to: string, signal: AbortSignal): Promise<Availability> {
    const query = new URLSearchParams({ serviceId, from, to });
    return this.get(`/v1/public/availability?${query}`, signal);
  }

  async book(request: BookingRequest, signal: AbortSignal): Promise<CreatedBooking> {
    const response = await fetch(`${this.config.apiBase}/v1/public/bookings`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-PlugPlay-Key': this.config.key,
      },
      body: JSON.stringify(request),
      signal,
    });

    if (!response.ok) {
      throw await this.toError(response);
    }

    return (await response.json()) as CreatedBooking;
  }

  private async get<T>(path: string, signal: AbortSignal): Promise<T> {
    const response = await fetch(`${this.config.apiBase}${path}`, {
      headers: { 'X-PlugPlay-Key': this.config.key },
      signal,
    });

    if (!response.ok) {
      throw await this.toError(response);
    }

    return (await response.json()) as T;
  }

  /**
   * Turns a ProblemDetails body into something showable. The API's own wording is used
   * where it exists, because it is written for the customer: "that slot has just gone"
   * says more than any status code this widget could map.
   */
  private async toError(response: Response): Promise<ApiError> {
    let detail = '';

    try {
      const problem = (await response.json()) as { title?: string; detail?: string };
      detail = problem.detail || problem.title || '';
    } catch {
      // A proxy or an outage can return HTML, or nothing at all.
    }

    return new ApiError(detail || `Request failed (${response.status}).`, response.status);
  }
}
