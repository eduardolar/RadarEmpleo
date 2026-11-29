import { EjecucionAgente } from '../interfaces/ejecucion.interface';
import { crearEjecucion } from './ejecucion-de-prueba';
import {
  agruparPorDia,
  diaDeFecha,
  erroresRelanzados,
  erroresResueltos,
  filtrarTareas,
  horaDeAlta,
  lecturaParaImportacion,
  recuentoDeHoy,
  textoDelFiltro,
} from './tareas-por-dia';
import { ultimasDeCadaTarea } from './ultimas-ejecuciones';

describe('tareas por día', () => {
  const HOY = '2026-11-23';

  describe('erroresResueltos', () => {
    it('un error con la misma tarea y candidatura hecha después está resuelto', () => {
      const lista = [
        crearEjecucion({ id: 3, estado: 'Ok' }),
        crearEjecucion({ id: 2, estado: 'Error' }),
        crearEjecucion({ id: 1, estado: 'Error' }),
      ];

      expect([...erroresResueltos(lista)].sort()).toEqual([1, 2]);
    });

    it('no lo resuelve una hecha antes, ni la de otra candidatura u otra tarea, ni una cancelada', () => {
      const lista = [
        crearEjecucion({ id: 6, estado: 'Cancelada' }),
        crearEjecucion({ id: 5, estado: 'Ok', tarea: 'ExtraerRegistro', candidaturaId: null }),
        crearEjecucion({ id: 4, estado: 'Ok', candidaturaId: 20 }),
        crearEjecucion({ id: 3, estado: 'Error' }),
        crearEjecucion({ id: 2, estado: 'Ok' }),
      ];

      expect(erroresResueltos(lista).size).toBe(0);
    });
  });

  it('erroresRelanzados: los errores sin resolver con una más reciente de la misma tarea y candidatura', () => {
    const lista = [
      crearEjecucion({ id: 6, estado: 'EnCurso', candidaturaId: 20 }),
      crearEjecucion({ id: 5, estado: 'Error', candidaturaId: 20 }),
      crearEjecucion({ id: 4, estado: 'Error', candidaturaId: 21 }),
      crearEjecucion({ id: 3, estado: 'Ok' }),
      crearEjecucion({ id: 2, estado: 'Error' }),
      crearEjecucion({ id: 1, estado: 'Cancelada', candidaturaId: 20 }),
    ];

    // La 4 es la última de la suya, la 2 ya está resuelta y la 1 no es un error
    expect([
      ...erroresRelanzados(lista, ultimasDeCadaTarea(lista), erroresResueltos(lista)),
    ]).toEqual([5]);
  });

  describe('lecturaParaImportacion', () => {
    const lectura = (id: number, estado: EjecucionAgente['estado']) =>
      crearEjecucion({ id, estado, tarea: 'ExtraerRegistro', candidaturaId: null });

    it('la última lectura del registro que ha terminado, si salió bien', () => {
      expect(lecturaParaImportacion([lectura(3, 'Ok'), lectura(2, 'Ok')])).toBe(3);
      // Un análisis posterior no es una lectura del registro
      expect(
        lecturaParaImportacion([crearEjecucion({ id: 4, estado: 'Ok' }), lectura(3, 'Ok')]),
      ).toBe(3);
      expect(lecturaParaImportacion([crearEjecucion({ id: 4, estado: 'Ok' })])).toBeNull();
    });

    it('mientras hay otra en cola o en curso, sigue siendo la anterior', () => {
      expect(lecturaParaImportacion([lectura(3, 'EnCola'), lectura(2, 'Ok')])).toBe(2);
      expect(
        lecturaParaImportacion([lectura(4, 'EnCola'), lectura(3, 'EnCurso'), lectura(2, 'Ok')]),
      ).toBe(2);
    });

    it('si la última terminada no salió bien, ninguna: Importación ya no enseña la anterior', () => {
      expect(lecturaParaImportacion([lectura(3, 'Error'), lectura(2, 'Ok')])).toBeNull();
      expect(lecturaParaImportacion([lectura(3, 'Cancelada'), lectura(2, 'Ok')])).toBeNull();
      expect(
        lecturaParaImportacion([lectura(4, 'EnCurso'), lectura(3, 'Error'), lectura(2, 'Ok')]),
      ).toBeNull();
    });
  });

  describe('filtrarTareas', () => {
    const lista = [
      crearEjecucion({ id: 8, estado: 'EnCola', candidaturaId: 20 }),
      crearEjecucion({ id: 7, estado: 'EnCurso', candidaturaId: 23 }),
      crearEjecucion({ id: 6, estado: 'Cancelada', candidaturaId: 20 }),
      crearEjecucion({ id: 5, estado: 'Error', candidaturaId: 20 }),
      crearEjecucion({ id: 4, estado: 'Error', candidaturaId: 21 }),
      crearEjecucion({ id: 3, estado: 'Ok', candidaturaId: 22 }),
      crearEjecucion({ id: 2, estado: 'Error', candidaturaId: 22 }),
    ];
    const ids = (filtro: Parameters<typeof filtrarTareas>[1]) =>
      filtrarTareas(lista, filtro, erroresResueltos(lista)).map((e) => e.id);

    it('«Todas» no quita nada y «En marcha» deja lo que está en cola o en curso', () => {
      expect(ids('todas')).toEqual([8, 7, 6, 5, 4, 3, 2]);
      expect(ids('en-marcha')).toEqual([8, 7]);
    });

    it('«Sin resolver» deja los errores no resueltos y lo que está en marcha de esas mismas tareas', () => {
      // La 8 es el reintento de la 5; la 7 está en marcha pero su tarea no tiene ningún error
      expect(ids('sin-resolver')).toEqual([8, 5, 4]);
    });

    it('«Sin resolver» deja también el reintento cancelado si es lo último de la tarea: es el que se puede reintentar', () => {
      const cancelada = [
        crearEjecucion({ id: 4, estado: 'Cancelada' }),
        crearEjecucion({ id: 3, estado: 'Error' }),
        // Cancelada antes del error: no es la más reciente y no pasa
        crearEjecucion({ id: 2, estado: 'Cancelada' }),
        // La última de su tarea, pero sin ningún error pendiente
        crearEjecucion({ id: 1, estado: 'Cancelada', candidaturaId: 20 }),
      ];

      expect(
        filtrarTareas(cancelada, 'sin-resolver', erroresResueltos(cancelada)).map((e) => e.id),
      ).toEqual([4, 3]);
    });
  });

  it('textoDelFiltro: cuántas tareas deja el filtro o, si no deja ninguna, por qué', () => {
    expect(textoDelFiltro('todas', 5)).toBe('5 tareas');
    expect(textoDelFiltro('sin-resolver', 2)).toBe('2 tareas');
    expect(textoDelFiltro('en-marcha', 1)).toBe('1 tarea');
    expect(textoDelFiltro('sin-resolver', 0)).toBe('No queda nada sin resolver.');
    expect(textoDelFiltro('en-marcha', 0)).toBe('Ahora mismo no hay ninguna tarea en marcha.');
    expect(textoDelFiltro('todas', 0)).toBe('Ninguna tarea.');
  });

  it('una fecha que no vale no tira nada: va a «Sin fecha», sin hora y fuera del recuento', () => {
    const rota = crearEjecucion({ id: 2, estado: 'Error', fechaAlta: 'ayer por la tarde' });
    const lista = [rota, crearEjecucion({ id: 1, estado: 'Ok', candidaturaId: 20 })];

    expect(agruparPorDia(lista, HOY).map((g) => [g.titulo, g.tareas.map((e) => e.id)])).toEqual([
      ['Sin fecha', [2]],
      ['Hoy', [1]],
    ]);
    expect(horaDeAlta(rota)).toBe('');
    expect(diaDeFecha('ayer por la tarde')).toBe('');
    // Las 23:30 UTC del 22 ya son el 23 en Madrid
    expect(diaDeFecha('2026-11-22T23:30:00Z')).toBe('2026-11-23');
    expect(horaDeAlta(lista[1])).toBe('11:00');
    expect(recuentoDeHoy(lista, HOY, new Set(), 50)).toBe('Hoy: 1 tarea');
  });

  describe('agruparPorDia', () => {
    it('«Hoy», «Ayer» y la fecha, por el día de Madrid y sin cambiar el orden', () => {
      const grupos = agruparPorDia(
        [
          crearEjecucion({ id: 5, fechaAlta: '2026-11-23T10:00:00Z' }),
          // Las 23:30 UTC del 22 ya son el 23 en Madrid
          crearEjecucion({ id: 4, fechaAlta: '2026-11-22T23:30:00Z' }),
          crearEjecucion({ id: 3, fechaAlta: '2026-11-22T10:00:00Z' }),
          crearEjecucion({ id: 2, fechaAlta: '2026-11-20T10:00:00Z' }),
        ],
        HOY,
      );

      expect(grupos.map((g) => [g.titulo, g.tareas.map((e) => e.id)])).toEqual([
        ['Hoy', [5, 4]],
        ['Ayer', [3]],
        ['20 nov 2026', [2]],
      ]);
    });

    const titulos = (fechas: string[], hoy: string) =>
      agruparPorDia(
        fechas.map((fechaAlta, i) => crearEjecucion({ id: fechas.length - i, fechaAlta })),
        hoy,
      ).map((g) => [g.dia, g.titulo, g.tareas.map((e) => e.id)]);

    it('en horario de verano la medianoche de Madrid son las 22:00 UTC', () => {
      // Las 22:30 UTC del 15 de julio ya son las 00:30 del 16 en Madrid
      expect(titulos(['2026-07-15T22:30:00Z', '2026-07-15T21:59:59Z'], '2026-07-16')).toEqual([
        ['2026-07-16', 'Hoy', [2]],
        ['2026-07-15', 'Ayer', [1]],
      ]);
    });

    it('«Ayer» también cuando ayer era otro mes u otro año', () => {
      expect(titulos(['2026-12-01T09:00:00Z', '2026-11-30T09:00:00Z'], '2026-12-01')).toEqual([
        ['2026-12-01', 'Hoy', [2]],
        ['2026-11-30', 'Ayer', [1]],
      ]);
      // Las 23:30 UTC del 31 de diciembre ya son el 1 de enero en Madrid
      expect(
        titulos(
          ['2026-12-31T23:30:00Z', '2026-12-31T22:59:59Z', '2026-12-30T12:00:00Z'],
          '2027-01-01',
        ),
      ).toEqual([
        ['2027-01-01', 'Hoy', [3]],
        ['2026-12-31', 'Ayer', [2]],
        ['2026-12-30', '30 dic 2026', [1]],
      ]);
      expect(titulos(['2028-02-29T12:00:00Z'], '2028-03-01')).toEqual([
        ['2028-02-29', 'Ayer', [1]],
      ]);
    });

    it('el día que se atrasa el reloj (25 horas) sigue siendo un solo grupo', () => {
      // El 25/10/2026 va de las 22:00 UTC del 24 a las 23:00 UTC del 25
      const fechas = [
        '2026-10-25T23:00:00Z',
        '2026-10-25T22:59:59Z',
        '2026-10-25T01:30:00Z',
        '2026-10-25T00:30:00Z',
        '2026-10-24T22:00:00Z',
        '2026-10-24T21:59:59Z',
      ];

      expect(titulos(fechas, '2026-10-25')).toEqual([
        ['2026-10-26', '26 oct 2026', [6]],
        ['2026-10-25', 'Hoy', [5, 4, 3, 2]],
        ['2026-10-24', 'Ayer', [1]],
      ]);
      expect(titulos(fechas, '2026-10-26')).toEqual([
        ['2026-10-26', 'Hoy', [6]],
        ['2026-10-25', 'Ayer', [5, 4, 3, 2]],
        ['2026-10-24', '24 oct 2026', [1]],
      ]);
      const lista = fechas.map((fechaAlta) => crearEjecucion({ fechaAlta }));
      expect(recuentoDeHoy(lista, '2026-10-25', new Set(), 50)).toBe('Hoy: 4 tareas');
    });

    it('el día que se adelanta el reloj (23 horas) sigue siendo un solo grupo', () => {
      // El 29/03/2026 va de las 23:00 UTC del 28 a las 22:00 UTC del 29
      const fechas = [
        '2026-03-29T22:00:00Z',
        '2026-03-29T21:59:59Z',
        '2026-03-29T01:00:00Z',
        '2026-03-28T23:00:00Z',
        '2026-03-28T22:59:59Z',
      ];

      expect(titulos(fechas, '2026-03-29')).toEqual([
        ['2026-03-30', '30 mar 2026', [5]],
        ['2026-03-29', 'Hoy', [4, 3, 2]],
        ['2026-03-28', 'Ayer', [1]],
      ]);
      expect(titulos(fechas, '2026-03-30')).toEqual([
        ['2026-03-30', 'Hoy', [5]],
        ['2026-03-29', 'Ayer', [4, 3, 2]],
        ['2026-03-28', '28 mar 2026', [1]],
      ]);
    });
  });

  describe('recuentoDeHoy', () => {
    const recuento = (lista: EjecucionAgente[], limite = 50) =>
      recuentoDeHoy(lista, HOY, erroresResueltos(lista), limite);

    it('cuenta solo lo de hoy y, de los fallos, los que siguen sin resolver', () => {
      const ayer = crearEjecucion({
        id: 1,
        estado: 'Error',
        candidaturaId: 30,
        fechaAlta: '2026-11-22T10:00:00Z',
      });

      expect(recuento([ayer])).toBe('Hoy: ninguna tarea');
      expect(recuento([crearEjecucion({ id: 2, estado: 'Ok' }), ayer])).toBe('Hoy: 1 tarea');
      expect(recuento([crearEjecucion({ id: 2, estado: 'Error' }), ayer])).toBe(
        'Hoy: 1 tarea · 1 sin resolver',
      );
      expect(
        recuento([
          crearEjecucion({ id: 4, estado: 'Error', candidaturaId: 20 }),
          crearEjecucion({ id: 3, estado: 'Error', candidaturaId: 21 }),
          crearEjecucion({ id: 2, estado: 'EnCurso' }),
        ]),
      ).toBe('Hoy: 3 tareas · 2 sin resolver');
    });

    it('un fallo que salió bien después no cuenta; si están todos resueltos, «todo salió bien»', () => {
      const resuelto = [
        crearEjecucion({ id: 3, estado: 'Ok' }),
        crearEjecucion({ id: 2, estado: 'Error' }),
      ];

      expect(
        recuento([...resuelto, crearEjecucion({ id: 1, estado: 'Ok', candidaturaId: 20 })]),
      ).toBe('Hoy: 3 tareas · todo salió bien');
      expect(
        recuento([crearEjecucion({ id: 4, estado: 'Error', candidaturaId: 20 }), ...resuelto]),
      ).toBe('Hoy: 3 tareas · 1 sin resolver');
    });

    it('«sin resolver» cuenta por tarea: un error y su reintento, que también falló, son 1; «N tareas», por fila', () => {
      expect(
        recuento([
          crearEjecucion({ id: 3, estado: 'Error' }),
          crearEjecucion({ id: 2, estado: 'Error' }),
        ]),
      ).toBe('Hoy: 2 tareas · 1 sin resolver');
      // Otra candidatura, u otra tarea con la misma, es otra tarea
      expect(
        recuento([
          crearEjecucion({ id: 5, estado: 'Error', tarea: 'Redactar' }),
          crearEjecucion({ id: 4, estado: 'Error', candidaturaId: 20 }),
          crearEjecucion({ id: 3, estado: 'Error' }),
          crearEjecucion({ id: 2, estado: 'Error' }),
        ]),
      ).toBe('Hoy: 4 tareas · 3 sin resolver');
    });

    it('con los fallos resueltos pero algo en marcha o cancelado, «ningún fallo sin resolver» y no «todo salió bien»', () => {
      const resuelto = [
        crearEjecucion({ id: 3, estado: 'Ok' }),
        crearEjecucion({ id: 2, estado: 'Error' }),
      ];
      const con = (estado: EjecucionAgente['estado'], fechaAlta = '2026-11-23T10:00:00Z') =>
        recuento([crearEjecucion({ id: 4, estado, candidaturaId: 20, fechaAlta }), ...resuelto]);

      expect(con('EnCola')).toBe('Hoy: 3 tareas · ningún fallo sin resolver');
      expect(con('EnCurso')).toBe('Hoy: 3 tareas · ningún fallo sin resolver');
      expect(con('Cancelada')).toBe('Hoy: 3 tareas · ningún fallo sin resolver');
      // Lo cancelado otro día no es de hoy
      expect(con('Cancelada', '2026-11-22T10:00:00Z')).toBe('Hoy: 2 tareas · todo salió bien');
      // Sin ningún fallo hoy no se dice nada, haya o no algo en marcha
      expect(recuento([crearEjecucion({ id: 1, estado: 'EnCurso' })])).toBe('Hoy: 1 tarea');
    });

    it('si lo de hoy llena la lista, «o más»: puede haber tareas que no han llegado', () => {
      const lista = [3, 2, 1].map((id) => crearEjecucion({ id, estado: 'Ok', candidaturaId: id }));

      expect(recuento(lista, 3)).toBe('Hoy: 3 o más tareas');
      expect(recuento(lista, 4)).toBe('Hoy: 3 tareas');
      expect(
        recuento([crearEjecucion({ id: 9, estado: 'Error', candidaturaId: 9 }), ...lista], 4),
      ).toBe('Hoy: 4 o más tareas · 1 sin resolver');
    });
  });
});
