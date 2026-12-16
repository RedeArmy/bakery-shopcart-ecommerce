import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { isStaffRole, useSession } from '../shared/auth';
import { BRAND, whatsappUrl } from '../shared/brand';
import { CheckerStrip } from '../shared/ui/layout-kit';

const LINK = 'text-stone-300 hover:text-white hover:underline';

export function Footer() {
  const { t } = useTranslation();
  const session = useSession();
  const signedIn = session.status === 'authenticated';
  // El personal no compra: la tienda no es para él
  const staff = isStaffRole(session.user?.role);
  return (
    <footer className="mt-16 bg-stone-900 text-stone-200">
      <CheckerStrip />
      <div className="mx-auto grid max-w-[1200px] gap-10 px-4 py-12 md:grid-cols-[2fr_1fr_1fr_1fr] md:px-6">
        <div>
          <p className="font-display text-3xl font-semibold text-white">{t('common.appName')}</p>
          <p className="mt-1 text-xs font-semibold uppercase tracking-[0.2em] text-butter">
            {t('common.tagline')}
          </p>
          <p className="mt-4 max-w-sm text-sm text-stone-300">{t('footer.tagline')}</p>
          <p className="mt-3 max-w-sm font-display text-lg italic text-white">
            {t('common.slogan')}
          </p>
        </div>
        {staff ? null : (
          <nav aria-label={t('footer.shop')}>
            <p className="text-xs font-semibold uppercase tracking-widest text-butter">
              {t('footer.shop')}
            </p>
            <ul className="mt-3 space-y-2 text-sm">
              <li>
                <Link to="/catalogue" className={LINK}>
                  {t('nav.catalogue')}
                </Link>
              </li>
              <li>
                <Link to="/catalogue?sort=newest" className={LINK}>
                  {t('home.newest')}
                </Link>
              </li>
            </ul>
          </nav>
        )}
        {signedIn ? null : (
          <nav aria-label={t('footer.account')}>
            <p className="text-xs font-semibold uppercase tracking-widest text-butter">
              {t('footer.account')}
            </p>
            <ul className="mt-3 space-y-2 text-sm">
              <li>
                <Link to="/login" className={LINK}>
                  {t('nav.signIn')}
                </Link>
              </li>
              <li>
                <Link to="/register" className={LINK}>
                  {t('nav.register')}
                </Link>
              </li>
            </ul>
          </nav>
        )}
        <div>
          <p className="text-xs font-semibold uppercase tracking-widest text-butter">
            {t('footer.contact')}
          </p>
          <ul className="mt-3 space-y-2 text-sm">
            <li>
              <a
                href={whatsappUrl(t('home.custom.message'))}
                target="_blank"
                rel="noopener noreferrer"
                className={LINK}
              >
                {t('footer.whatsapp', { phone: BRAND.phoneLabel })}
              </a>
            </li>
            <li>
              <a
                href={BRAND.instagramUrl}
                target="_blank"
                rel="noopener noreferrer"
                className={LINK}
              >
                {BRAND.instagramLabel}
              </a>
            </li>
            <li>
              <a
                href={BRAND.facebookUrl}
                target="_blank"
                rel="noopener noreferrer"
                className={LINK}
              >
                {t('footer.facebook')}
              </a>
            </li>
            <li className="text-stone-300">{t('footer.location')}</li>
          </ul>
        </div>
      </div>
      <p className="border-t border-stone-700 px-4 py-4 text-center text-xs text-stone-400">
        {t('footer.rights', { year: new Date().getFullYear() })}
      </p>
    </footer>
  );
}
