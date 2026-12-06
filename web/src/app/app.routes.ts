import { Routes } from '@angular/router';
import LayoutPageComponent from './layout/pages/layout-page/layout-page.component';
import { sinCambiosGuard } from './shared/guards/sin-cambios.guard';

export const routes: Routes = [
  {
    // Fuera del layout: el móvil sin vincular no puede cargar nada de lo que pide el menú
    path: 'vincular',
    title: 'Vincular este móvil · RadarEmpleo',
    loadComponent: () => import('./movil/pages/vincular-page/vincular-page.component'),
  },
  {
    path: '',
    // El layout sale en todas las pantallas: diferirlo solo añadiría una descarga más al arrancar
    component: LayoutPageComponent,
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'inicio',
      },
      {
        // La pantalla se llamaba «Hoy»: los enlaces viejos siguen funcionando, con sus ?tipo=, ?dia= y ?ver=
        path: 'hoy',
        redirectTo: 'inicio',
      },
      {
        path: 'inicio',
        title: 'Inicio · RadarEmpleo',
        loadComponent: () => import('./hoy/pages/hoy-page/hoy-page.component'),
      },
      {
        path: 'tablero',
        title: 'Tablero · RadarEmpleo',
        loadComponent: () => import('./candidaturas/pages/tablero-page/tablero-page.component'),
      },
      {
        path: 'candidaturas/:id',
        // La ficha cambia el título por «Puesto · Empresa · RadarEmpleo» en cuanto carga
        title: 'Ficha · RadarEmpleo',
        loadComponent: () => import('./candidaturas/pages/ficha-page/ficha-page.component'),
      },
      {
        path: 'apuntar',
        title: 'Apuntar · RadarEmpleo',
        loadComponent: () => import('./candidaturas/pages/apuntar-page/apuntar-page.component'),
        canDeactivate: [sinCambiosGuard],
      },
      {
        path: 'rastreos',
        title: 'Rastreos · RadarEmpleo',
        loadComponent: () => import('./rastreos/pages/rastreos-page/rastreos-page.component'),
      },
      {
        path: 'mas',
        title: 'Más · RadarEmpleo',
        loadComponent: () => import('./mas/pages/mas-page/mas-page.component'),
      },
      {
        path: 'importacion',
        title: 'Importar del registro · RadarEmpleo',
        loadComponent: () =>
          import('./importacion/pages/importacion-page/importacion-page.component'),
      },
      {
        path: 'perfil',
        title: 'Perfil y filtros · RadarEmpleo',
        loadComponent: () => import('./perfil/pages/perfil-page/perfil-page.component'),
        canDeactivate: [sinCambiosGuard],
      },
      {
        path: 'estadisticas',
        title: 'Estadísticas · RadarEmpleo',
        loadComponent: () =>
          import('./estadisticas/pages/estadisticas-page/estadisticas-page.component'),
      },
      {
        path: 'ajustes',
        title: 'Ajustes · RadarEmpleo',
        loadComponent: () => import('./ajustes/pages/ajustes-page/ajustes-page.component'),
      },
      {
        path: 'agentes',
        title: 'Agentes · RadarEmpleo',
        loadComponent: () => import('./agentes/pages/agentes-page/agentes-page.component'),
      },
      {
        path: '**',
        redirectTo: 'inicio',
      },
    ],
  },
];
