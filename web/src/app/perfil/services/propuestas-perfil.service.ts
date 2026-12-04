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
  'El perfil ha cambiado desde que Claude lo leyó: estas propuestas ya no casan con él. Pide otras.';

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
  /**
   * La tanda a la vista. Si el perfil se ha guardado en esta misma página después de leerla (una
   * sección), ya no se puede guardar: se dice antes de marcar nada y no al pulsar «Guardar»
   */
  readonly propuestas = computed(() => {
    const tanda = this._propuestas();
    const perfil = this.perfilService.perfil();
    if (!tanda?.aplicables || !perfil || perfil.hash === tanda.hashPerfil) {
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

  private peticion?: Subscription;
  /** Lo descartado, por si se deshace */
  private descartada: { tanda: PropuestasPerfil; marcadas: ReadonlySet<number> } | null = null;

  /**
   * Al entrar en la página: la última tanda terminada, si aún hay algo que decidir. Las ya guardadas,
   * las descartadas aquí, las de un perfil que ha cambiado y las vacías no se enseñan; si no hay
   * ninguna (404), nada
   */
  cargarUltimas(): void {
    this.pedir(
      URL_PROPUESTAS,
      (p) => p.perfilCambiado || p.propuestas.length === 0 || p.ejecucionId === leerDescartada(),
    );
  }

  /**
   * Las de una ejecución recién terminada: se enseñan aunque ya no valgan, con el porqué. `alLeer`,
   * cuando llegan (para anunciarlo); si fallan, no se llama
   */
  cargar(ejecucionId: number, alLeer?: (propuestas: PropuestasPerfil) => void): void {
    this.pedir(
      `${URL_PROPUESTAS}/${ejecucionId}`,
      (p) => p.ejecucionId === leerDescartada(),
      alLeer,
    );
  }

  /** Al pedir otras: lo de la tanda anterior deja de contar */
  olvidar(): void {
    this.peticion?.unsubscribe();
    this._cargando.set(false);
    this._propuestas.set(null);
    this._error.set(null);
    this._errorGuardar.set(null);
    this.descartada = null;
  }

  /** Al cambiar lo marcado, el error del último intento de guardar ya no viene a cuento */
  marcar(id: number, marcada: boolean): void {
    this._errorGuardar.set(null);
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
    try {
      localStorage.setItem(CLAVE_DESCARTADAS, String(actuales.ejecucionId));
    } catch {
      // Sin almacenamiento (modo privado estricto) solo se olvidan hasta volver a la página
    }
    this.olvidar();
    this.descartada = { tanda: actuales, marcadas };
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
  }

  private pedir(
    url: string,
    ocultar: (propuestas: PropuestasPerfil) => boolean,
    alLeer?: (propuestas: PropuestasPerfil) => void,
  ): void {
    this.peticion?.unsubscribe();
    this._cargando.set(true);
    this._error.set(null);
    this.peticion = this.http.get<PropuestasPerfil>(url).subscribe({
      next: (propuestas) => {
        this._cargando.set(false);
        const ya = propuestas.fechaAplicadas !== null;
        this._propuestas.set(ya || ocultar(propuestas) ? null : propuestas);
        alLeer?.(propuestas);
      },
      error: (respuesta: unknown) => {
        this._cargando.set(false);
        this._propuestas.set(null);
        const error = convertirErrorApi(respuesta);
        // Sin ninguna tanda todavía no hay nada que decir
        if (error.estado !== 404 || url !== URL_PROPUESTAS) {
          this._error.set(error.mensaje);
        }
      },
    });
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
