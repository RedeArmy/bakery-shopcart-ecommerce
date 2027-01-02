import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { matchPath, useLocation } from 'react-router-dom';
import { applyPageMeta } from '../shared/lib/page-meta';

interface Rule {
  path: string;
  key: string;
  /** Con descripción propia, la pantalla se indexa. */
  indexed?: boolean;
}

// El primero que coincide decide. Lo que no está aquí se trata como «no encontrada» y no se indexa
const RULES: readonly Rule[] = [
  { path: '/catalogue', key: 'catalogue', indexed: true },
  { path: '/catalogue/:id', key: 'product', indexed: true },
  { path: '/legal/:doc', key: 'legal', indexed: true },
  { path: '/cart', key: 'cart' },
  { path: '/checkout', key: 'checkout' },
  { path: '/login', key: 'login' },
  { path: '/register', key: 'register' },
  { path: '/forgot-password', key: 'password' },
  { path: '/reset-password', key: 'password' },
  { path: '/verify-email', key: 'verifyEmail' },
  { path: '/account', key: 'account' },
  { path: '/orders/*', key: 'orders' },
  { path: '/admin/*', key: 'admin' },
];

/** Pone el título, la descripción y la indexación de la pantalla abierta (TD-50). */
export function PageMeta() {
  const { t } = useTranslation();
  const { pathname } = useLocation();

  useEffect(() => {
    if (pathname === '/') {
      applyPageMeta({});
      return;
    }
    const rule = RULES.find((candidate) => matchPath(candidate.path, pathname) !== null);
    const key = rule?.key ?? 'notFound';
    applyPageMeta({
      title: t(`pageMeta.${key}.title`),
      description: rule?.indexed === true ? t(`pageMeta.${key}.description`) : undefined,
      noindex: rule?.indexed !== true,
    });
  }, [pathname, t]);

  return null;
}
