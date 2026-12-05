import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, linkedSignal, signal } from '@angular/core';
import { defer, EMPTY, finalize, Observable, Subscription, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { conErrorApi, convertirErrorApi } from '../../core/utils/error-api';
import { CODIGOS_PERFIL, Perfil } from '../interfaces/perfil.interface';
import {
  AplicarPropuestas,
  CODIGOS_PROPUESTAS,
  PropuestasPerfil,
} from '../interfaces/propuestas-perfil.interface';
import { PerfilService } from './perfil.service';

const URL_PROPUESTAS = `${environment.apiUrl}/api/perfil/propuestas`;

/** Como lo dice la API cuando el perfil ya no es del que salieron */
export const MOTIVO_PERFIL_CAMBIADO =
  'El perfil ha cambiado desde que Claude lo leyó, así que estas propuestas ya no sirven. Pide otras.';

/** Dónde se apunta la última tanda descartada: la API no guarda que se han descartado */
export const CLAVE_DESCARTADAS = 'radar-empleo.propuestas-perfil-descartadas';

/**
 * Las propuestas de Claude para mejorar el perfil: leerlas, marcar las que se aceptan, guardarlas de
 * una vez o descartarlas. Al guardar, el perfil que vuelve pasa a PerfilService.
 *
 * El error al guardar va aparte del de leer y no se borra al volver a leerlas (tras un 409 se vuelven
 * a pedir para enseñar por qué ya no valen, y el mensaje tiene que seguir a la vista).
 */
@Injectable({ providedIn: 'root' })
export class PropuestasPerfilService {
  private readonly http = inject(HttpClient);
  private readonly perfilService = inject(PerfilService);

  private readonly _propuestas = signal<PropuestasPerfil | null>(null);
  /** El hash del perfil de la página cuando llegó la tanda (puede ser más viejo que el de la tanda) */
  private readonly hashAlLeer = signal<string | null>(null);
  /**
   * La tanda a la vista. Manda lo que dice la API (`aplicables`); solo si el perfil de la página cambia
   * después de leerla (se guarda una sección) deja de poder guardarse, y se dice antes de marcar nada
   */
  readonly propuestas = computed(() => {
    const tanda = this._propuestas();
    const hash = this.perfilService.perfil()?.hash;
    if (
      !tanda?.aplicables ||
      hash === undefined ||
      hash === tanda.hashPerfil ||
      hash === this.hashAlLeer()
    ) {
      return tanda;
    }
    return {
      ...tanda,
      perfilCambiado: true,
      aplicables: false,
      motivoNoAplicables: MOTIVO_PERFIL_CAMBIADO,
    };
  });

  private readonly _cargando = signal(false);
  readonly cargando = this._cargando.asReadonly();

  private readonly _error = signal<string | null>(null);
  readonly error = this._error.asReadonly();

  private readonly _guardando = signal(false);
  readonly guardando = this._guardando.asReadonly();

  private readonly _errorGuardar = signal<string | null>(null);
  readonly errorGuardar = this._errorGuardar.asReadonly();

  /** Las aceptadas: ninguna al llegar otra tanda (cada una se acepta a mano) */
  private readonly _marcadas = linkedSignal<number | undefined, ReadonlySet<number>>({
    source: () => this._propuestas()?.ejecucionId,
    computation: () => new Set(),
  });
  readonly marcadas = this._marcadas.asReadonly();

  /** Las que, según el último 400 al guardar, no se pueden guardar juntas; nada al llegar otra tanda */
  private readonly _enConflicto = linkedSignal<PropuestasPerfil | null, ReadonlySet<number>>({
    source: () => this._propuestas(),
    computation: () => new Set(),
  });
  readonly enConflicto = this._enConflicto.asReadonly();

  private peticion?: Subscription;
  /** Lo descartado, por si se deshace */
  private descartada: {
    tanda: PropuestasPerfil;
    marcadas: ReadonlySet<number>;
    hashAlLeer: string | null;
  } | null = null;

  /**
   * Al entrar en la página: la última tanda terminada, si aún hay algo que decidir. Las ya guardadas,
   * las descartadas aquí y las vacías no se enseñan; si no hay ninguna (204, o 404 de una API antigua),
   * nada. La de un perfil que
   * ha cambiado se enseña una sola vez, con el porqué, para no quitarla sin explicación
   */
  cargarUltimas(): void {
    this.pedir(
      URL_PROPUESTAS,
      (p) => p.propuestas.length === 0 || p.ejecucionId === leerDescartada(),
      (p) => {
        if (p.perfilCambiado) {
          apuntarDescartada(p.ejecucionId);
        }
      },
    );
  }

  /**
   * Las de una ejecución recién terminada: se enseñan aunque ya no valgan, con el porqué. `alLeer`,
   * cuando llegan (para anunciarlo); si fallan, no se llama
   */
  cargar(ejecucionId: number, alLeer?: (propuestas: PropuestasPerfil) => void): void {
    // Aunque se hubiera descartado antes (con su id): la ha pedido quien la está mirando
    this.pedir(`${URL_PROPUESTAS}/${ejecucionId}`, () => false, alLeer);
  }

  /** Al pedir otras: lo de la tanda anterior deja de contar */
  olvidar(conservarDescartada = false): void {
    this.peticion?.unsubscribe();
    this._cargando.set(false);
    this._propuestas.set(null);
    this._error.set(null);
    this._errorGuardar.set(null);
    // Al volver a la página, el «Deshacer» del aviso aún abierto tiene que seguir funcionando
    if (!conservarDescartada) {
      this.descartada = null;
    }
  }

  /** Al cambiar lo marcado, el error del último intento de guardar ya no viene a cuento */
  marcar(id: number, marcada: boolean): void {
    this._errorGuardar.set(null);
    this._enConflicto.set(new Set());
    this._marcadas.update((actuales) => {
      const nuevas = new Set(actuales);
      if (marcada) {
        nuevas.add(id);
      } else {
        nuevas.delete(id);
      }
      return nuevas;
    });
  }

  /** «Descartar todas»: no se vuelven a enseñar (tampoco al volver a la página) salvo que se deshaga */
  descartar(): void {
    const actuales = this._propuestas();
    if (!actuales || this._guardando()) {
      return;
    }
    const marcadas = this._marcadas();
    const hashAlLeer = this.hashAlLeer();
    apuntarDescartada(actuales.ejecucionId);
    this.olvidar();
    this.descartada = { tanda: actuales, marcadas, hashAlLeer };
  }

  /** «Deshacer» tras descartar: vuelven, con lo que estaba marcado */
  recuperarDescartadas(): void {
    const descartada = this.descartada;
    if (!descartada || this._propuestas() !== null) {
      return;
    }
    this.descartada = null;
    try {
      localStorage.removeItem(CLAVE_DESCARTADAS);
    } catch {
      // Sin almacenamiento no había nada apuntado
    }
    this.hashAlLeer.set(descartada.hashAlLeer);
    this._propuestas.set(descartada.tanda);
    // Se lee antes de ponerlas: si no, al leerla se recalcularía por la tanda nueva y saldrían vacías
    this._marcadas();
    this._marcadas.set(descartada.marcadas);
  }

  /**
   * Guarda las marcadas de una vez. Bien: el perfil nuevo pasa a PerfilService y la tanda se cierra.
   * Mal: el mensaje queda en `errorGuardar` y llega a quien se suscribe; si el perfil ha cambiado o
   * ya se guardaron, se vuelven a leer perfil y propuestas. Sin nada marcado no manda nada
   */
  guardar(): Observable<Perfil> {
    return defer(() => {
      const actuales = this.propuestas();
      const ids = [...this._marcadas()].sort((a, b) => a - b);
      if (!actuales?.aplicables || ids.length === 0 || this._guardando()) {
        return EMPTY;
      }
      this._guardando.set(true);
      this._errorGuardar.set(null);
      this._enConflicto.set(new Set());
      const cuerpo: AplicarPropuestas = { hash: actuales.hashPerfil, ids };
      return this.http
        .post<Perfil>(`${URL_PROPUESTAS}/${actuales.ejecucionId}/aplicar`, cuerpo)
        .pipe(
          tap((perfil) => {
            this.perfilService.ponerGuardado(perfil);
            this._propuestas.set(null);
          }),
          conErrorApi(),
          tap({ error: (error: ErrorApi) => this.alFallarGuardar(actuales.ejecucionId, error) }),
          finalize(() => this._guardando.set(false)),
        );
    });
  }

  private alFallarGuardar(ejecucionId: number, error: ErrorApi): void {
    switch (error.codigo) {
      case CODIGOS_PERFIL.guardadoSinComprobar:
        // Se ha guardado: no es un error, es el aviso del perfil
        this._propuestas.set(null);
        this.perfilService.cargarConAviso(error.mensaje);
        return;
      case CODIGOS_PERFIL.cambiado:
      case CODIGOS_PROPUESTAS.yaAplicadas:
        this.perfilService.cargar();
        this.cargar(ejecucionId);
        break;
      case CODIGOS_PROPUESTAS.sinPropuestas:
        this._propuestas.set(null);
        break;
    }
    // La ejecución ya no existe: sus propuestas tampoco
    if (error.estado === 404) {
      this._propuestas.set(null);
    }
    // Un 400 trae en «ids» qué sección y qué línea romperían el perfil
    const porLinea = error.errores['ids'] ?? [];
    this._errorGuardar.set(porLinea.length > 0 ? porLinea.join(' ') : error.mensaje);
    this._enConflicto.set(new Set(error.propuestasEnConflicto ?? []));
  }

  private pedir(
    url: string,
    ocultar: (propuestas: PropuestasPerfil) => boolean,
    alLeer?: (propuestas: PropuestasPerfil) => void,
  ): void {
    this.peticion?.unsubscribe();
    this._cargando.set(true);
    this._error.set(null);
    this.peticion = this.http.get<PropuestasPerfil | null>(url).subscribe({
      next: (propuestas) => {
        this._cargando.set(false);
        // Sin ninguna tanda la última llega vacía (204): no hay nada que enseñar
        if (propuestas === null) {
          this._propuestas.set(null);
          return;
        }
        const ya = propuestas.fechaAplicadas !== null;
        const hash = this.perfilService.perfil()?.hash ?? null;
        this.hashAlLeer.set(hash);
        this._propuestas.set(ya || ocultar(propuestas) ? null : propuestas);
        // Claude leyó un perfil más nuevo que el de la página (cambiado fuera): se pone al día
        const vista = this._propuestas();
        if (vista?.aplicables && hash !== null && hash !== vista.hashPerfil) {
          this.perfilService.cargar();
        }
        // Solo se avisa de lo que queda a la vista: una tanda escondida no se anuncia
        if (this._propuestas() === propuestas) {
          alLeer?.(propuestas);
        }
      },
      error: (respuesta: unknown) => {
        this._cargando.set(false);
        this._propuestas.set(null);
        const error = convertirErrorApi(respuesta);
        // Al entrar, sin ninguna tanda (404 de una API antigua) o con la última ilegible (409) no hay nada que decir
        const alEntrar = url === URL_PROPUESTAS;
        const sinNada = error.estado === 404 || error.codigo === CODIGOS_PROPUESTAS.sinPropuestas;
        if (!alEntrar || !sinNada) {
          this._error.set(error.mensaje);
        }
      },
    });
  }
}

function apuntarDescartada(ejecucionId: number): void {
  try {
    localStorage.setItem(CLAVE_DESCARTADAS, String(ejecucionId));
  } catch {
    // Sin almacenamiento (modo privado estricto) solo se olvidan hasta volver a la página
  }
}

function leerDescartada(): number | null {
  try {
    const valor = Number(localStorage.getItem(CLAVE_DESCARTADAS));
    return Number.isInteger(valor) && valor > 0 ? valor : null;
  } catch {
    return null;
  }
}
