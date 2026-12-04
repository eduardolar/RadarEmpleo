import { Component, computed, input, output } from '@angular/core';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { CasillaDescritaPor } from '../../../shared/directives/casilla-descrita-por';
import { PropuestaPerfil, TipoPropuesta } from '../../interfaces/propuestas-perfil.interface';
import { describirPropuesta } from '../../utils/agrupar-propuestas';

const TIPO: Record<TipoPropuesta, string> = {
  Cambiar: 'Cambio',
  Anadir: 'Línea nueva',
  Quitar: 'Quitar línea',
};

/**
 * Una propuesta de Claude: lo que hay (tachado), lo que quedaría y el porqué. Con `elegible`, una
 * casilla para aceptarla y toda la tarjeta la cambia; sin él (ya no se pueden guardar) solo se lee
 */
@Component({
  imports: [CasillaDescritaPor, MatCheckboxModule],
  selector: 'app-propuesta-perfil',
  templateUrl: './propuesta-perfil.html',
  host: { class: 'block' },
})
export class TarjetaPropuesta {
  readonly propuesta = input.required<PropuestaPerfil>();
  readonly marcada = input(false);
  readonly elegible = input(true);
  /** Mientras guarda no se cambia lo marcado */
  readonly bloqueada = input(false);
  readonly cambio = output<boolean>();

  protected readonly tipo = computed(() => TIPO[this.propuesta().tipo]);
  protected readonly etiqueta = computed(() => `Aceptar: ${describirPropuesta(this.propuesta())}`);
  protected readonly idPorque = computed(() => `propuesta-perfil-${this.propuesta().id}-porque`);

  /** Un toque en cualquier parte de la tarjeta (menos en la casilla, que ya avisa sola) la cambia */
  protected alPulsarTarjeta(evento: MouseEvent): void {
    const enCasilla = (evento.target as HTMLElement).closest('mat-checkbox') !== null;
    if (!this.elegible() || this.bloqueada() || enCasilla) {
      return;
    }
    this.cambio.emit(!this.marcada());
  }
}
