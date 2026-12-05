/** Con punto de millares también en 1.234 (Intl en español no lo pone hasta 10.000), como en «20.000» */
export function conMillares(numero: number): string {
  return String(numero).replace(/\B(?=(\d{3})+$)/g, '.');
}
