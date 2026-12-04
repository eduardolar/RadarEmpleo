/** Error de la API ya preparado para enseñarlo: mensaje general y mensajes por campo */
export interface ErrorApi {
  /** Código HTTP (0 si no hubo respuesta) */
  estado: number;
  mensaje: string;
  /** Campo del JSON («empresa», «puesto»...) → mensajes en español. Vacío si no es un 400 */
  errores: Record<string, string[]>;
  /** El `detail` del ProblemDetails, si llega: `mensaje` puede ser el título o uno genérico */
  detalle?: string;
  /**
   * La extensión `codigo` del ProblemDetails, para distinguir conflictos que se tratan distinto
   * («PreparacionActiva»). Sin ella, no viene
   */
  codigo?: string;
  /** La extensión `preparacionActivaId` del 409 de «ya hay una preparación en marcha» */
  preparacionActivaId?: number;
  /** La extensión `envioActivoId` del 409 `EnvioActivo`: el envío que ya ocupa la candidatura */
  envioActivoId?: number;
  /** La extensión `ejecucionId` del 409 de «ya se está mejorando el perfil» */
  ejecucionId?: number;
  /** La extensión `propuestasEnConflicto` del 400 al guardar propuestas: las que no caben juntas */
  propuestasEnConflicto?: number[];
}
