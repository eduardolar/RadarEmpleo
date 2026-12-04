import { DestroyRef, inject, Injectable } from '@angular/core';
import { MatSnackBar, MatSnackBarRef } from '@angular/material/snack-bar';
import { AvisoDeshacer, DatosAvisoDeshacer } from '../components/aviso-deshacer/aviso-deshacer';
import { AvisoSuelto, DatosAvisoSuelto } from '../components/aviso-suelto/aviso-suelto';

/** Lo que dura a la vista un aviso con «Deshacer»: da tiempo a ver el cambio y arrepentirse */
export const DURACION_DESHACER_MS = 8000;

/** Cuántos avisos sueltos esperan como mucho: si llegan más, se pierde el más viejo */
export const TOPE_COLA_SUELTOS = 3;

/** Botón opcional de un aviso: «Añadir nota», «Ver ficha»... */
export interface AccionAviso {
  texto: string;
  alPulsar: () => void;
}

/** Un aviso suelto: lo que lo identifica, si sigue teniendo sentido y cómo abrirlo */
export interface AvisoSueltoPedido {
  /** Uno nuevo con la misma clave sustituye al que espera o al que está a la vista */
  clave: string;
  mensaje: string;
  accion: AccionAviso;
  tono: 'neutro' | 'error';
  /** Se mira justo antes de enseñarlo: si ya no vale (estás en su ficha…), se descarta */
  vigente: () => boolean;
}

/** En la cola, uno que vuelve tras quedar tapado ya se anunció */
type SueltoEnCola = AvisoSueltoPedido & { vuelve?: boolean };

/** Avisos cortos abajo de la pantalla (snackbar de Material). El snackbar ya los anuncia al lector de pantalla */
@Injectable({ providedIn: 'root' })
export class AvisosService {
  private readonly snackBar = inject(MatSnackBar);
  /** Los avisos sueltos que esperan a que se cierre el que está a la vista */
  private readonly cola: SueltoEnCola[] = [];
  private _abierto: MatSnackBarRef<unknown> | null = null;
  /** El suelto a la vista, para sustituirlo si llega otro con su clave */
  private sueltoVisible: { pedido: AvisoSueltoPedido; ref: MatSnackBarRef<unknown> } | null = null;
  private destruido = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.destruido = true;
      this.cola.length = 0;
    });
  }

  /** El aviso a la vista (todos pasan por aquí); null si no hay ninguno */
  get abierto(): MatSnackBarRef<unknown> | null {
    return this._abierto;
  }

  /** Con acción dura más: da tiempo a leerlo y a pulsar el botón (8 s, como los errores) */
  exito(mensaje: string, accion?: AccionAviso): void {
    if (!accion) {
      this.seguir(this.snackBar.open(mensaje, undefined, { duration: 3000 }));
      return;
    }
    this.seguir(this.snackBar.open(mensaje, accion.texto, { duration: 8000 }))
      .onAction()
      .subscribe(() => accion.alPulsar());
  }

  /**
   * Aviso de un cambio con el botón «Deshacer» (y Ctrl+Z mientras se ve) y, si se pasa, otra acción.
   * Si `deshacer` devuelve false, el aviso sigue abierto y pide esperar
   */
  deshacible(mensaje: string, deshacer: () => boolean, otra?: AccionAviso): void {
    this.seguir(
      this.snackBar.openFromComponent<AvisoDeshacer, DatosAvisoDeshacer>(AvisoDeshacer, {
        data: { mensaje, deshacer, otra },
        duration: DURACION_DESHACER_MS,
      }),
    );
  }

  /** Algo que no ha fallado pero pide leerlo con calma y decidir: dura como un error, sin su tono */
  neutroLargo(mensaje: string): void {
    this.seguir(this.snackBar.open(mensaje, 'Cerrar', { duration: 8000 }));
  }

  /** Los errores se quedan más tiempo y se pueden cerrar: suelen ser largos */
  error(mensaje: string): void {
    this.seguir(
      this.snackBar.open(mensaje, 'Cerrar', {
        duration: 8000,
        panelClass: 'aviso-error',
        politeness: 'assertive',
      }),
    );
  }

  /**
   * Un aviso de algo que ha pasado solo (no lo ha pedido quien usa la app): no pisa el que esté a la
   * vista (un «Deshacer», otro aviso suelto), sino que espera a que se cierre; no caduca y lleva su
   * acción y «Cerrar». Si lo tapa un aviso de lo que hace el usuario (que nunca espera), vuelve después,
   * ya sin urgencia. `error` se anuncia en seguida y con el estilo de error; `neutro`, con educación
   */
  suelto(pedido: AvisoSueltoPedido): void {
    // El de la vista ya no vale: entra el nuevo en su turno, el primero
    const estabaALaVista = this.quitarVisible(pedido.clave);
    const repetido = this.cola.findIndex((p) => p.clave === pedido.clave);
    if (estabaALaVista) {
      if (repetido >= 0) {
        this.cola.splice(repetido, 1);
      }
      this.cola.unshift(pedido);
    } else if (repetido >= 0) {
      this.cola[repetido] = pedido;
    } else {
      this.cola.push(pedido);
    }
    if (this.cola.length > TOPE_COLA_SUELTOS) {
      this.cola.splice(estabaALaVista ? 1 : 0, 1);
    }
    this.siguienteSuelto();
  }

  /** Quita el aviso suelto de esa clave, esté a la vista o esperando (ya no tiene nada que contar) */
  descartar(clave: string): void {
    this.quitarVisible(clave);
    const enCola = this.cola.findIndex((p) => p.clave === clave);
    if (enCola >= 0) {
      this.cola.splice(enCola, 1);
    }
  }

  /** Cierra el suelto a la vista si es de esa clave, sin que vuelva a la cola */
  private quitarVisible(clave: string): boolean {
    const visible = this.sueltoVisible;
    if (visible?.pedido.clave !== clave) {
      return false;
    }
    this.sueltoVisible = null;
    visible.ref.dismiss();
    return true;
  }

  private seguir<T>(ref: MatSnackBarRef<T>): MatSnackBarRef<T> {
    this._abierto = ref;
    ref.afterDismissed().subscribe(() => {
      if (this._abierto === ref) {
        this._abierto = null;
        this.siguienteSuelto();
      }
    });
    return ref;
  }

  private abrirSuelto(pedido: AvisoSueltoPedido, vuelve: boolean): void {
    const error = pedido.tono === 'error';
    const ref = this.snackBar.openFromComponent<AvisoSuelto, DatosAvisoSuelto>(AvisoSuelto, {
      data: { mensaje: pedido.mensaje, accion: pedido.accion },
      panelClass: error ? 'aviso-error' : undefined,
      // Uno que vuelve tras quedar tapado ya se anunció: no interrumpe otra vez
      politeness: error && !vuelve ? 'assertive' : 'polite',
    });
    this.sueltoVisible = { pedido, ref };
    ref.afterDismissed().subscribe(({ dismissedByAction }) => {
      const sigueSiendoEl = this.sueltoVisible?.ref === ref;
      if (sigueSiendoEl) {
        this.sueltoVisible = null;
      }
      // Sin acción y sin sustituir es que lo ha tapado otro aviso: vuelve en cuanto se cierre
      if (!dismissedByAction && sigueSiendoEl && !this.destruido) {
        this.cola.unshift({ ...pedido, vuelve: true });
      }
    });
    this.seguir(ref);
  }

  private siguienteSuelto(): void {
    if (this.destruido || this._abierto !== null) {
      return;
    }
    let pedido = this.cola.shift();
    while (pedido && !pedido.vigente()) {
      pedido = this.cola.shift();
    }
    if (pedido) {
      this.abrirSuelto(pedido, pedido.vuelve === true);
    }
  }
}
