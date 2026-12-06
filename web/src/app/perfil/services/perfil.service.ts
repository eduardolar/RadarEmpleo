import { HttpClient } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { catchError, defer, Observable, Subscription, switchMap, tap, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { conErrorApi, convertirErrorApi } from '../../core/utils/error-api';
import {
  BorradorRespuestas,
  BorradorSeccion,
  CODIGOS_PERFIL,
  GuardarSeccionPerfil,
  Perfil,
  RespuestaHabitual,
} from '../interfaces/perfil.interface';
import { conRespuesta, preguntaHabitual, seRecorta } from '../utils/respuestas-habituales';

const URL_PERFIL = `${environment.apiUrl}/api/perfil`;

export const TEXTO_PERFIL_NO_EDITABLE = 'Desde aquí no se puede cambiar tu perfil.';
export const TEXTO_PREGUNTA_RECORTADA_REPETIDA =
  'Esta pregunta es muy larga y, recortada, coincide con otra de tus respuestas habituales. Escríbela en tu perfil.';

/** El perfil de búsqueda en signals. Desde el PC se puede cambiar el cuerpo de una sección cada vez */
@Injectable({ providedIn: 'root' })
export class PerfilService {
  private readonly http = inject(HttpClient);

  private readonly _perfil = signal<Perfil | null>(null);
  readonly perfil = this._perfil.asReadonly();

  private readonly _cargando = signal(false);
  readonly cargando = this._cargando.asReadonly();

  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();

  /** Lo que hay que decir tras guardar aunque haya ido bien (o se haya guardado sin poder comprobarlo) */
  private readonly _aviso = signal<string | null>(null);
  readonly aviso = this._aviso.asReadonly();

  /**
   * Lo que se está escribiendo en una sección. Vive aquí y no en el editor para no perderlo si el
   * editor desaparece: al volver a leer el perfil (la sección cambia de sitio) o al salir de la página
   * mientras se guarda y el guardado falla
   */
  private readonly _borrador = signal<BorradorSeccion | null>(null);
  readonly borrador = this._borrador.asReadonly();

  /**
   * La lista de respuestas habituales sin guardar: su editor se vuelve a crear si la sección cambia
   * de sitio al volver a leer el perfil (tras un 409 o al crearse)
   */
  private readonly _borradorRespuestas = signal<BorradorRespuestas | null>(null);
  readonly borradorRespuestas = this._borradorRespuestas.asReadonly();

  private peticion?: Subscription;

  /** Lo pide otra vez: el equipo /empleo lo puede haber cambiado desde la última visita */
  cargar(): void {
    this.peticion?.unsubscribe();
    this._cargando.set(true);
    this._error.set(null);
    this._aviso.set(null);

    this.peticion = this.http.get<Perfil>(URL_PERFIL).subscribe({
      next: (perfil) => {
        this._perfil.set(perfil);
        this._cargando.set(false);
      },
      // Si ya había un perfil se queda a la vista (con el error encima): debajo puede haber un editor
      // con lo escrito
      error: (error: unknown) => {
        this._error.set(convertirErrorApi(error).mensaje);
        this._cargando.set(false);
      },
    });
  }

  /**
   * Cambia el cuerpo de la sección `indice` y deja el perfil como ha quedado. Si el perfil ha cambiado
   * desde que se leyó, o se ha guardado sin poder comprobarlo, lo vuelve a leer; el error sigue hasta
   * quien guarda (ya convertido en ErrorApi, con su `codigo`) para que decida qué enseñar
   */
  guardarSeccion(indice: number, seccion: GuardarSeccionPerfil): Observable<Perfil> {
    return this.guardar(() => this.http.put<Perfil>(`${URL_PERFIL}/secciones/${indice}`, seccion));
  }

  /**
   * Deja las respuestas habituales con la lista entera (la API crea la sección si no existe), con los
   * mismos errores que guardarSeccion
   */
  guardarRespuestasHabituales(hash: string, respuestas: RespuestaHabitual[]): Observable<Perfil> {
    return this.guardar(() =>
      this.http.put<Perfil>(`${URL_PERFIL}/respuestas-habituales`, { hash, respuestas }),
    );
  }

  /**
   * Añade una respuesta habitual (o cambia la de esa pregunta) desde fuera del perfil: lee antes el
   * perfil para guardar la lista de ahora con su hash. Con los mismos errores que guardarSeccion; si el
   * perfil no se puede editar desde aquí o la sección se edita como texto, el error dice por qué
   */
  anadirRespuestaHabitual(nueva: RespuestaHabitual): Observable<Perfil> {
    return this.http.get<Perfil>(URL_PERFIL).pipe(
      conErrorApi(),
      switchMap((perfil) => {
        this._perfil.set(perfil);
        const { motivoSoloTexto, respuestas } = perfil.respuestasHabituales;
        // Sin llegar al 403: se dice por qué desde aquí no se cambia el perfil
        const motivo = !perfil.editable
          ? (perfil.motivoNoEditable ?? TEXTO_PERFIL_NO_EDITABLE)
          : motivoSoloTexto;
        if (motivo) {
          return throwError((): ErrorApi => ({ estado: 0, mensaje: motivo, errores: {} }));
        }
        const limpia = {
          pregunta: preguntaHabitual(nueva.pregunta),
          respuesta: nueva.respuesta.trim(),
        };
        // Recortada, puede coincidir con la de otra pregunta larga: no se pisa sin avisar
        const clave = limpia.pregunta.toLowerCase();
        if (
          seRecorta(nueva.pregunta) &&
          respuestas.some((r) => r.pregunta.toLowerCase() === clave)
        ) {
          return throwError((): ErrorApi => ({
            estado: 0,
            mensaje: TEXTO_PREGUNTA_RECORTADA_REPETIDA,
            errores: {},
          }));
        }
        return this.guardarRespuestasHabituales(perfil.hash, conRespuesta(respuestas, limpia));
      }),
    );
  }

  private guardar(peticion: () => Observable<Perfil>): Observable<Perfil> {
    // El aviso anterior se quita al empezar a guardar de verdad, no al preparar la petición
    return defer(() => {
      this._aviso.set(null);
      return peticion();
    }).pipe(
      tap((perfil) => this.ponerGuardado(perfil)),
      catchError((respuesta: unknown) => {
        const error: ErrorApi = convertirErrorApi(respuesta);
        if (error.codigo === CODIGOS_PERFIL.cambiado) {
          this.cargar();
        } else if (error.codigo === CODIGOS_PERFIL.guardadoSinComprobar) {
          this.cargarConAviso(error.mensaje);
        }
        return throwError(() => error);
      }),
    );
  }

  /** El perfil como ha quedado tras guardar (una sección o las propuestas de Claude), con su aviso */
  ponerGuardado(perfil: Perfil): void {
    // Una lectura que estuviera en marcha traería el perfil de antes de guardar
    this.peticion?.unsubscribe();
    this._cargando.set(false);
    this._error.set(null);
    this._perfil.set(perfil);
    this._aviso.set(perfil.aviso ?? null);
  }

  /** Lo vuelve a leer dejando un aviso a la vista (se ha guardado, pero no se ha podido comprobar) */
  cargarConAviso(aviso: string): void {
    this.cargar();
    // Va después de cargar(), que borra el aviso anterior
    this._aviso.set(aviso);
  }

  guardarBorrador(borrador: BorradorSeccion): void {
    this._borrador.set(borrador);
  }

  /** Al guardar bien, cancelar o salir de la página aceptando perder lo escrito */
  descartarBorrador(): void {
    this._borrador.set(null);
  }

  guardarBorradorRespuestas(borrador: BorradorRespuestas): void {
    this._borradorRespuestas.set(borrador);
  }

  /** Al guardar bien, descartar o salir de la página aceptando perder los cambios */
  descartarBorradorRespuestas(): void {
    this._borradorRespuestas.set(null);
  }
}
