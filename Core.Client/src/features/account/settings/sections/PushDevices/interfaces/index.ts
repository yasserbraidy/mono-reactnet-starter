/**
 * What this browser can do about push, as shown in the Push devices tab.
 * - `unsupported`: no service worker / Push API / secure context here (or iOS Safari outside an installed app).
 * - `not-configured`: this build has no `VITE_FIREBASE_*` values.
 * - `denied`: the user blocked notifications for this site; only the browser's site settings can undo it.
 * - `ready`: can be enabled with a click.
 * - `enabled`: this browser is registered for this account.
 */
export type BrowserPushStatus =
    'unsupported' | 'not-configured' | 'denied' | 'ready' | 'enabled'
