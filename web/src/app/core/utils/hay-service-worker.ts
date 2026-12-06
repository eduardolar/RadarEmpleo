/** Si un service worker lleva esta página (ya registrado y activo) */
export function hayServiceWorker(): boolean {
  return !!globalThis.navigator?.serviceWorker?.controller;
}
