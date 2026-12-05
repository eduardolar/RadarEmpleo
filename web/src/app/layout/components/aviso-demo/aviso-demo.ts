import { Component, computed, inject } from '@angular/core';
import { SistemaService } from '../../../core/services/sistema.service';
import { TEXTO_AVISO_DEMO } from '../../../agentes/utils/textos-ejecucion';

/** La franja fija de arriba que dice que es la demo. En modo Local no sale */
@Component({
  selector: 'app-aviso-demo',
  templateUrl: './aviso-demo.html',
  host: { class: 'contents' },
})
export class AvisoDemo {
  private readonly sistemaService = inject(SistemaService);

  protected readonly demo = computed(() => this.sistemaService.info()?.modo === 'Demo');
  protected readonly texto = TEXTO_AVISO_DEMO;

  constructor() {
    // Desde cualquier pantalla: no todas preguntan por el modo
    this.sistemaService.cargarInfoSiFalta();
  }
}
