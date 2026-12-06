import { Component } from '@angular/core';

/**
 * La flecha de lo que se pulsa en Inicio (las tarjetas de cifras y las filas de las enviadas sin
 * respuesta): un adorno que se mueve un poco al pasar el ratón por el `group` que la contiene. Toma el
 * color del texto
 */
@Component({
  selector: 'app-flecha-tarjeta',
  templateUrl: './flecha-tarjeta.html',
  host: { class: 'inline-flex shrink-0' },
})
export class FlechaTarjeta {}
