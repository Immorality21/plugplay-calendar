export type WidgetMode = 'inline' | 'modal';

export interface WidgetConfig {
  /** Publishable key, read from data-key on the script tag. */
  readonly key: string;
  /** Origin the API is served from, without a trailing slash. */
  readonly apiBase: string;
  readonly mode: WidgetMode;
  /** Text on the button that opens the dialog, in modal mode. */
  readonly label: string;
  /** The script tag itself. An inline widget is inserted directly after it. */
  readonly anchor: HTMLScriptElement;
}

export class ConfigError extends Error {}

/**
 * Reads configuration off the script tag that loaded us.
 *
 * `document.currentScript` is the reliable source while a classic script is executing,
 * including an async one. The fallback query exists because a host page might inject the
 * script through a tag manager, which can leave currentScript null.
 */
export function readConfig(): WidgetConfig {
  const anchor =
    (document.currentScript as HTMLScriptElement | null) ??
    document.querySelector<HTMLScriptElement>('script[data-key]');

  if (!anchor) {
    throw new ConfigError('Could not find the PlugPlay script tag.');
  }

  const key = anchor.dataset.key?.trim();

  if (!key) {
    throw new ConfigError('Missing data-key on the PlugPlay script tag.');
  }

  return {
    key,
    // Defaults to wherever the script came from, which in production is the API's own CDN
    // path. Development needs data-api, because the widget is served by Vite on one port
    // and the API answers on another.
    apiBase: (anchor.dataset.api ?? new URL(anchor.src, location.href).origin).replace(/\/+$/, ''),
    mode: anchor.dataset.mode === 'modal' ? 'modal' : 'inline',
    label: anchor.dataset.label?.trim() || 'Book an appointment',
    anchor,
  };
}
