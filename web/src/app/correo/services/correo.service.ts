import { HttpClient } from '@angular/common/http';
import { DestroyRef, DOCUMENT, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { defer, EMPTY, finalize, fromEvent, Observable, Subscription, switchMap, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { conErrorApi, convertirErrorApi } from '../../core/utils/error-api';
import { EstadoCorreo } from '../interfaces/estado-correo.interface';

const URL_CORREO = `${environment.apiUrl}/api/correo`;

/** Mientras se espera a que se escriba el código en Microsoft */
export const INTERVALO_SONDEO_CORREO_MS = 3000;

/** Tras varios fallos seguidos (sin red, API parada) se pregunta mucho menos */
export const INTERVALO_SONDEO_CON_FALLOS_MS = 30_000;
export const FALLOS_PARA_ESPACIAR = 3;

/**
 * Cuánto se sigue preguntando después de que caduque el código: la API tarda en enterarse de que se
 * escribió justo al final (el ciclo de la conexión con Microsoft es más largo que un intervalo)
 */
export const MARGEN_TRAS_CADUCAR_MS = 60_000;

export type OperacionCorreo = 'conectar' | 'cancelar' | 'desconectar';

/**
 * La conexión con la cuenta de Microsoft que envía los correos (F9). El estado vive aquí; Ajustes solo
 * lo enseña.
 *
 * Sondeo: solo mientras alguien lo sigue (`seguir`, p. ej. el bloque de Ajustes a la vista) y está
 * Conectando, se pregunta el estado cada 3 s (sin solapar peticiones) para ver cuándo se ha escrito el
 * código; tras 3 fallos seguidos, cada 30 s. Se pausa con la pestaña oculta y, al volver, pregunta al
 * momento. Se deja de preguntar al cambiar de estado o un minuto después de que caduque el código. Al
 * conectar, cancelar o desconectar se corta la consulta en vuelo: una respuesta vieja no puede deshacer
 * lo hecho.
 */
@Injectable({ providedIn: 'root' })
export class CorreoService {
  private readonly http = inject(HttpClient);
  private readonly documento = inject(DOCUMENT);

  private readonly _estado = signal<EstadoCorreo | null>(null);
  readonly estado = this._estado.asReadonly();

  private readonly _cargando = signal(false);
  readonly cargando = this._cargando.asReadonly();

  /**
   * Falló la última consulta pedida con `cargar` (las del sondeo se reintentan solas). Sigue hasta que
   * otra conteste, también mientras se reintenta
   */
  private readonly _errorCarga = signal<ErrorApi | null>(null);
  readonly errorCarga = this._errorCarga.asReadonly();

  /** La API ha contestado 403 al estado: desde aquí no se puede consultar */
  private readonly _rechazado = signal(false);
  readonly rechazado = this._rechazado.asReadonly();

  private readonly _operando = signal<OperacionCorreo | null>(null);
  readonly operando = this._operando.asReadonly();

  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private consulta?: Subscription;
  private destruido = false;
  private seguidores = 0;
  private fallosSeguidos = 0;

  constructor() {
    fromEvent(this.documento, 'visibilitychange')
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.alCambiarVisibilidad());

    inject(DestroyRef).onDestroy(() => {
      this.destruido = true;
      this.pararSondeo();
    });
  }

  /**
   * Pide el estado y lo sigue mientras haga falta. Devuelve la función que deja de seguirlo (al
   * destruirse quien lo enseña). Un Conectando de otra visita se olvida hasta que conteste la API: el
   * código puede haberse escrito o caducado entretanto
   */
  seguir(): () => void {
    this.seguidores++;
    if (this._estado()?.estado === 'Conectando') {
      this._estado.set(null);
    }
    this.cargar();
    let seguido = true;
    return () => {
      if (!seguido) {
        return;
      }
      seguido = false;
      this.seguidores--;
      if (this.seguidores === 0) {
        clearTimeout(this.temporizador);
        this.temporizador = undefined;
      }
    };
  }

  /** Pide el estado (si no hay ya una consulta o una operación en marcha) */
  cargar(): void {
    this.consultar(false);
  }

  /** Pide un código para conectar la cuenta. Si ya hay uno en marcha, la API devuelve el mismo */
  conectar(): Observable<EstadoCorreo> {
    return this.operar('conectar', () => this.enviar('conectar'));
  }

  /**
   * Con un código caducado que la API aún da por bueno, conectar devolvería el mismo: se cancela y se
   * pide otro, como una sola operación
   */
  pedirOtroCodigo(): Observable<EstadoCorreo> {
    return this.operar('conectar', () =>
      this.enviar('cancelar-conexion').pipe(switchMap(() => this.enviar('conectar'))),
    );
  }

  cancelar(): Observable<EstadoCorreo> {
    return this.operar('cancelar', () => this.enviar('cancelar-conexion'));
  }

  desconectar(): Observable<EstadoCorreo> {
    return this.operar('desconectar', () => this.enviar('desconectar'));
  }

  private enviar(ruta: string): Observable<EstadoCorreo> {
    return this.http
      .post<EstadoCorreo>(`${URL_CORREO}/${ruta}`, {})
      .pipe(tap((estado) => this.registrar(estado)));
  }

  /**
   * El error llega a quien se suscribe ya convertido. Con un 409 o un 403 se vuelve a pedir el estado
   * para enseñar cómo está de verdad (desde el móvil, sin botones)
   */
  private operar(
    operacion: OperacionCorreo,
    peticion: () => Observable<EstadoCorreo>,
  ): Observable<EstadoCorreo> {
    return defer(() => {
      if (this._operando() !== null) {
        return EMPTY;
      }
      this._operando.set(operacion);
      this.pararSondeo();
      return peticion().pipe(
        conErrorApi(),
        tap({
          error: (error: ErrorApi) => {
            this._operando.set(null);
            // Sin estado (un Conectando viejo olvidado) tampoco: si no, se quedaría en «Comprobando…»
            if (error.estado === 409 || error.estado === 403 || this._estado() === null) {
              this.cargar();
            }
          },
        }),
        finalize(() => {
          this._operando.set(null);
          this.programar();
        }),
      );
    });
  }

  private consultar(esSondeo: boolean): void {
    if (this.destruido || this._cargando() || this._operando() !== null) {
      return;
    }
    clearTimeout(this.temporizador);
    this.temporizador = undefined;
    // El error anterior sigue a la vista mientras se reintenta: se borra al contestar
    this._cargando.set(true);
    this.consulta = this.http
      .get<EstadoCorreo>(`${URL_CORREO}/estado`)
      .pipe(
        finalize(() => {
          this._cargando.set(false);
          this.programar();
        }),
      )
      .subscribe({
        next: (estado) => {
          this._rechazado.set(false);
          this._errorCarga.set(null);
          this.registrar(estado);
        },
        error: (respuesta: unknown) => {
          const error = convertirErrorApi(respuesta);
          this.fallosSeguidos++;
          if (error.estado === 403) {
            this._rechazado.set(true);
            this._errorCarga.set(null);
            this._estado.set(null);
          } else if (!esSondeo || this._estado() === null) {
            this._errorCarga.set(error);
          }
        },
      });
  }

  private registrar(estado: EstadoCorreo): void {
    this.fallosSeguidos = 0;
    this._estado.set(estado);
  }

  private programar(): void {
    if (
      this.destruido ||
      this.temporizador !== undefined ||
      this._cargando() ||
      this._operando() !== null ||
      this.seguidores === 0 ||
      !this.hayQueSondear() ||
      this.oculta()
    ) {
      return;
    }
    const intervalo =
      this.fallosSeguidos >= FALLOS_PARA_ESPACIAR
        ? INTERVALO_SONDEO_CON_FALLOS_MS
        : INTERVALO_SONDEO_CORREO_MS;
    this.temporizador = setTimeout(() => {
      this.temporizador = undefined;
      this.consultar(true);
    }, intervalo);
  }

  /** Conectando y sin caducar (con un margen, para recoger lo que pasó justo al final) */
  private hayQueSondear(): boolean {
    const estado = this._estado();
    if (this._rechazado() || estado?.estado !== 'Conectando') {
      return false;
    }
    if (estado.expiraEn === null) {
      return true;
    }
    return Date.now() < Date.parse(estado.expiraEn) + MARGEN_TRAS_CADUCAR_MS;
  }

  private alCambiarVisibilidad(): void {
    if (this.oculta()) {
      clearTimeout(this.temporizador);
      this.temporizador = undefined;
      return;
    }
    // Al volver se pregunta aunque haya caducado: puede que se escribiera el código en otra pestaña
    if (this.seguidores > 0 && this._estado()?.estado === 'Conectando') {
      this.consultar(true);
    }
  }

  private pararSondeo(): void {
    clearTimeout(this.temporizador);
    this.temporizador = undefined;
    if (this._cargando()) {
      this.consulta?.unsubscribe();
    }
  }

  private oculta(): boolean {
    return this.documento.visibilityState === 'hidden';
  }
}
