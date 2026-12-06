/** «14 min 37 s», «15 min» o, por debajo del minuto, «45 s»; nunca negativo */
export function cuentaAtras(ms: number): string {
  const total = Math.max(0, Math.ceil(ms / 1000));
  const minutos = Math.floor(total / 60);
  const segundos = total % 60;
  if (minutos === 0) {
    return `${segundos} s`;
  }
  return segundos === 0 ? `${minutos} min` : `${minutos} min ${segundos} s`;
}
