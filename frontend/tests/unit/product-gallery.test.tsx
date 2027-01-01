// cspell:disable
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it } from 'vitest';
import '../../src/shared/i18n';
import { ProductGallery } from '../../src/features/catalogue/components/product-gallery';
import { lensAt, mediaOf, step } from '../../src/features/catalogue/model/gallery';

const url = (n: number) =>
  `/api/v1/catalogue/images/00000000-0000-4000-8000-00000000000${String(n)}/medium`;

const media = mediaOf({
  name: 'Pastel',
  images: [1, 2, 3].map((n) => ({ idProductImage: n, url: url(n), altText: `Foto ${String(n)}` })),
  videos: [{ idProductVideo: 9, url: '/v/9', posterUrl: '/v/9/poster', altText: 'Horneado' }],
});

afterEach(cleanup);

const position = () => screen.getByText(/^\d de \d$/).textContent;

describe('the gallery sums', () => {
  it('keeps the lens inside the photo', () => {
    expect(lensAt(0, 0)).toEqual({ left: 0, top: 0 });
    expect(lensAt(1, 1)).toEqual({ left: 0.6, top: 0.6 });
    expect(lensAt(0.5, 0.5).left).toBeCloseTo(0.3);
  });

  it('wraps at both ends', () => {
    expect(step(0, -1, 3)).toBe(2);
    expect(step(2, 1, 3)).toBe(0);
  });

  it('puts the videos after the photos, and names what has no description', () => {
    expect(media.map((item) => item.kind)).toEqual(['photo', 'photo', 'photo', 'video']);
    expect(mediaOf({ name: 'Pan', images: [{ idProductImage: 1, url: '/x' }] })[0]?.alt).toBe(
      'Pan',
    );
  });
});

describe('the product gallery', () => {
  it('changes photo by hovering a thumbnail and with the arrows', async () => {
    const user = userEvent.setup();
    render(<ProductGallery media={media} />);
    expect(position()).toBe('1 de 4');

    await user.hover(screen.getByRole('button', { name: 'Ver la foto 3 de 4' }));
    expect(position()).toBe('3 de 4');

    await user.click(screen.getByRole('button', { name: 'Siguiente' }));
    expect(position()).toBe('4 de 4');
    expect(screen.getByLabelText('Horneado')).toHaveProperty('tagName', 'VIDEO');

    await user.click(screen.getByRole('button', { name: 'Siguiente' }));
    expect(position()).toBe('1 de 4');
    await user.click(screen.getByRole('button', { name: 'Anterior' }));
    expect(position()).toBe('4 de 4');
  });

  it('magnifies what the mouse is over, and not for a finger', () => {
    render(<ProductGallery media={media} />);
    const photo = screen.getByRole('button', { name: 'Ampliar: Foto 1' });
    photo.getBoundingClientRect = () => ({ left: 0, top: 0, width: 100, height: 100 }) as DOMRect;
    // jsdom no tiene PointerEvent: las propiedades se ponen a mano
    const move = (pointerType: string) => {
      const event = new MouseEvent('pointermove', { bubbles: true, clientX: 100, clientY: 100 });
      Object.defineProperty(event, 'pointerType', { value: pointerType });
      fireEvent(photo, event);
    };

    move('touch');
    expect(screen.queryByTestId('zoom-pane')).toBeNull();

    move('mouse');
    const magnified = screen.getByTestId('zoom-pane').querySelector('img');
    expect(magnified?.getAttribute('src')).toMatch(/\/large$/);
    expect(magnified?.style.left).toBe('-150%');
    expect(screen.getByTestId('lens').style.left).toBe('60%');

    fireEvent.pointerOut(photo);
    expect(screen.queryByTestId('zoom-pane')).toBeNull();
  });

  it('follows a swipe', () => {
    const { container } = render(<ProductGallery media={media} />);
    const track = container.querySelector('ul.snap-x') as HTMLUListElement;
    Object.defineProperty(track, 'clientWidth', { value: 300 });

    track.scrollLeft = 600;
    fireEvent.scroll(track);

    expect(position()).toBe('3 de 4');
  });

  it('opens full screen, moves with the keyboard, zooms, and keeps the place on closing', async () => {
    const user = userEvent.setup();
    render(<ProductGallery media={media} />);
    await user.click(screen.getByRole('button', { name: 'Ampliar: Foto 1' }));
    const viewer = within(screen.getByRole('dialog'));

    await user.click(viewer.getByRole('button', { name: 'Acercar la foto' }));
    expect(viewer.getByRole('button', { name: 'Alejar la foto' })).toBeDefined();

    await user.keyboard('{ArrowRight}');
    expect(viewer.getByRole('button', { name: 'Acercar la foto' })).toBeDefined();
    expect(viewer.getByRole('img', { name: 'Foto 2' })).toBeDefined();
    await user.keyboard('{ArrowLeft}{ArrowLeft}');
    expect(viewer.getByRole('img', { name: 'Foto 3' })).toBeDefined();

    await user.click(viewer.getByRole('button', { name: 'Cerrar' }));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(position()).toBe('3 de 4');
  });

  it('keeps the videos in their own tab', async () => {
    const user = userEvent.setup();
    render(<ProductGallery media={media} />);
    await user.click(screen.getByRole('button', { name: 'Ampliar: Foto 1' }));
    const viewer = within(screen.getByRole('dialog'));

    await user.click(viewer.getByRole('button', { name: 'Videos (1)' }));

    expect(viewer.getByLabelText('Horneado')).toHaveProperty('tagName', 'VIDEO');
    expect(viewer.queryByRole('button', { name: 'Siguiente' })).toBeNull();
    await user.click(viewer.getByRole('button', { name: 'Fotos (3)' }));
    expect(viewer.getByRole('img', { name: 'Foto 1' })).toBeDefined();
  });

  it('shows a single photo without thumbnails or arrows', () => {
    render(<ProductGallery media={media.slice(0, 1)} />);

    expect(screen.queryByRole('button', { name: 'Siguiente' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Ver la foto/ })).toBeNull();
  });
});
