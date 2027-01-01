// cspell:disable
import { afterEach, describe, expect, it, vi } from 'vitest';
import { resizePhoto } from '../../src/shared/lib/images/resize';

// jsdom no dibuja: se sustituyen la lectura de la imagen y el lienzo, y se anota lo que se les pide
function stubDrawing(width: number, { webp = true, context = true, blob = true } = {}) {
  const close = vi.fn();
  const drawn: { width: number; height: number }[] = [];
  vi.stubGlobal('createImageBitmap', () => Promise.resolve({ width, height: width / 2, close }));
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation((() =>
    context ? { drawImage: () => undefined } : null) as never);
  vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation(function (
    this: HTMLCanvasElement,
    callback,
    type,
  ) {
    if (type === 'image/webp') drawn.push({ width: this.width, height: this.height });
    // Un navegador que no sabe escribir WebP contesta con PNG
    const written = type === 'image/webp' && !webp ? 'image/png' : (type ?? 'image/png');
    callback(blob ? new Blob(['x'], { type: written }) : null);
  });
  return { close, drawn };
}

const file = new File(['x'], 'pastel.jpg', { type: 'image/jpeg' });

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('the resizing of a photo', () => {
  it('draws the three widths in WebP, keeping the proportion', async () => {
    const { close, drawn } = stubDrawing(3200);

    const sizes = await resizePhoto(file);

    expect(drawn).toEqual([
      { width: 320, height: 160 },
      { width: 800, height: 400 },
      { width: 1600, height: 800 },
    ]);
    expect(sizes.large.type).toBe('image/webp');
    expect(close).toHaveBeenCalledOnce();
  });

  it('does not enlarge a small photo', async () => {
    const { drawn } = stubDrawing(600);

    await resizePhoto(file);

    expect(drawn.map((size) => size.width)).toEqual([320, 600, 600]);
  });

  it('writes JPEG where the browser cannot write WebP', async () => {
    stubDrawing(3200, { webp: false });

    expect((await resizePhoto(file)).small.type).toBe('image/jpeg');
  });

  it.each([
    ['there is no canvas', { context: false }, 'Canvas is not available'],
    ['nothing can be written', { blob: false }, 'could not be converted'],
  ])('fails and releases the image when %s', async (_case, options, message) => {
    const { close } = stubDrawing(3200, options);

    await expect(resizePhoto(file)).rejects.toThrow(message);
    expect(close).toHaveBeenCalledOnce();
  });
});
