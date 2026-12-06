import { Component, computed, input, output } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { diaCorto, diaLargo } from '../../../shared/utils/fechas-madrid';
import { ResumenHoy as DatosResumen } from '../../interfaces/panel-hoy.interface';
import { diasCalendario, siguienteFueraDeSemana } from '../../utils/dias-semana';
import { FlechaTarjeta } from '../flecha-tarjeta/flecha-tarjeta';

// Una tarjeta del mosaico: borde de 2 px, el encabezado arriba y la cifra abajo
const CLASES_CAJA_FIJA =
  'flex min-w-0 flex-col justify-between gap-4 rounded-2xl border-2 border-trazo p-4';
// Una cifra que se puede pulsar: toda la tarjeta es la zona de toque (el ::after del enlace o del
// botón la cubre). Como las tarjetas-enlace de Más: sombra dura que se levanta al pasar el ratón y se
// hunde al pulsar, y el anillo de foco alrededor de la tarjeta
const CLASES_CAJA_PULSABLE =
  CLASES_CAJA_FIJA +
  ' group relative min-h-32 shadow-dura transition-[translate,box-shadow] duration-100 hover:-translate-x-0.5 hover:-translate-y-0.5 hover:shadow-dura-lg has-focus-visible:ring-3 has-focus-visible:ring-primary has-focus-visible:ring-offset-2 has-focus-visible:ring-offset-surface has-active:translate-x-1 has-active:translate-y-1 has-active:shadow-none motion-reduce:transition-none motion-reduce:hover:translate-none motion-reduce:has-active:translate-none';
const CLASES_CIFRA_PULSABLE =
  "cursor-pointer text-left outline-none after:absolute after:inset-0 after:content-['']";
// La cifra grande, en la letra de los titulares
const CLASES_NUMERO = 'font-display text-5xl leading-none font-extrabold tracking-tight';

/**
 * El resumen de Hoy: tres cifras (candidaturas activas, entrevistas pendientes de esta semana y tasa de
 * respuesta) y la semana de lunes a domingo con una marca en los días con algo pendiente. Las cifras
 * llevan a donde se ve el detalle y los días filtran la lista; el filtro lo guarda la página.
 */
@Component({
  imports: [RouterLink, MatButtonModule, FlechaTarjeta],
  selector: 'app-resumen-hoy',
  templateUrl: './resumen-hoy.html',
  host: { class: 'block' },
})
export class ResumenHoy {
  readonly resumen = input.required<DatosResumen>();
  /** El día de Madrid de hoy, como «2026-11-13» */
  readonly hoy = input.required<string>();
  /** El día por el que se está filtrando la lista, si lo hay */
  readonly diaElegido = input<string | null>(null);
  /** Hay entrevistas pendientes esta semana: la cifra de las entrevistas se puede pulsar */
  readonly entrevistasFiltrables = input(false);
  /** La lista ya enseña solo las entrevistas de esta semana */
  readonly entrevistasFiltradas = input(false);

  /** Se ha pulsado un día («2026-11-18») del calendario o el de «Lo siguiente» */
  readonly elegirDia = output<string>();
  readonly filtrarEntrevistas = output<void>();

  protected readonly clasesCaja = CLASES_CAJA_PULSABLE;
  protected readonly clasesCajaFija = CLASES_CAJA_FIJA;
  protected readonly clasesCifra = CLASES_CIFRA_PULSABLE;
  protected readonly clasesNumero = CLASES_NUMERO;

  protected readonly dias = computed(() => diasCalendario(this.resumen().semana, this.hoy()));

  /** «Lo siguiente», cuando cae pasada esta semana: el día para pulsar, para ver y para leer */
  protected readonly siguiente = computed(() => {
    const { semana, siguienteDia } = this.resumen();
    const dia = siguienteFueraDeSemana(semana, this.hoy(), siguienteDia);
    return dia === null ? null : { dia, corto: diaCorto(dia), largo: diaLargo(dia) };
  });
}
