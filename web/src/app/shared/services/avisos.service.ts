import { DestroyRef, inject, Injectable } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { AvisoDeshacer, DatosAvisoDeshacer } from '../components/aviso-deshacer/aviso-deshacer';
import { AvisoSuelto, DatosAvisoSuelto } from '../components/aviso-suelto/aviso-suelto';

/** Lo que dura a la vista un aviso con «Deshacer»: da tiempo a ver el cambio y arrepentirse */
export const DURACION_DESHACER_MS = 8000;

/** Botón opcional de un aviso: «Añadir nota», «Ver ficha»... */
export interface AccionAviso {
  texto: string;
  alPulsar: () => void;
}

/** Avisos cortos abajo de la pantalla (snackbar de Material). El snackbar ya los anuncia al lector de pantalla */
@Injectable({ providedIn: 'root' })
export class AvisosService {
  private readonly snackBar = inject(MatSnackBar);
  /** Los avisos sueltos que esperan a que se cierre el que está a la vista */
  private readonly cola: (() => void)[] = [];
  private esperando = false;
  private destruido = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.destruido = true;
      this.cola.length = 0;
    });
  }

  /** Con acción dura más: da tiempo a leerlo y a pulsar el botón (8 s, como los errores) */
  exito(mensaje: string, accion?: AccionAviso): void {
    if (!accion) {
      this.snackBar.open(mensaje, undefined, { duration: 3000 });
      return;
    }
    this.snackBar
      .open(mensaje, accion.texto, { duration: 8000 })
      .onAction()
      .subscribe(() => accion.alPulsar());
  }

  /**
   * Aviso de un cambio con el botón «Deshacer» (y Ctrl+Z mientras se ve) y, si se pasa, otra acción.
   * Si `deshacer` devuelve false, el aviso sigue abierto y pide esperar
   */
  deshacible(mensaje: string, deshacer: () => boolean, otra?: AccionAviso): void {
    this.snackBar.openFromComponent<AvisoDeshacer, DatosAvisoDeshacer>(AvisoDeshacer, {
      data: { mensaje, deshacer, otra },
      duration: DURACION_DESHACER_MS,
    });
  }

  /** Algo que no ha fallado pero pide leerlo con calma y decidir: dura como un error, sin su tono */
  neutroLargo(mensaje: string): void {
    this.snackBar.open(mensaje, 'Cerrar', { duration: 8000 });
  }

  /**
   * Los errores se quedan más tiempo y se pueden cerrar: suelen ser largos. Con acción («Ver ficha»), su
   * botón sustituye a «Cerrar»
   */
  error(mensaje: string, accion?: AccionAviso): void {
    const aviso = this.snackBar.open(mensaje, accion?.texto ?? 'Cerrar', {
      duration: 8000,
      panelClass: 'aviso-error',
      politeness: 'assertive',
    });
    if (accion) {
      aviso.onAction().subscribe(() => accion.alPulsar());
    }
  }

  /**
   * Un aviso de algo que ha pasado solo (no lo ha pedido quien usa la app): no pisa el que esté a la
   * vista (un «Deshacer», otro aviso suelto), sino que espera a que se cierre; no caduca y lleva su
   * acción y «Cerrar». Si lo tapa un aviso de lo que hace el usuario (que nunca espera), vuelve después.
   * `error` se anuncia en seguida y con el estilo de error; `neutro`, con educación
   */
  suelto(mensaje: string, accion: AccionAviso, tono: 'neutro' | 'error'): void {
    this.cola.push(() => this.abrirSuelto({ mensaje, accion }, tono));
    this.siguienteSuelto();
  }

  private abrirSuelto(datos: DatosAvisoSuelto, tono: 'neutro' | 'error'): void {
    const error = tono === 'error';
    this.snackBar
      .openFromComponent<AvisoSuelto, DatosAvisoSuelto>(AvisoSuelto, {
        data: datos,
        panelClass: error ? 'aviso-error' : undefined,
        politeness: error ? 'assertive' : 'polite',
      })
      .afterDismissed()
      .subscribe(({ dismissedByAction }) => {
        // Sin acción es que lo ha tapado otro aviso: vuelve en cuanto se cierre
        if (!dismissedByAction) {
          this.cola.unshift(() => this.abrirSuelto(datos, tono));
        }
        this.siguienteSuelto();
      });
  }

  private siguienteSuelto(): void {
    if (this.destruido || this.esperando || this.cola.length === 0) {
      return;
    }
    const abierto = this.snackBar._openedSnackBarRef;
    if (abierto) {
      this.esperando = true;
      abierto.afterDismissed().subscribe(() => {
        this.esperando = false;
        this.siguienteSuelto();
      });
      return;
    }
    this.cola.shift()!();
  }
}
