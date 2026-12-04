import { HttpClient, HttpParams } from '@angular/common/http';
import { computed, DestroyRef, DOCUMENT, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  catchError,
  defer,
  EMPTY,
  finalize,
  forkJoin,
  fromEvent,
  map,
  Observable,
  of,
  Subject,
  Subscription,
  tap,
} from 'rxjs';
import { environment } from '../../../environments/environment';
import { EjecucionAgente } from '../../agentes/interfaces/ejecucion.interface';
import { INTERVALO_SEGUIMIENTO_MS } from '../../agentes/services/agentes.service';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { SistemaService } from '../../core/services/sistema.service';
import { conErrorApi, convertirErrorApi } from '../../core/utils/error-api';
import {
  OpcionesPreparacion,
  Preparacion,
  PrepararCandidatura,
} from '../interfaces/preparacion.interface';

const URL_PREPARACIONES = `${environment.apiUrl}/api/preparaciones`;
const URL_CANDIDATURAS = `${environment.apiUrl}/api/candidaturas`;
const URL_EJECUCIONES = `${environment.apiUrl}/api/agentes/ejecuciones`;

/** Ejecuciones recientes que se miran al arrancar: de sobra para las pocas preparaciones a la vez */
export const LIMITE_RETOMAR = 20;

/**
 * Preparaciones de CV y carta (F8): pedirlas, seguirlas mientras trabajan y cancelar, reintentar o
 * usarlas igualmente. Como los agentes, sin `agentesDisponibles` en /api/sistema/info no se pide nada
 * (la API daría 403) y un 403 que llegue igual deja `disponibles` a false.
 *
 * Seguimiento (el mismo patrón que AgentesService): las activas se piden cada 5 s con un solo
 * temporizador, sin solapar peticiones; se pausa con la pestaña oculta y, al volver, pregunta al
 * momento. Cuando una seguida queda en reposo (Lista, ConFallos, Error o Cancelada), sale una vez por
 * `terminada$` para que la ficha refresque lo suyo (Lista la pasa a Preparada); si la API ya no la
 * encuentra (404), se quita de `preparaciones`, su última versión pasa a `perdidas` y sale su id por
 * `perdida$`.
 *
 * A diferencia de una ejecución, una preparación sale del reposo (reintentar la devuelve a trabajar con
 * el mismo id): lo que decide si una respuesta es vieja es `fechaEstado`, no el estado.
 */
@Injectable({ providedIn: 'root' })
export class PreparacionesService {
  private readonly http = inject(HttpClient);
  private readonly sistema = inject(SistemaService);
  private readonly documento = inject(DOCUMENT);

  /** La API ha contestado 403: desde aquí no se puede, aunque /api/sistema/info dijera que sí */
  private readonly _rechazados = signal(false);
  /** Cuántos 403 van: una lista pedida antes del último no vuelve a dar por disponibles las preparaciones */
  private rechazos = 0;

  readonly disponibles = computed(
    () => this.sistema.info()?.agentesDisponibles === true && !this._rechazados(),
  );

  private readonly _preparaciones = signal<ReadonlyMap<number, Preparacion>>(new Map());
  readonly preparaciones = this._preparaciones.asReadonly();

  /**
   * La última versión de las que la API ya no encuentra, para decirlo en vez de quitarlas sin más. Se
   * olvidan al volver a cargar las de su candidatura
   */
  private readonly _perdidas = signal<ReadonlyMap<number, Preparacion>>(new Map());

  /** «usar-igualmente» ha dado 404 con la preparación en su sitio: la API aún no tiene ese endpoint (D3) */
  private readonly _sinUsarIgualmente = signal(false);
  readonly usarIgualmenteDisponible = computed(() => !this._sinUsarIgualmente());

  private readonly _terminada = new Subject<Preparacion>();
  readonly terminada$ = this._terminada.asObservable();

  /** Una seguida que la API ya no encuentra: sin esto, la pantalla la vería trabajando para siempre */
  private readonly _perdida = new Subject<number>();
  readonly perdida$ = this._perdida.asObservable();

  private readonly seguidas = new Set<number>();
  private readonly empresas = new Map<number, string>();
  private readonly operaciones = new Set<string>();
  private temporizador: ReturnType<typeof setTimeout> | undefined;
  private consultando = false;
  private destruido = false;
  private peticionSeguimiento?: Subscription;
  private readonly refrescos = new Subscription();

  constructor() {
    fromEvent(this.documento, 'visibilitychange')
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.alCambiarVisibilidad());

    inject(DestroyRef).onDestroy(() => {
      this.destruido = true;
      this.pararTemporizador();
      this.peticionSeguimiento?.unsubscribe();
      this.refrescos.unsubscribe();
      this._terminada.complete();
      this._perdida.complete();
    });
  }

  /** Lo que propone la app para el diálogo. Sin agentes disponibles acaba sin emitir */
  opciones(candidaturaId: number): Observable<OpcionesPreparacion> {
    return defer(() => {
      if (!this.disponibles()) {
        return EMPTY;
      }
      return this.http
        .get<OpcionesPreparacion>(`${URL_CANDIDATURAS}/${candidaturaId}/preparaciones/opciones`)
        .pipe(conErrorApi(), tap({ error: (error: ErrorApi) => this.siRechazados(error) }));
    });
  }

  /** Pide una preparación nueva y la sigue */
  preparar(candidaturaId: number, pedido: PrepararCandidatura): Observable<Preparacion> {
    return this.enviar(
      `preparar:${candidaturaId}`,
      `${URL_CANDIDATURAS}/${candidaturaId}/preparaciones`,
      pedido,
    );
  }

  /**
   * Las de la candidatura, de la más nueva a la más vieja, para retomarlas al entrar en la ficha: las
   * que siguen trabajando se siguen. Sin `agentesDisponibles` da una lista vacía sin pedir nada. Tras
   * un 403 sí pregunta (como `cargarEstado` de los agentes): si contesta bien, `disponibles` vuelve a true
   */
  cargarDeCandidatura(candidaturaId: number): Observable<Preparacion[]> {
    return this.cargar(candidaturaId, false);
  }

  /**
   * Con `retomada`, si la más nueva no se conocía y ya ha terminado (acabó mientras se pedía), sale por
   * `terminada$`: nadie la estaba siguiendo para verla acabar
   */
  private cargar(candidaturaId: number, retomada: boolean): Observable<Preparacion[]> {
    return defer(() => {
      if (this.sistema.info()?.agentesDisponibles !== true) {
        return of([]);
      }
      const rechazosAlPedir = this.rechazos;
      return this.http
        .get<Preparacion[]>(`${URL_CANDIDATURAS}/${candidaturaId}/preparaciones`)
        .pipe(
          tap((lista) => {
            if (this.rechazos === rechazosAlPedir) {
              this._rechazados.set(false);
            }
            this.olvidarPerdidas(candidaturaId);
            const nueva = lista.reduce<Preparacion | undefined>(
              (mas, p) => (mas && mas.id > p.id ? mas : p),
              undefined,
            );
            const desconocida = nueva !== undefined && !this._preparaciones().has(nueva.id);
            lista.forEach((preparacion) => this.registrar(preparacion));
            if (retomada && nueva && desconocida && !nueva.activa && nueva.estado !== 'Cancelada') {
              this._terminada.next(nueva);
            }
          }),
          conErrorApi(),
          tap({ error: (error: ErrorApi) => this.siRechazados(error) }),
        );
    });
  }

  /**
   * Al arrancar, sigue las que estaban trabajando aunque no se abra su ficha, para que avisen al
   * terminar. La API no lista las preparaciones activas: se sacan de las ejecuciones en marcha de
   * Redactar y Revisar (cada paso de una preparación es una) y se cargan las de esas candidaturas. Si
   * una ha terminado entre medias, sale igualmente por `terminada$`. Da error si no se han podido pedir
   * las ejecuciones (para volver a probar); sin agentes disponibles acaba sin pedir nada
   */
  retomarActivas(): Observable<void> {
    return defer(() => {
      if (!this.disponibles()) {
        return EMPTY;
      }
      const params = new HttpParams().set('limite', LIMITE_RETOMAR);
      return this.http.get<EjecucionAgente[]>(URL_EJECUCIONES, { params }).pipe(
        conErrorApi(),
        tap({
          next: (ejecuciones) => this.retomar(ejecuciones),
          error: (error: ErrorApi) => this.siRechazados(error),
        }),
        map(() => undefined),
      );
    });
  }

  /** La empresa de una candidatura retomada al arrancar, para los avisos; null si no se sabe */
  empresaDe(candidaturaId: number): string | null {
    return this.empresas.get(candidaturaId) ?? null;
  }

  private retomar(ejecuciones: EjecucionAgente[]): void {
    const candidaturas = new Set<number>();
    for (const e of ejecuciones) {
      const trabajando = e.estado === 'EnCola' || e.estado === 'EnCurso';
      if ((e.tarea === 'Redactar' || e.tarea === 'Revisar') && trabajando && e.candidaturaId) {
        candidaturas.add(e.candidaturaId);
        if (e.candidatura) {
          this.empresas.set(e.candidaturaId, e.candidatura.empresa);
        }
      }
    }
    // Sin aviso si falla: es un extra; al abrir la ficha se vuelve a mirar
    candidaturas.forEach((id) =>
      this.refrescos.add(this.cargar(id, true).subscribe({ error: () => {} })),
    );
  }

  /** La más nueva que se conoce de esa candidatura (lee la signal: vale dentro de un computed) */
  ultimaDe(candidaturaId: number): Preparacion | null {
    let ultima: Preparacion | null = null;
    for (const preparacion of this._preparaciones().values()) {
      if (preparacion.candidaturaId === candidaturaId && (!ultima || preparacion.id > ultima.id)) {
        ultima = preparacion;
      }
    }
    return ultima;
  }

  /** La perdida más nueva de esa candidatura, si es más nueva que `ultimaDe` (lee signals) */
  perdidaDe(candidaturaId: number): Preparacion | null {
    const ultima = this.ultimaDe(candidaturaId);
    let perdida: Preparacion | null = null;
    for (const preparacion of this._perdidas().values()) {
      if (
        preparacion.candidaturaId === candidaturaId &&
        preparacion.id > (perdida?.id ?? ultima?.id ?? 0)
      ) {
        perdida = preparacion;
      }
    }
    return perdida;
  }

  cancelar(preparacion: Preparacion): Observable<Preparacion> {
    return this.operar(preparacion, 'cancelar');
  }

  /** En Error repite el paso que falló; en ConFallos pide una corrección más. Mismo id */
  reintentar(preparacion: Preparacion): Observable<Preparacion> {
    return this.operar(preparacion, 'reintentar');
  }

  usarIgualmente(preparacion: Preparacion): Observable<Preparacion> {
    return this.operar(preparacion, 'usar-igualmente');
  }

  /** ¿Hay una cancelación, un reintento o un «usarla igualmente» de esa preparación esperando a la API? */
  ocupada(id: number): boolean {
    return this.operaciones.has(claveOperacion(id));
  }

  /** Empieza a seguirla hasta que quede en reposo (no hace nada si ya se sigue) */
  seguir(id: number): void {
    if (this.seguidas.has(id)) {
      return;
    }
    this.seguidas.add(id);
    this.programar();
  }

  /**
   * Con un 409 (otra pestaña la ha cambiado, o ya ha terminado) el error llega a quien se suscribe y,
   * además, se vuelve a pedir la preparación para que la pantalla enseñe cómo está de verdad. Con un 404
   * también: si ya no existe, se da por perdida; si existe, es «usar-igualmente» lo que no está en la API
   */
  private operar(
    preparacion: Preparacion,
    accion: 'cancelar' | 'reintentar' | 'usar-igualmente',
  ): Observable<Preparacion> {
    return this.enviar(
      claveOperacion(preparacion.id),
      `${URL_PREPARACIONES}/${preparacion.id}/${accion}`,
      {},
      preparacion,
    ).pipe(
      tap({
        error: (error: ErrorApi) => {
          if (error.estado === 409) {
            this.refrescar(preparacion);
          } else if (error.estado === 404) {
            this.refrescar(preparacion, () => {
              if (accion === 'usar-igualmente') {
                this._sinUsarIgualmente.set(true);
              }
            });
          }
        },
      }),
    );
  }

  /** `operada`: la preparación sobre la que se opera (ver `registrar`) */
  private enviar(
    clave: string,
    url: string,
    cuerpo: object,
    operada?: Preparacion,
  ): Observable<Preparacion> {
    return defer(() => {
      if (!this.disponibles() || this.operaciones.has(clave)) {
        return EMPTY;
      }
      this.operaciones.add(clave);
      return this.http.post<Preparacion>(url, cuerpo).pipe(
        tap((preparacion) => this.registrar(preparacion, operada)),
        conErrorApi(),
        tap({ error: (error: ErrorApi) => this.siRechazados(error) }),
        finalize(() => this.operaciones.delete(clave)),
      );
    });
  }

  private refrescar(preparacion: Preparacion, alEncontrarla?: () => void): void {
    this.refrescos.add(
      this.http.get<Preparacion>(`${URL_PREPARACIONES}/${preparacion.id}`).subscribe({
        next: (actual) => {
          alEncontrarla?.();
          this.registrar(actual, preparacion);
        },
        error: (error: unknown) =>
          this.alFallarSeguimiento(preparacion.id, convertirErrorApi(error)),
      }),
    );
  }

  /**
   * `operada` es la que tenía la pantalla al cancelar, reintentar o usarla igualmente: si la respuesta
   * la deja en reposo en otro estado, sale por `terminada$` aunque no se siguiera (usar igualmente una
   * ConFallos la deja Lista y la ficha tiene que pasar a Preparada). Nunca sale dos veces por lo mismo
   */
  private registrar(preparacion: Preparacion, operada?: Preparacion): void {
    // Una respuesta vieja del seguimiento (se registra al final de la vuelta) no puede deshacer lo que
    // ha contestado entretanto un cancelar o un reintentar
    const previa = this._preparaciones().get(preparacion.id);
    if (previa && esAnterior(preparacion, previa)) {
      return;
    }
    this._preparaciones.update((actuales) => new Map(actuales).set(preparacion.id, preparacion));
    // Tras un 403, las respuestas que aún estaban en vuelo no vuelven a armar el seguimiento
    if (preparacion.activa) {
      if (!this._rechazados()) {
        this.seguir(preparacion.id);
      }
      return;
    }
    const seguida = this.seguidas.delete(preparacion.id);
    const conocida = previa ?? operada;
    const cambiada = operada !== undefined && conocida?.estado !== preparacion.estado;
    if (seguida || cambiada) {
      this._terminada.next(preparacion);
    }
  }

  private programar(): void {
    if (
      this.destruido ||
      this.temporizador !== undefined ||
      this.consultando ||
      this.seguidas.size === 0 ||
      this.oculta()
    ) {
      return;
    }
    this.temporizador = setTimeout(() => {
      this.temporizador = undefined;
      this.consultar();
    }, INTERVALO_SEGUIMIENTO_MS);
  }

  private consultar(): void {
    if (this.seguidas.size === 0 || !this.disponibles()) {
      return;
    }
    this.consultando = true;
    // Se registran todas juntas al acabar la vuelta, como en AgentesService
    const respuestas: Preparacion[] = [];
    const peticiones = [...this.seguidas].map((id) =>
      this.http.get<Preparacion>(`${URL_PREPARACIONES}/${id}`).pipe(
        tap((preparacion) => respuestas.push(preparacion)),
        catchError((error: unknown) => {
          this.alFallarSeguimiento(id, convertirErrorApi(error));
          return of(null);
        }),
      ),
    );
    this.peticionSeguimiento = forkJoin(peticiones)
      .pipe(
        finalize(() => {
          this.consultando = false;
          if (!this.destruido) {
            respuestas.forEach((preparacion) => this.registrar(preparacion));
          }
          this.programar();
        }),
      )
      .subscribe();
  }

  /** Un 404 es que ya no existe; otros fallos (sin conexión) se vuelven a probar en 5 s */
  private alFallarSeguimiento(id: number, error: ErrorApi): void {
    if (error.estado === 404) {
      this.seguidas.delete(id);
      const conocida = this._preparaciones().get(id);
      if (conocida) {
        this._perdidas.update((perdidas) => new Map(perdidas).set(id, conocida));
      }
      this._preparaciones.update((actuales) => {
        const sin = new Map(actuales);
        sin.delete(id);
        return sin;
      });
      this._perdida.next(id);
    } else {
      this.siRechazados(error);
    }
  }

  private olvidarPerdidas(candidaturaId: number): void {
    const perdidas = [...this._perdidas().values()];
    if (perdidas.some((p) => p.candidaturaId === candidaturaId)) {
      this._perdidas.set(
        new Map(
          perdidas.filter((p) => p.candidaturaId !== candidaturaId).map((p) => [p.id, p] as const),
        ),
      );
    }
  }

  private alCambiarVisibilidad(): void {
    if (this.oculta()) {
      this.pararTemporizador();
      return;
    }
    if (this.temporizador === undefined && !this.consultando) {
      this.consultar();
    }
  }

  /** Con un 403 deja de seguir y de ofrecer nada. Devuelve si lo era */
  private siRechazados(error: ErrorApi): boolean {
    if (error.estado !== 403) {
      return false;
    }
    this.rechazos++;
    this._rechazados.set(true);
    this.seguidas.clear();
    this.pararTemporizador();
    return true;
  }

  private pararTemporizador(): void {
    clearTimeout(this.temporizador);
    this.temporizador = undefined;
  }

  private oculta(): boolean {
    return this.documento.visibilityState === 'hidden';
  }
}

function claveOperacion(id: number): string {
  return `preparacion:${id}`;
}

/** Entró en su estado antes que la que ya se conoce (o a la vez, pero en un paso anterior) */
function esAnterior(nueva: Preparacion, conocida: Preparacion): boolean {
  const nuevaMs = Date.parse(nueva.fechaEstado);
  const conocidaMs = Date.parse(conocida.fechaEstado);
  return nuevaMs < conocidaMs || (nuevaMs === conocidaMs && nueva.paso < conocida.paso);
}
