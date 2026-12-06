import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { EnvioEsperaTuOk } from '../../interfaces/panel-hoy.interface';
import { EsperanTuOk, TEXTO_RESUELVELO_EN_EL_PC } from './esperan-tu-ok';

const BORRADOR: EnvioEsperaTuOk = {
  id: 5,
  candidaturaId: 12,
  empresa: 'Acme',
  puesto: 'Dev Angular',
  canal: 'Correo',
  estado: 'EsperaTuOk',
  fechaEstado: '2026-11-12T09:00:00Z',
};
const PORTAL: EnvioEsperaTuOk = {
  id: 6,
  candidaturaId: 14,
  empresa: 'Consultora Ejemplo',
  puesto: 'Desarrollador .NET',
  canal: 'LinkedIn',
  estado: 'LoTerminasTu',
  fechaEstado: '2026-11-12T10:00:00Z',
};

describe('EsperanTuOk', () => {
  let fixture: ComponentFixture<EsperanTuOk>;

  /** Con `desdeElPc` a null, la información del sistema aún no ha llegado */
  async function crear(desdeElPc: boolean | null): Promise<void> {
    TestBed.configureTestingModule({
      imports: [EsperanTuOk],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    if (desdeElPc !== null) {
      TestBed.inject(SistemaService).cargarInfo();
      TestBed.inject(HttpTestingController)
        .expectOne('/api/sistema/info')
        .flush(crearSistemaInfo({ desdeElPc }));
    }
    fixture = TestBed.createComponent(EsperanTuOk);
    fixture.componentRef.setInput('envios', [BORRADOR, PORTAL]);
    await fixture.whenStable();
  }

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  const elemento = () => fixture.nativeElement as HTMLElement;
  const texto = () => elemento().textContent!.replace(/\s+/g, ' ');
  const filas = () =>
    [...elemento().querySelectorAll<HTMLAnchorElement>('li a')].map((a) => [
      a.textContent!.replace(/\s+/g, ' ').trim(),
      a.getAttribute('href'),
    ]);

  it('en el PC, cada fila lleva a su ficha y dice qué falta', async () => {
    await crear(true);

    expect(elemento().querySelector('h2')!.textContent!.trim()).toBe('Esperan tu OK');
    expect(elemento().querySelector('[data-total-esperan-tu-ok]')!.textContent!.trim()).toBe('2');
    expect(filas()).toEqual([
      ['Acme · Dev Angular · Correo sin enviar', '/candidaturas/12'],
      ['Consultora Ejemplo · Desarrollador .NET · Envíala por LinkedIn', '/candidaturas/14'],
    ]);
    expect(texto()).not.toContain(TEXTO_RESUELVELO_EN_EL_PC);
  });

  it('en el móvil dice que se resuelve en el PC; la ficha se puede leer', async () => {
    await crear(false);

    expect(elemento().querySelector('[data-resuelvelo-en-el-pc]')!.textContent!.trim()).toBe(
      TEXTO_RESUELVELO_EN_EL_PC,
    );
    expect(filas().map(([, href]) => href)).toEqual(['/candidaturas/12', '/candidaturas/14']);
  });

  it('mientras no se sabe si es el móvil, no lo dice', async () => {
    await crear(null);

    expect(elemento().querySelector('[data-resuelvelo-en-el-pc]')).toBeNull();
    expect(filas()).toHaveLength(2);
  });
});
