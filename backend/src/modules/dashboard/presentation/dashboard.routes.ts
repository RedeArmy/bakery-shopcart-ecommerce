import { Router } from 'express';
import { z } from 'zod';
import type { RouteKit } from '../../../platform/http/route-kit.js';
import { POLICIES } from '../../../platform/rate-limit/rate-limit.js';
import type { DashboardRepository } from '../application/dashboard-repository.js';
import { DEFAULT_TOP, REPORT_FORMATS, collectReport } from '../application/report-export.js';
import type { ReportFormat, ReportWriters } from '../application/report-export.js';

const day = z.iso.date();

// Sin fechas la base de datos usa los últimos 30 días; con una sola, la otra se completa allí
const rangeQuery = z.object({ from: day.optional(), to: day.optional() });
const salesQuery = rangeQuery.extend({
  granularity: z.enum(['day', 'week', 'month']).default('day'),
});
const exportQuery = salesQuery.extend({
  format: z.enum(REPORT_FORMATS),
  limit: z.coerce.number().int().min(1).max(50).default(DEFAULT_TOP),
});

const FILES: Record<ReportFormat, { type: string; extension: string }> = {
  xlsx: {
    type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
    extension: 'xlsx',
  },
  pdf: { type: 'application/pdf', extension: 'pdf' },
};

export function createDashboardRouter(
  kit: RouteKit,
  repository: DashboardRepository,
  writers: ReportWriters,
): Router {
  const router = Router();
  // Solo el administrador ve el panel, con el límite de 30 por minuto de docs/api/conventions.md
  const administrator = [
    kit.authenticate,
    kit.role('Administrator'),
    kit.rateLimit(POLICIES.dashboard),
  ];

  const rangeOf = (query: z.infer<typeof rangeQuery>) => ({
    from: query.from ?? null,
    to: query.to ?? null,
  });

  // Los reportes en pantalla los sirve el backend .NET; aquí queda el mismo reporte como archivo
  router.get('/admin/dashboard/export', ...administrator, async (req, res) => {
    const query = exportQuery.parse(req.query);
    const report = await collectReport(
      repository,
      rangeOf(query),
      query.granularity,
      query.limit,
      kit.clock.now(),
    );
    const file = FILES[query.format];
    const { from, to } = report.period;
    const name = `reporte-ventas-${from}_${to}.${file.extension}`;
    res
      .status(200)
      .set({
        'Content-Type': file.type,
        'Content-Disposition': `attachment; filename="${name}"`,
        'Cache-Control': 'no-store',
      })
      .send(writers[query.format].write(report));
  });

  return router;
}
