// cspell:disable
import { cleanup, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../src/shared/i18n';
import {
  productDescription,
  productStructuredData,
} from '../../src/features/catalogue/model/product-meta';
import { installFakeApi } from './support/fake-api';
import { renderApp, resetSession } from './support/render';

beforeEach(async () => {
  await resetSession();
});

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

const robots = () => document.querySelector('meta[name="robots"]')?.getAttribute('content');

const product = {
  idProduct: 7,
  name: 'Pastel de prueba',
  description: 'a'.repeat(200),
  categoryName: 'Pasteles',
  variants: [
    { idVariant: 1, sku: 'A', price: '90.00', available: 0 },
    { idVariant: 2, sku: 'B', price: '120.00', available: 3 },
  ],
} as unknown as Parameters<typeof productStructuredData>[0];

describe('what search engines read', () => {
  it('names each page and keeps the private ones out of the index', async () => {
    installFakeApi({});
    const { router } = renderApp('/legal/terms');
    await waitFor(() => {
      expect(document.title).toBe("Términos y políticas | Luca's Bakery");
    });
    expect(robots()).toBe('index, follow');

    await router.navigate('/login');
    await waitFor(() => {
      expect(document.title).toBe("Iniciar sesión | Luca's Bakery");
    });
    expect(robots()).toBe('noindex');

    await router.navigate('/no-such-page');
    expect(await screen.findByText(/no encontr|no existe/i)).toBeDefined();
    await waitFor(() => {
      expect(document.title).toBe("Página no encontrada | Luca's Bakery");
    });
  });

  it('describes a product with its price range and its stock', () => {
    const data = productStructuredData(product, ['/api/v1/product-images/a.jpg']);

    expect(productDescription(product)).toHaveLength(158);
    expect(data).toMatchObject({
      name: 'Pastel de prueba',
      image: [`${window.location.origin}/api/v1/product-images/a.jpg`],
      offers: {
        lowPrice: '90.00',
        highPrice: '120.00',
        availability: 'https://schema.org/InStock',
      },
    });
  });
});
