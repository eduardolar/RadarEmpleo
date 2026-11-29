import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { CasillaDescritaPor } from './casilla-descrita-por';

@Component({
  imports: [CasillaDescritaPor, MatCheckboxModule],
  template: `<mat-checkbox aria-label="Añadir" [appCasillaDescritaPor]="ids()" />`,
})
class Anfitrion {
  readonly ids = signal<string | null>(null);
}

describe('CasillaDescritaPor', () => {
  let fixture: ComponentFixture<Anfitrion>;

  beforeEach(async () => {
    fixture = TestBed.createComponent(Anfitrion);
    await fixture.whenStable();
  });

  const casilla = () =>
    (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>(
      'mat-checkbox input[type="checkbox"]',
    )!;

  it('sin ids, la casilla no lleva aria-describedby (tampoco vacío)', () => {
    expect(casilla().hasAttribute('aria-describedby')).toBe(false);
  });

  it('pone los ids en el <input>, que es lo que recibe el foco, y los cambia o quita con la entrada', async () => {
    fixture.componentInstance.ids.set('aviso-0 aviso-1');
    await fixture.whenStable();
    expect(casilla().getAttribute('aria-describedby')).toBe('aviso-0 aviso-1');
    expect(
      (fixture.nativeElement as HTMLElement)
        .querySelector('mat-checkbox')!
        .hasAttribute('aria-describedby'),
    ).toBe(false);

    fixture.componentInstance.ids.set('aviso-0');
    await fixture.whenStable();
    expect(casilla().getAttribute('aria-describedby')).toBe('aviso-0');

    fixture.componentInstance.ids.set(null);
    await fixture.whenStable();
    expect(casilla().hasAttribute('aria-describedby')).toBe(false);
  });
});
