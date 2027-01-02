// cspell:disable
import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../../src/shared/i18n';
import { installFakeApi } from './support/fake-api';
import { renderApp, resetSession } from './support/render';

beforeEach(async () => {
  await resetSession();
  installFakeApi({});
});

afterEach(async () => {
  cleanup();
  await resetSession();
  vi.unstubAllGlobals();
});

describe('the legal pages', () => {
  it.each([
    ['terms', 'Términos y condiciones'],
    ['privacy', 'Privacidad'],
    ['cancellation', 'Cancelaciones y reembolsos'],
    ['complaints', 'Quejas y reclamos'],
  ])('shows %s to anyone, with its version', async (slug, title) => {
    renderApp(`/legal/${slug}`);

    expect(await screen.findByRole('heading', { level: 1, name: title })).toBeTruthy();
    expect(screen.getByText('Versión 2027-01-01')).toBeTruthy();
  });

  it('are linked from the footer of every page', async () => {
    renderApp('/legal/terms');

    const link = await screen.findByRole('link', { name: 'Privacidad' });
    expect(link.getAttribute('href')).toBe('/legal/privacy');
  });

  it('says a page that does not exist is not there', async () => {
    renderApp('/legal/otra');

    expect(await screen.findByRole('link', { name: /no existe/ })).toBeTruthy();
  });
});
