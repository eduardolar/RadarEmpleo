import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { AvisoDemo } from './aviso-demo';

describe('AvisoDemo', () => {
  let fixture: ComponentFixture<AvisoDemo>;
  let http: HttpTestingController;

  function aviso(): HTMLElement | null {
    return (fixture.nativeElement as HTMLElement).querySelector('aside');
  }

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [AvisoDemo],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AvisoDemo);
    await fixture.whenStable();
  });

  afterEach(() => http.verify());

  it('en modo Demo enseña el aviso fijo con su texto', async () => {
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ modo: 'Demo' }));
    await fixture.whenStable();

    expect(aviso()?.getAttribute('aria-label')).toBe('Aviso de la demo');
    expect(aviso()?.textContent?.trim()).toBe(
      'Demo con datos inventados: se restablece cada hora.',
    );
  });

  it('en modo Local no sale', async () => {
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    await fixture.whenStable();

    expect(aviso()).toBeNull();
  });

  it('sin conexión, o mientras pregunta, tampoco sale', async () => {
    expect(aviso()).toBeNull();

    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(aviso()).toBeNull();
  });
});
