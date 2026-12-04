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
  host: { class: 'block', '[attr.data-en-conflicto]': "conflicto() ? '' : null" },
})
export class TarjetaPropuesta {
  readonly propuesta = input.required<PropuestaPerfil>();
  readonly marcada = input(false);
  readonly elegible = input(true);
  /** Mientras guarda no se cambia lo marcado */
  readonly bloqueada = input(false);
  /** Por qué no se puede guardar con las demás marcadas: se ve en la tarjeta y describe su casilla */
  readonly conflicto = input<string | null>(null);
  /** El id del mensaje general del fallo, para que la casilla lo lea también */
  readonly detalleConflicto = input<string | null>(null);
  readonly cambio = output<boolean>();

  protected readonly tipo = computed(() => TIPO[this.propuesta().tipo]);
  protected readonly etiqueta = computed(() => `Aceptar: ${describirPropuesta(this.propuesta())}`);
  protected readonly idPorque = computed(() => `propuesta-perfil-${this.propuesta().id}-porque`);
  protected readonly idConflicto = computed(
    () => `propuesta-perfil-${this.propuesta().id}-conflicto`,
  );
  protected readonly describidaPor = computed(() =>
    this.conflicto() === null
      ? this.idPorque()
      : [this.idConflicto(), this.detalleConflicto(), this.idPorque()].filter(Boolean).join(' '),
  );

  /** Un toque en cualquier parte de la tarjeta (menos en la casilla, que ya avisa sola) la cambia */
  protected alPulsarTarjeta(evento: MouseEvent): void {
    const enCasilla = (evento.target as HTMLElement).closest('mat-checkbox') !== null;
    if (!this.elegible() || this.bloqueada() || enCasilla) {
      return;
    }
    this.cambio.emit(!this.marcada());
  }
}
