import { BookingElement } from './element';
import { ConfigError, readConfig } from './config';
import type { WidgetConfig } from './config';

const TAG = 'plugplay-booking';

/**
 * Entry point. Reads the script tag, defines the element once, and mounts it either in
 * place or behind a button.
 *
 * Config is read at execution time, not on DOMContentLoaded, because
 * `document.currentScript` is only meaningful while this script is running.
 */
function boot(): void {
  let config: WidgetConfig;

  try {
    config = readConfig();
  } catch (cause) {
    // A misconfigured snippet is the installer's problem, not the visitor's: say so in
    // the console and leave the page alone instead of rendering a broken box.
    console.error(
      cause instanceof ConfigError ? `[PlugPlay] ${cause.message}` : '[PlugPlay] Failed to start.',
      cause,
    );
    return;
  }

  if (!customElements.get(TAG)) {
    customElements.define(TAG, BookingElement);
  }

  // Two script tags on one page is a reasonable thing for a salon to do (a panel in the
  // sidebar, a button in the header), so nothing here is global.
  if (config.mode === 'modal') {
    mountModal(config);
  } else {
    mountInline(config);
  }
}

function createWidget(config: WidgetConfig): BookingElement {
  // The registered constructor, which is not always the one in this bundle's scope.
  //
  // A page carrying two script tags evaluates this file twice, and each evaluation gets
  // its own BookingElement class. Only the first one is the class customElements knows
  // about, because the second execution finds the tag already defined and skips the
  // define. Constructing the second, unregistered class throws "Illegal constructor", so
  // the second widget on the page never appears. Asking the registry for the constructor
  // is what makes two tags work, which main's own comment has claimed since phase 4.
  const Registered = customElements.get(TAG) as (new () => BookingElement) | undefined;

  const widget = new (Registered ?? BookingElement)();
  widget.configure(config);
  return widget;
}

function mountInline(config: WidgetConfig): void {
  const widget = createWidget(config);
  config.anchor.insertAdjacentElement('afterend', widget);
}

/**
 * Modal mode uses a native `<dialog>` opened with `showModal()`.
 *
 * That is the whole reason to prefer it over a hand-built overlay: the platform supplies
 * the focus trap, Escape to close, inertness of the rest of the page and the backdrop.
 * Reimplementing those correctly is a surprising amount of code, and getting any one of
 * them wrong strands a keyboard user inside somebody else's website.
 */
function mountModal(config: WidgetConfig): void {
  const opener = document.createElement('button');
  opener.type = 'button';
  opener.textContent = config.label;
  opener.className = 'plugplay-open';

  const dialog = document.createElement('dialog');
  dialog.setAttribute('aria-label', config.label);

  // The dialog is a child of the host page, so these few rules live in the light DOM and
  // are namespaced and minimal on purpose. Everything else is inside the shadow root.
  const style = document.createElement('style');
  style.textContent = `
    dialog.plugplay-dialog {
      border: none;
      border-radius: 10px;
      padding: 20px;
      width: min(440px, calc(100vw - 32px));
      max-height: calc(100dvh - 32px);
      overflow: auto;
      box-shadow: 0 10px 40px rgb(0 0 0 / 25%);
    }
    dialog.plugplay-dialog::backdrop {
      background: rgb(0 0 0 / 45%);
    }
    dialog.plugplay-dialog .plugplay-close {
      position: sticky;
      top: 0;
      float: right;
      font: inherit;
      line-height: 1;
      background: none;
      border: none;
      cursor: pointer;
      padding: 2px 6px;
    }`;
  dialog.className = 'plugplay-dialog';

  const close = document.createElement('button');
  close.type = 'button';
  close.className = 'plugplay-close';
  close.setAttribute('aria-label', 'Close');
  close.textContent = '×';
  close.addEventListener('click', () => dialog.close());

  const widget = createWidget(config);
  // The dialog already provides the frame, so the panel drops its own border.
  widget.dataset.chrome = 'none';

  dialog.append(style, close, widget);

  opener.addEventListener('click', () => {
    // A customer who books, closes and opens again expects a fresh start, not the
    // confirmation screen they left behind. A half-filled form is left alone, because
    // reopening mid-flow usually means carrying on.
    if (widget.complete) {
      widget.reset();
    }

    dialog.showModal();
  });

  // Clicking the backdrop closes it. The check distinguishes the backdrop from the
  // dialog's own box, since both report the dialog as the event target.
  dialog.addEventListener('click', (event) => {
    if (event.target === dialog) {
      dialog.close();
    }
  });

  config.anchor.insertAdjacentElement('afterend', dialog);
  dialog.insertAdjacentElement('beforebegin', opener);
}

boot();
