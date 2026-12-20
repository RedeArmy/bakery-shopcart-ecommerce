import { describe, expect, it, vi } from 'vitest';
import { z } from 'zod';

describe('zod configuration', () => {
  it('validates without compiling code, so the content policy needs no unsafe-eval', async () => {
    const functionConstructor = vi.fn(globalThis.Function);
    vi.stubGlobal('Function', functionConstructor);
    try {
      await import('../../src/shared/lib/zod-config');
      expect(z.config().jitless).toBe(true);

      // El esquema se crea y se usa después de la configuración, como en la aplicación
      const schema = z.object({ email: z.email(), name: z.string().min(2) });
      expect(schema.safeParse({ email: 'ana@example.com', name: 'Ana' }).success).toBe(true);
      expect(schema.safeParse({ email: 'no', name: 'A' }).success).toBe(false);
      expect(functionConstructor).not.toHaveBeenCalled();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
