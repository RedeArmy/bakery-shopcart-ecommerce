import { defineConfig } from 'vitest/config';

export default defineConfig({
  test: {
    include: ['tests/**/*.test.ts'],
    environment: 'node',
    coverage: {
      provider: 'v8',
      // Solo el código propio
      include: ['*.ts', 'lib/**/*.ts'],
      exclude: ['tests/**', 'vitest.config.ts'],
    },
  },
});
