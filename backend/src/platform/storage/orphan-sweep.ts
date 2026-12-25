import type { SweptStorage } from './local-disk-storage.js';

/** Un archivo recién guardado todavía puede estar esperando su registro: solo se revisa lo que ya tiene un día */
const GRACE_MS = 24 * 3600 * 1000;
/** Claves que se preguntan de una vez a la base de datos */
const BATCH_SIZE = 500;
/**
 * Un huérfano solo aparece si el servicio se cae entre guardar y registrar, así que muchos a la vez señalan otra cosa: una base
 * restaurada de una copia anterior o que no es la de este volumen. Entonces no se borra nada y se avisa.
 */
const MAX_ORPHANS = 25;

export interface SweepResult {
  outcome: 'Ran';
  orphanFiles: number;
  removedFiles: number;
  alert?: string;
}

/** Borra los comprobantes guardados que ningún pago respalda (ADR-0018). */
export async function sweepOrphanFiles(options: {
  storage: SweptStorage;
  findUnreferenced: (keys: readonly string[]) => Promise<string[]>;
  now: Date;
}): Promise<SweepResult> {
  const { storage, findUnreferenced, now } = options;
  const keys = await storage.listOlderThan(new Date(now.getTime() - GRACE_MS));

  const orphans: string[] = [];
  for (let start = 0; start < keys.length; start += BATCH_SIZE) {
    orphans.push(...(await findUnreferenced(keys.slice(start, start + BATCH_SIZE))));
  }

  if (orphans.length > MAX_ORPHANS) {
    return {
      outcome: 'Ran',
      orphanFiles: orphans.length,
      removedFiles: 0,
      alert:
        'Too many payment proofs have no record, nothing was removed; check that the database matches the volume',
    };
  }

  await Promise.all(orphans.map((key) => storage.remove(key)));
  return { outcome: 'Ran', orphanFiles: orphans.length, removedFiles: orphans.length };
}
