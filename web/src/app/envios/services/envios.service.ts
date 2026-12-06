import { HttpClient } from '@angular/common/http';
import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import {
  defer,
  EMPTY,
  finalize,
  Observable,
  retry,
  Subscription,
  switchMap,
  tap,
  throwError,
  timer,
} from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { conErrorApi } from '../../core/utils/error-api';
import {
  CanalEnvio,
  CanalesEnvio,
  CODIGOS_ENVIO,
  CorreoEnvio,
  Envio,
  HojaEnvio,
  OperacionEnvio,
  RespuestasFormulario,
} from '../interfaces/envio.interface';

const URL_ENVIOS = `${environment.apiUrl}/api/envios`;
const URL_CANDIDATURAS = `${environment.apiUrl}/api/candidaturas`;

/** Cuántas veces más y cada cuánto se relee un envío tras un fallo, mientras no se sepa cómo está */
export const RELECTURAS = 5;
export const INTERVALO_RELECTURA_MS = 3000;

/**
 * Los envíos de las candidaturas por correo (F9): crear el borrador, editarlo, confirmarlo («Enviar
 * correo»), decir que salió o descartarlo. Por un portal (F10a): crear la solicitud, leer su hoja,
 * «Ya la he enviado» o descartarla. El estado vive aquí; el diálogo y la ficha solo lo enseñan.
 *
 * Una operación por envío (y una creación por candidatura) a la vez: con otra en marcha (un doble
 * clic en «Enviar correo»), la segunda termina sin emitir y sin pedir nada. Con un error (salvo 403 y 404) llega a quien se suscribe ya convertido y,
 * además, se vuelve a pedir el envío para enseñar cómo está de verdad (un ResumenCambiado recarga la vista previa).
 * Sin sondeo: «confirmar» contesta ya con cómo acabó.
 */
@Injectable({ providedIn: 'root' })
export class EnviosService {
  private readonly http = inject(HttpClient);

  private readonly _envios = signal<ReadonlyMap<number, Envio>>(new Map());
  readonly envios = this._envios.asReadonly();

  /** Clave (`envio:5`, `candidatura:12`) → la operación que espera a la API */
  private readonly _operaciones = signal<ReadonlyMap<string, OperacionEnvio>>(new Map());

  /**
   * Cada consulta (al pedirla) y cada respuesta de una operación (al llegar) llevan un número que solo
   * crece, y de cada envío se aplica solo lo más nuevo: una consulta pedida antes no deshace lo que ha
   * contestado una operación o una consulta posterior (editar no cambia `fechaEstado`: no sirve para ordenar)
   */
  private numero = 0;
  private readonly aplicado = new Map<number, number>();
  private readonly refrescos = new Subscription();

  constructor() {
    inject(DestroyRef).onDestroy(() => this.refrescos.unsubscribe());
  }

  /**
   * Crea el borrador del correo (o, por un portal, la solicitud) con los PDF de la preparación Lista.
   * `usarIgualmente`: por un portal, aunque el último análisis diga que la oferta está cerrada
   */
  crear(
    candidaturaId: number,
    canal: CanalEnvio = 'Correo',
    usarIgualmente = false,
  ): Observable<Envio> {
    return this.operar(
      claveCandidatura(candidaturaId),
      'crear',
      () =>
        this.http.post<Envio>(
          `${URL_CANDIDATURAS}/${candidaturaId}/envios`,
          usarIgualmente ? { canal, usarIgualmente } : { canal },
        ),
      (error) => {
        // Ya hay uno: se trae para que la ficha lo enseñe
        if (error.codigo === CODIGOS_ENVIO.activo && error.envioActivoId !== undefined) {
          this.refrescar(error.envioActivoId);
        }
      },
    );
  }

  /** Los canales de cada candidatura que se han pedido: los leen el panel y la ficha */
  private readonly _canales = signal<ReadonlyMap<number, CanalesEnvio>>(new Map());

  /** Por qué canales se puede enviar la candidatura; los deja en `canalesDe` */
  canales(candidaturaId: number): Observable<CanalesEnvio> {
    return this.http.get<CanalesEnvio>(`${URL_CANDIDATURAS}/${candidaturaId}/envios/canales`).pipe(
      tap((canales) =>
        this._canales.update((actuales) => new Map(actuales).set(candidaturaId, canales)),
      ),
      conErrorApi(),
    );
  }

  /** Los últimos que se conocen de la candidatura, o null (lee la signal) */
  canalesDe(candidaturaId: number): CanalesEnvio | null {
    return this._canales().get(candidaturaId) ?? null;
  }

  /** La hoja de una solicitud por portal (también desde el móvil, sin acciones) */
  hoja(id: number): Observable<HojaEnvio> {
    return this.http.get<HojaEnvio>(`${URL_ENVIOS}/${id}/hoja`).pipe(conErrorApi());
  }

  /** Lo que ha respondido Claude a las preguntas del formulario (solo desde el PC con los agentes) */
  respuestasFormulario(id: number, ejecucionId: number): Observable<RespuestasFormulario> {
    return this.http
      .get<RespuestasFormulario>(`${URL_ENVIOS}/${id}/preguntas/${ejecucionId}`)
      .pipe(conErrorApi());
  }

  /** Las últimas respuestas de Claude de esta solicitud, solo para leerlas (también desde el móvil); null si no hay (204) */
  ultimasRespuestasFormulario(id: number): Observable<RespuestasFormulario | null> {
    return this.http
      .get<RespuestasFormulario | null>(`${URL_ENVIOS}/${id}/preguntas/ultima`)
      .pipe(conErrorApi());
  }

  /** Lo pide a la API y lo deja en `envios`; con un 404 lo olvida */
  obtener(id: number): Observable<Envio> {
    return defer(() => {
      const numero = ++this.numero;
      return this.http.get<Envio>(`${URL_ENVIOS}/${id}`).pipe(
        tap((envio) => this.guardar(envio, numero)),
        conErrorApi(),
        tap({ error: (error: ErrorApi) => this.siNoExiste(id, error, numero) }),
      );
    });
  }

  /** Los de la candidatura, para enseñarlos al entrar en la ficha (también desde el móvil) */
  cargarDeCandidatura(candidaturaId: number): Observable<Envio[]> {
    return defer(() => {
      const numero = ++this.numero;
      return this.http.get<Envio[]>(`${URL_CANDIDATURAS}/${candidaturaId}/envios`).pipe(
        tap((lista) => lista.forEach((envio) => this.guardar(envio, numero))),
        conErrorApi(),
      );
    });
  }

  /**
   * El más nuevo que se conoce de la candidatura (lee la signal: vale dentro de un computed). Si hay
   * uno que ocupa la candidatura, es este: mientras ocupa no se puede crear otro
   */
  ultimoDe(candidaturaId: number): Envio | null {
    let ultimo: Envio | null = null;
    for (const envio of this._envios().values()) {
      if (envio.candidaturaId === candidaturaId && (!ultimo || envio.id > ultimo.id)) {
        ultimo = envio;
      }
    }
    return ultimo;
  }

  /** Guarda los cambios del borrador sobre el que se estaba viendo (manda su `hashResumen`) */
  editar(envio: Envio, correo: CorreoEnvio): Observable<Envio> {
    return this.operarEnvio(envio, 'editar', () =>
      this.http.put<Envio>(`${URL_ENVIOS}/${envio.id}/correo`, {
        ...correo,
        hashResumen: envio.hashResumen,
      }),
    );
  }

  /** Confirma el envío tal como se vio, con su `hashResumen` (sin cambios que guardar: ver `enviar`) */
  confirmar(envio: Envio): Observable<Envio> {
    return this.operarEnvio(envio, 'confirmar', () => this.peticionConfirmar(envio));
  }

  /**
   * «Enviar correo» del diálogo: con `cambios`, primero los guarda y luego confirma con el
   * `hashResumen` que devuelve el guardado; sin ellos, confirma lo que se vio. Es una sola operación
   * (encadenar `editar` y `confirmar` no valdría: la segunda vería aún la primera en marcha), así que
   * un doble clic entretanto termina sin emitir. Emite solo el envío final
   */
  enviar(envio: Envio, cambios: CorreoEnvio | null): Observable<Envio> {
    return this.operarEnvio(envio, 'enviar', () => {
      if (cambios === null) {
        return this.peticionConfirmar(envio);
      }
      return this.http
        .put<Envio>(`${URL_ENVIOS}/${envio.id}/correo`, {
          ...cambios,
          hashResumen: envio.hashResumen,
        })
        .pipe(
          tap((guardado) => this.guardar(guardado, ++this.numero)),
          switchMap((guardado) => this.peticionConfirmar(guardado)),
        );
    });
  }

  /** «Sí, salió»: de uno sin confirmar que se ha visto en Enviados de Outlook */
  marcarYaEnviada(envio: Envio): Observable<Envio> {
    return this.operarEnvio(envio, 'ya-enviada', () =>
      this.http.post<Envio>(`${URL_ENVIOS}/${envio.id}/ya-enviada`, {}),
    );
  }

  /**
   * «Ya la he enviado» de una solicitud por portal pendiente, con el `hashResumen` de la hoja que se
   * vio y lo que dijo el portal (opcional). En otro estado termina sin emitir y sin pedir nada
   */
  yaLaHeEnviado(envio: Envio, hashResumen: string, textoConfirmacion: string): Observable<Envio> {
    if (envio.estado !== 'LoTerminasTu') {
      return EMPTY;
    }
    const texto = textoConfirmacion.trim();
    return this.operarEnvio(envio, 'ya-la-he-enviado', () =>
      this.http.post<Envio>(
        `${URL_ENVIOS}/${envio.id}/ya-la-he-enviado`,
        texto ? { hashResumen, textoConfirmacion: texto } : { hashResumen },
      ),
    );
  }

  /**
   * «Descartar borrador» (o la solicitud por portal): solo de uno en EsperaTuOk o LoTerminasTu. En
   * otro estado (datos viejos en pantalla) termina sin emitir y sin pedir nada
   */
  cancelar(envio: Envio): Observable<Envio> {
    if (envio.estado !== 'EsperaTuOk' && envio.estado !== 'LoTerminasTu') {
      return EMPTY;
    }
    return this.operarEnvio(envio, 'cancelar', () =>
      this.http.post<Envio>(`${URL_ENVIOS}/${envio.id}/cancelar`, {}),
    );
  }

  /**
   * «No salió»: de uno sin confirmar, lo deja en Fallido. En otro estado termina sin emitir y sin
   * pedir nada. Va por su propio endpoint: un «Descartar borrador» con datos viejos nunca puede dar
   * por no salido un correo que pudo salir
   */
  noSalio(envio: Envio): Observable<Envio> {
    if (envio.estado !== 'SinConfirmar') {
      return EMPTY;
    }
    return this.operarEnvio(envio, 'no-salio', () =>
      this.http.post<Envio>(`${URL_ENVIOS}/${envio.id}/no-salio`, {}),
    );
  }

  /** Lo que espera a la API sobre ese envío, o null (lee la signal) */
  operacionEn(id: number): OperacionEnvio | null {
    return this._operaciones().get(claveEnvio(id)) ?? null;
  }

  /** Si se está creando el de esa candidatura (lee la signal) */
  creando(candidaturaId: number): boolean {
    return this._operaciones().has(claveCandidatura(candidaturaId));
  }

  private peticionConfirmar(envio: Envio): Observable<Envio> {
    return this.http.post<Envio>(`${URL_ENVIOS}/${envio.id}/confirmar`, {
      hashResumen: envio.hashResumen,
    });
  }

  private operarEnvio(
    envio: Envio,
    operacion: Exclude<OperacionEnvio, 'crear'>,
    peticion: () => Observable<Envio>,
  ): Observable<Envio> {
    return this.operar(claveEnvio(envio.id), operacion, peticion, (error) => {
      if (error.estado === 404) {
        this.siNoExiste(envio.id, error, ++this.numero);
      } else if (error.estado !== 403 && error.estado !== 400) {
        // Un 409, o sin respuesta (0, 502, 504): puede que sí se hiciera; se enseña cómo está de verdad
        this.refrescar(envio.id);
      }
    });
  }

  private operar(
    clave: string,
    operacion: OperacionEnvio,
    peticion: () => Observable<Envio>,
    alFallar: (error: ErrorApi) => void,
  ): Observable<Envio> {
    return defer(() => {
      if (this._operaciones().has(clave)) {
        return EMPTY;
      }
      this._operaciones.update((actuales) => new Map(actuales).set(clave, operacion));
      return peticion().pipe(
        tap((envio) => this.guardar(envio, ++this.numero)),
        conErrorApi(),
        tap({ error: alFallar }),
        finalize(() =>
          this._operaciones.update((actuales) => {
            const sin = new Map(actuales);
            sin.delete(clave);
            return sin;
          }),
        ),
      );
    });
  }

  /**
   * Vuelve a pedirlo; si la lectura falla (sin red) o aún está Enviando (Outlook no ha contestado), lo
   * intenta unas pocas veces más para no dejar en pantalla un estado que ya no es
   */
  private refrescar(id: number): void {
    this.refrescos.add(
      this.obtener(id)
        .pipe(
          tap((envio) => {
            if (envio.estado === 'Enviando') {
              throw SIGUE_ENVIANDO;
            }
          }),
          retry({
            count: RELECTURAS,
            delay: (error: unknown) =>
              esDefinitivo(error) ? throwError(() => error) : timer(INTERVALO_RELECTURA_MS),
          }),
        )
        .subscribe({ error: () => undefined }),
    );
  }

  private guardar(envio: Envio, numero: number): void {
    if (this.esNuevo(envio.id, numero)) {
      this._envios.update((actuales) => new Map(actuales).set(envio.id, envio));
    }
  }

  private siNoExiste(id: number, error: ErrorApi, numero: number): void {
    if (error.estado === 404 && this.esNuevo(id, numero)) {
      this._envios.update((actuales) => {
        const sin = new Map(actuales);
        sin.delete(id);
        return sin;
      });
    }
  }

  /** Si es lo más nuevo de ese envío, lo apunta como lo último aplicado */
  private esNuevo(id: number, numero: number): boolean {
    if (numero <= (this.aplicado.get(id) ?? 0)) {
      return false;
    }
    this.aplicado.set(id, numero);
    return true;
  }
}

const SIGUE_ENVIANDO = Symbol('SigueEnviando');

/** Un 403 o un 404 no cambian por volver a preguntar */
function esDefinitivo(error: unknown): boolean {
  const estado = (error as Partial<ErrorApi>).estado;
  return estado === 403 || estado === 404;
}

function claveEnvio(id: number): string {
  return `envio:${id}`;
}

function claveCandidatura(candidaturaId: number): string {
  return `candidatura:${candidaturaId}`;
}
