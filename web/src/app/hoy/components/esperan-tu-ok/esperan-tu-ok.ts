import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SistemaService } from '../../../core/services/sistema.service';
import { EnvioEsperaTuOk } from '../../interfaces/panel-hoy.interface';
import { textoEsperaTuOk } from '../../utils/esperan-tu-ok';
import { FlechaTarjeta } from '../flecha-tarjeta/flecha-tarjeta';

/** Lo que se dice en el móvil, donde los envíos solo se ven */
export const TEXTO_CONFIRMALO_EN_EL_PC = 'Confírmalo en el PC.';

/**
 * «Esperan tu OK» de Inicio: los envíos que esperan a Eduardo (un correo sin enviar, una solicitud que
 * termina él, una con ayuda o sin confirmar). Cada fila lleva a la ficha; en el móvil la ficha está en
 * lectura, así que el bloque lo dice
 */
@Component({
  imports: [RouterLink, FlechaTarjeta],
  selector: 'app-esperan-tu-ok',
  templateUrl: './esperan-tu-ok.html',
  host: { class: 'block' },
})
export class EsperanTuOk {
  private readonly sistema = inject(SistemaService);

  readonly envios = input.required<EnvioEsperaTuOk[]>();

  /** Hasta saberlo, como en el PC: es lo que pasa casi siempre */
  protected readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);
  protected readonly textoMovil = TEXTO_CONFIRMALO_EN_EL_PC;
  protected readonly texto = textoEsperaTuOk;
}
