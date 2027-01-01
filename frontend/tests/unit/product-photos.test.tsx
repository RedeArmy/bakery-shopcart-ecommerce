// cspell:disable
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../src/shared/i18n';
import { ProductImage } from '../../src/shared/ui/product-image';
import { apiError, installFakeApi, json } from './support/fake-api';
import { category, page, product, renderApp, resetSession, signInAs } from './support/render';

// jsdom no dibuja: la reducción se sustituye por tres archivos cualquiera
vi.mock('../../src/shared/lib/images/resize', () => ({
  resizePhoto: () => {
    const blob = new Blob(['x'], { type: 'image/webp' });
    return Promise.resolve({ small: blob, medium: blob, large: blob });
  },
}));

beforeEach(async () => {
  await resetSession();
});

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

const photoId = '00000000-0000-4000-8000-000000000001';

describe('the product photos', () => {
  it('asks the browser for the size that fits', () => {
    const { container } = render(
      <ProductImage url={`/api/v1/catalogue/images/${photoId}/medium`} name="Pastel" />,
    );

    const image = container.querySelector('img');
    expect(image?.getAttribute('srcset')).toContain(`/images/${photoId}/small 320w`);
    expect(image?.getAttribute('srcset')).toContain(`/images/${photoId}/large 1600w`);
  });

  it('uploads a photo with its description', async () => {
    await signInAs('Administrator');
    const api = installFakeApi({
      'GET /api/v1/categories': json([category(1, 'Pasteles')]),
      'GET /api/v1/admin/products': json(page([product(7, 'Pastel', '10.00', '10.00')])),
      'GET /api/v1/admin/products/7': json({
        idProduct: 7,
        name: 'Pastel',
        variants: [],
        images: [],
      }),
      'POST /api/v1/admin/products/7/images': json(
        { idProductImage: 1, url: `/api/v1/catalogue/images/${photoId}/medium`, isPrimary: true },
        { status: 201 },
      ),
    });
    const user = userEvent.setup();
    renderApp('/admin/catalogue?view=products&category=1');

    await user.click(await screen.findByRole('button', { name: 'Fotos' }));
    await user.upload(
      await screen.findByLabelText('Foto nueva'),
      new File(['x'], 'pastel.jpg', { type: 'image/jpeg' }),
    );
    await user.type(screen.getByLabelText('Descripción de la foto'), 'Pastel de fresas');
    await user.click(screen.getByRole('button', { name: 'Subir foto' }));

    await waitFor(() => {
      expect(api.calls.some((call) => call.method === 'POST')).toBe(true);
    });
  });

  const photo = (id: number, isPrimary: boolean) => ({
    idProductImage: id,
    url: `/api/v1/catalogue/images/${photoId}/medium`,
    isPrimary,
    altText: `Foto ${id}`,
  });

  async function openPhotos(images: unknown[], routes = {}) {
    await signInAs('Administrator');
    const api = installFakeApi({
      'GET /api/v1/categories': json([category(1, 'Pasteles')]),
      'GET /api/v1/admin/products': json(page([product(7, 'Pastel', '10.00', '10.00')])),
      'GET /api/v1/admin/products/7': json({ idProduct: 7, name: 'Pastel', variants: [], images }),
      ...routes,
    });
    const user = userEvent.setup();
    renderApp('/admin/catalogue?view=products&category=1');
    await user.click(await screen.findByRole('button', { name: 'Fotos' }));
    return { api, user };
  }

  it('says when there are no photos yet', async () => {
    await openPhotos([]);

    expect(await screen.findByText('Todavía no tiene fotos.')).toBeDefined();
  });

  it('makes another photo the main one', async () => {
    const { api, user } = await openPhotos([photo(1, true), photo(2, false)], {
      'PATCH /api/v1/admin/products/7/images/2': json(photo(2, true)),
    });

    await user.click(await screen.findByRole('button', { name: 'Usar como principal' }));

    await waitFor(() => {
      expect(api.calls.find((call) => call.method === 'PATCH')?.body).toEqual({
        isPrimary: true,
        altText: 'Foto 2',
      });
    });
  });

  it('removes a photo, and says why when it cannot', async () => {
    const { api, user } = await openPhotos([photo(1, true)], {
      'DELETE /api/v1/admin/products/7/images/1': apiError(404, 'IMAGE_NOT_FOUND'),
    });

    await user.click(await screen.findByRole('button', { name: 'Quitar foto' }));

    expect(await screen.findByRole('alert')).toBeDefined();
    expect(api.calls.some((call) => call.method === 'DELETE')).toBe(true);
  });
});
