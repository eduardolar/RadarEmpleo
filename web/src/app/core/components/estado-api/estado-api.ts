import { Component, computed, ElementRef, inject, viewChild } from '@angular/core';
import { MovilService } from '../../../movil/services/movil.service';
import { FechaActualService } from '../../../shared/services/fecha-actual.service';
import { DatosSinConexionService } from '../../services/datos-sin-conexion.service';
import { SistemaService } from '../../services/sistema.service';
import { textoSinConexion } from '../../utils/texto-sin-conexion';

/** Indicador de si la API responde y en qué modo está (Local o Demo) */
@Component({
  selector: 'app-estado-api',
  templateUrl: './estado-api.html',
  host: { class: 'block' },
})
export class EstadoApi {
  protected readonly sistemaService = inject(SistemaService);
  private readonly movil = inject(MovilService);
  private readonly datosSinConexion = inject(DatosSinConexionService);
  private readonly fechaActual = inject(FechaActualService);

  private readonly indicador = viewChild.required<ElementRef<HTMLElement>>('indicador');

  protected readonly textoSinConexion = computed(() => {
    const ahora = this.fechaActual.ahora();
    return textoSinConexion(this.movil.vinculado(), this.datosSinConexion.copiaDe(ahora), ahora);
  });

  constructor() {
    this.sistemaService.cargarInfoSiFalta();
  }

  protected reintentar(): void {
    this.sistemaService.cargarInfo();
    this.indicador().nativeElement.focus();
  }
}
