import { Component, computed, inject } from '@angular/core';
import { SistemaService } from '../../../core/services/sistema.service';
import { CabeceraPagina } from '../../../shared/components/cabecera-pagina/cabecera-pagina';
import { TarjetaEnlace } from '../../components/tarjeta-enlace/tarjeta-enlace';

@Component({
  imports: [CabeceraPagina, TarjetaEnlace],
  selector: 'app-mas-page',
  templateUrl: './mas-page.component.html',
})
export default class MasPageComponent {
  private readonly sistema = inject(SistemaService);

  // Sin agentes (el móvil, la demo, apagados) la tarjeta no sale: llevaría a una página sin nada que ver
  protected readonly conAgentes = computed(() => this.sistema.info()?.agentesDisponibles === true);
  // En la demo no se importa: la tarjeta llevaría a una página sin nada que hacer
  protected readonly conImportacion = computed(() => !this.sistema.demo());
  protected readonly descripcion = computed(() => {
    const partes = ['Perfil', 'estadísticas'];
    if (this.conImportacion()) {
      partes.push('importación');
    }
    partes.push('ajustes');
    if (this.conAgentes()) {
      partes.push('agentes');
    }
    return `${partes.slice(0, -1).join(', ')} y ${partes.at(-1)}.`;
  });

  constructor() {
    this.sistema.cargarInfoSiFalta();
  }
}
