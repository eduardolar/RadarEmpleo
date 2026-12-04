import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_SNACK_BAR_DATA, MatSnackBarModule, MatSnackBarRef } from '@angular/material/snack-bar';
import type { AccionAviso } from '../../services/avisos.service';

export interface DatosAvisoSuelto {
  mensaje: string;
  accion: AccionAviso;
}

/**
 * Aviso de algo que ha pasado solo (una preparación que termina en otra pantalla): con su acción y
 * «Cerrar», y sin caducar, para que dé tiempo a leerlo y pulsar con el teclado o el lector de pantalla.
 * Los dos botones lo cierran «con acción»: así se distingue de cuando lo tapa otro aviso
 */
@Component({
  imports: [MatButtonModule, MatSnackBarModule],
  selector: 'app-aviso-suelto',
  templateUrl: './aviso-suelto.html',
})
export class AvisoSuelto {
  protected readonly datos = inject<DatosAvisoSuelto>(MAT_SNACK_BAR_DATA);
  private readonly referencia = inject<MatSnackBarRef<AvisoSuelto>>(MatSnackBarRef);
  private usado = false;

  protected pulsar(): void {
    if (this.cerrar()) {
      this.datos.accion.alPulsar();
    }
  }

  /** Devuelve si lo ha cerrado ahora (un segundo clic ya no hace nada) */
  protected cerrar(): boolean {
    if (this.usado) {
      return false;
    }
    this.usado = true;
    this.referencia.dismissWithAction();
    return true;
  }
}
