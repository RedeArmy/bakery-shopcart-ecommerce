import { z } from 'zod';

/**
 * Zod compila cada esquema de objeto con `new Function` para validar más rápido y, antes de hacerlo, prueba si el navegador lo permite.
 * Esa prueba choca con una Content-Security-Policy sin `unsafe-eval`: con la política en modo solo informe produce un aviso en cada
 * carga, y al aplicarla fallaría y caería al camino lento de todos modos. Aquí se elige ese camino desde el principio, sin la prueba. Los
 * formularios de la tienda validan unos pocos campos por vez, así que la diferencia no se nota.
 *
 * Debe cargarse antes que cualquier módulo que cree esquemas: Zod decide al construir el esquema, no al validar.
 */
z.config({ jitless: true });
