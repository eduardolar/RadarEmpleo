import { Component, computed, inject } from '@angular/core';
import { ActualizacionService } from '../../../core/services/actualizacion.service';

const TEXTOS = {
  nueva: 'Hay una versión nueva.',
  rota: 'Hay que recargar la app para seguir.',
} as const;

/** La franja de «Hay una versión nueva» con su botón para recargar. Sin versión nueva no ocupa nada */
@Component({
  selector: 'app-aviso-version',
  templateUrl: './aviso-version.html',
  host: { class: 'block md:ml-60' },
})
export class AvisoVersion {
  private readonly actualizacion = inject(ActualizacionService);

  protected readonly aviso = this.actualizacion.aviso;
  protected readonly texto = computed(() => {
    const aviso = this.aviso();
    return aviso === null ? '' : TEXTOS[aviso];
  });

  protected recargar(): void {
    this.actualizacion.recargar();
  }
}
