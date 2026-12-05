import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ModoEjecucion } from '../../../core/interfaces/sistema-info.interface';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import MasPageComponent from './mas-page.component';

describe('MasPageComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function pintar(agentesDisponibles: boolean, modo: ModoEjecucion = 'Local'): HTMLElement {
    const fixture = TestBed.createComponent(MasPageComponent);
    fixture.detectChanges();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ agentesDisponibles, modo }));
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const rutas = (elemento: HTMLElement) =>
    [...elemento.querySelectorAll('li a')].map((a) => a.getAttribute('href'));

  it('con agentes disponibles, cinco tarjetas: la quinta, «Agentes de Claude»', () => {
    const elemento = pintar(true);

    expect(rutas(elemento)).toEqual([
      '/perfil',
      '/estadisticas',
      '/importacion',
      '/ajustes',
      '/agentes',
    ]);
    expect(elemento.querySelector('a[href="/agentes"]')!.textContent).toContain(
      'Agentes de Claude',
    );
    expect(elemento.querySelector('header p')!.textContent).toContain(
      'Perfil, estadísticas, importación, ajustes y agentes.',
    );
  });

  it('en la demo, sin importar del registro: no se puede', () => {
    const elemento = pintar(false, 'Demo');

    expect(rutas(elemento)).toEqual(['/perfil', '/estadisticas', '/ajustes']);
    expect(elemento.querySelector('header p')!.textContent).toContain(
      'Perfil, estadísticas y ajustes.',
    );
  });

  it('sin agentes disponibles (el móvil), las cuatro de siempre', () => {
    const elemento = pintar(false);

    expect(rutas(elemento)).toEqual(['/perfil', '/estadisticas', '/importacion', '/ajustes']);
    expect(elemento.querySelector('header p')!.textContent).toContain(
      'Perfil, estadísticas, importación y ajustes.',
    );
  });
});
