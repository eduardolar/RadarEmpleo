import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, linkedSignal, signal } from '@angular/core';
import { catchError, defer, EMPTY, finalize, map, Observable, of, Subscription, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { conErrorApi, convertirErrorApi } from '../../core/utils/error-api';
import {
  AplicarImportacion,
  ResultadoAplicacion,
  VistaPreviaImportacion,
} from '../interfaces/importacion.interface';
import { clavesPorDefecto, filasAplicables } from '../utils/resumen-importacion';

const URL_IMPORTACION = `${environment.apiUrl}/api/importacion`;

/** Una extracción que ya no vale (la API no la encuentra, el registro ha cambiado, no terminó bien...) */
const EXTRACCION_NO_VALE: ReadonlySet<number> = new Set([403, 404, 409]);

/**
 * La extracción ya no vale y se ha vuelto a la tabla. `yaAvisado`: venía de un 409 al aplicar, cuyo
 * mensaje ya enseña quien aplica
 */
export type AlNoValerExtraccion = (mensaje: string, yaAvisado: boolean) => void;

interface ExtraccionPedida {
  id: number;
  alNoValer: AlNoValerExtraccion;
}

function urlCombinada(ejecucionId: number): string {
  return `${URL_IMPORTACION}/extraccion/${ejecucionId}/previsualizar`;
}

/**
 * Importación del registro: la vista previa (de la tabla o, tras extraer con Claude, de la tabla más el texto
 * libre) en signals y aplicarla. Al aplicar solo van el origen, la ejecución, el hash del registro leído y las
 * claves elegidas: el servidor vuelve a leer el registro y rehace el lote. Al aplicar bien o con un 409 (por ejemplo,
 * el registro ha cambiado), se vuelve a pedir la misma vista previa; si era la combinada y la extracción ya no
 * vale, la de la tabla. Lo que se desmarcó sigue sin marcar en la vista nueva si la fila sigue en ella.
 */
@Injectable({ providedIn: 'root' })
export class ImportacionService {
  private readonly http = inject(HttpClient);

  private readonly _vistaPrevia = signal<VistaPreviaImportacion | null>(null);
  readonly vistaPrevia = this._vistaPrevia.asReadonly();

  private readonly _cargando = signal(false);
  readonly cargando = this._cargando.asReadonly();

  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();

  private readonly _aplicando = signal(false);
  readonly aplicando = this._aplicando.asReadonly();

  /**
   * Las aplicables que se han desmarcado a mano: al volver a leer (también tras un 409) siguen sin marcar
   * mientras su clave siga en la vista. Vale igual para la tabla y para la vista combinada: la clave de una
   * fila es la misma en las dos, y al pasar de una a otra lo desmarcado se conserva. Las marcadas a mano no
   * se recuerdan: una con aviso se vuelve a mirar
   */
  private desmarcadas: ReadonlySet<string> = new Set();

  /**
   * Las claves que se aplicarán. Cada vista previa nueva (otro hash, otra extracción) vuelve a las de por
   * defecto, menos las `desmarcadas`
   */
  private readonly _elegidas = linkedSignal<ReadonlySet<string>>(() =>
    clavesPorDefecto(this._vistaPrevia()?.filas ?? [], this.desmarcadas),
  );
  readonly elegidas = this._elegidas.asReadonly();

  /** La extracción de la vista pedida (o de la que se pedirá al volver a leer); null con la tabla */
  private readonly _extraccion = signal<ExtraccionPedida | null>(null);
  readonly extraccionId = computed(() => this._extraccion()?.id ?? null);

  private peticionVista?: Subscription;

  /** La de la tabla. Borra antes la vista previa anterior: aplicar un lote desfasado no debe estar al alcance */
  previsualizar(): void {
    this._extraccion.set(null);
    this.pedirVista(`${URL_IMPORTACION}/tabla/previsualizar`, null);
  }

  /**
   * La tabla más lo que ha leído Claude en el texto libre. Si la extracción ya no vale (403, 404 o 409), pide
   * la de la tabla y pasa el mensaje de la API a `alNoValer`
   */
  previsualizarExtraccion(ejecucionId: number, alNoValer: AlNoValerExtraccion): void {
    this.apuntarExtraccion(ejecucionId, alNoValer);
    this.leerOtraVez(false);
  }

  /** Sin pedir nada ahora: la próxima vez que se vuelva a leer (también al acabar de aplicar) será la combinada */
  apuntarExtraccion(ejecucionId: number, alNoValer: AlNoValerExtraccion): void {
    this._extraccion.set({ id: ejecucionId, alNoValer });
  }

  /** Deja de apuntar la extracción (y su aviso), sin pedir nada: la página que la apuntó se ha cerrado */
  olvidarExtraccion(): void {
    this._extraccion.set(null);
  }

  /** Vuelve a pedir la misma vista previa: la de la tabla o la combinada */
  volverALeer(): void {
    this.leerOtraVez(false);
  }

  /** Si la vista combinada de esa extracción se puede pedir, sin tocar la que se enseña */
  extraccionVale(ejecucionId: number): Observable<boolean> {
    return this.http.post<unknown>(urlCombinada(ejecucionId), {}).pipe(
      map(() => true),
      catchError(() => of(false)),
    );
  }

  /**
   * Marca o desmarca esas claves para aplicar. Solo valen las de filas aplicables de la vista actual, y
   * mientras guarda no se cambia nada: el lote que se está guardando ya salió con las de antes
   */
  elegir(claves: readonly string[], marcadas: boolean): void {
    if (this._aplicando()) {
      return;
    }
    const aplicables = new Set(
      filasAplicables(this._vistaPrevia()?.filas ?? []).map((f) => f.clave),
    );
    const elegidas = new Set(this._elegidas());
    const desmarcadas = new Set(this.desmarcadas);
    for (const clave of claves.filter((c) => aplicables.has(c))) {
      if (marcadas) {
        elegidas.add(clave);
        desmarcadas.delete(clave);
      } else {
        elegidas.delete(clave);
        desmarcadas.add(clave);
      }
    }
    this._elegidas.set(elegidas);
    this.desmarcadas = desmarcadas;
  }

  /** Añade las nuevas y las que cambian de estado elegidas. No hace nada si no hay ninguna o ya está guardando */
  aplicar(): Observable<ResultadoAplicacion> {
    return defer(() => {
      const vista = this._vistaPrevia();
      const elegidas = this._elegidas();
      const claves = filasAplicables(vista?.filas ?? [])
        .filter((f) => elegidas.has(f.clave))
        .map((f) => f.clave);
      if (!vista || claves.length === 0 || this._aplicando()) {
        return EMPTY;
      }

      this._aplicando.set(true);
      const peticion: AplicarImportacion = {
        origen: vista.origen,
        ejecucionId: vista.ejecucionId,
        hashRegistro: vista.hashRegistro,
        claves,
      };
      return this.http.post<ResultadoAplicacion>(`${URL_IMPORTACION}/lote/aplicar`, peticion).pipe(
        tap(() => this.leerOtraVez(false)),
        conErrorApi(),
        // Un 409 es que el registro ha cambiado u otra pestaña se ha adelantado: la vista previa ya no vale
        tap({
          error: (error: ErrorApi) => {
            if (error.estado === 409) {
              this.leerOtraVez(true);
            } else if (this.extraccionId() !== vista.ejecucionId) {
              // Se apuntó una extracción mientras guardaba: la vista que queda ya no es la que se volvería a leer
              this.leerOtraVez(false);
            }
          },
        }),
        finalize(() => this._aplicando.set(false)),
      );
    });
  }

  private leerOtraVez(yaAvisado: boolean): void {
    const extraccion = this._extraccion();
    if (extraccion === null) {
      this.previsualizar();
      return;
    }
    this.pedirVista(urlCombinada(extraccion.id), {}, (error) => {
      if (!EXTRACCION_NO_VALE.has(error.estado)) {
        return false;
      }
      this.previsualizar();
      extraccion.alNoValer(error.mensaje, yaAvisado);
      return true;
    });
  }

  /** `siFalla` devuelve true si ya se ha ocupado del error; si no, se deja para enseñarlo */
  private pedirVista(
    url: string,
    cuerpo: object | null,
    siFalla?: (error: ErrorApi) => boolean,
  ): void {
    this.peticionVista?.unsubscribe();
    this._vistaPrevia.set(null);
    this._cargando.set(true);
    this._error.set(null);

    this.peticionVista = this.http.post<VistaPreviaImportacion>(url, cuerpo).subscribe({
      next: (vista) => {
        // Antes de dar la vista: `_elegidas` se calcula con ellas. Una fila que ya no viene se olvida
        const aplicables = new Set(filasAplicables(vista.filas).map((f) => f.clave));
        this.desmarcadas = new Set([...this.desmarcadas].filter((c) => aplicables.has(c)));
        this._vistaPrevia.set(vista);
        this._cargando.set(false);
      },
      error: (error: unknown) => {
        const errorApi = convertirErrorApi(error);
        this._cargando.set(false);
        if (!siFalla?.(errorApi)) {
          this._error.set(errorApi.mensaje);
        }
      },
    });
  }
}
