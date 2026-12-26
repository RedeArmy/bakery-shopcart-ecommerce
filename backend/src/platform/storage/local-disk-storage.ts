import { readdir, rm, stat } from 'node:fs/promises';
import { join } from 'node:path';

/**
 * Lo que la limpieza de huérfanos hace con el volumen de comprobantes (ADR-0018): saber qué archivos llevan tiempo guardados y
 * borrarlos. Guardar y leer es del backend .NET.
 */
export interface SweptStorage {
  listOlderThan(cutoff: Date): Promise<string[]>;
  remove(key: string): Promise<void>;
}

// Solo claves con forma de UUID: lo que no la tenga no es un comprobante y no se toca
const STORAGE_KEY = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

export function createLocalDiskStorage(directory: string): SweptStorage {
  const pathOf = (key: string): string => {
    if (!STORAGE_KEY.test(key)) throw new TypeError('Invalid storage key');
    return join(directory, key);
  };
  return {
    // force: borrar lo que no existe no es un error (otra instancia pudo adelantarse)
    remove: (key) => rm(pathOf(key), { force: true }),
    async listOlderThan(cutoff) {
      // Sin directorio todavía no hay archivos
      const names = await readdir(directory).catch((error: unknown) => {
        if ((error as NodeJS.ErrnoException).code === 'ENOENT') return [];
        throw error;
      });
      const found = await Promise.all(
        names
          .filter((name) => STORAGE_KEY.test(name))
          .map(async (name) => ((await stat(pathOf(name))).mtime < cutoff ? [name] : [])),
      );
      return found.flat();
    },
  };
}
