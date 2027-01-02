import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { isStaffRole, useSession } from '../shared/auth';
import { BRAND, whatsappUrl } from '../shared/brand';
import { FacebookIcon, InstagramIcon, MapPinIcon, WhatsAppIcon } from '../shared/ui/icons';
import { BrandMark } from '../shared/ui/brand-mark';
import { CheckerStrip } from '../shared/ui/layout-kit';

const LINK = 'text-stone-300 hover:text-white hover:underline';
// Cada contacto lleva su icono, de adorno: el texto es quien dice a dónde lleva
const CONTACT = 'flex items-center gap-2';
const ICON = 'shrink-0 stroke-current text-butter';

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
          <div className="flex items-center gap-3">
            <BrandMark variant="symbol" className="size-14 shrink-0" />
            <p className="font-display text-3xl font-semibold text-white">{t('common.appName')}</p>
          </div>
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
                className={`${LINK} ${CONTACT}`}
              >
                <WhatsAppIcon className={ICON} />
                <span>{t('footer.whatsapp')}</span>
              </a>
            </li>
            <li>
              <a
                href={BRAND.instagramUrl}
                target="_blank"
                rel="noopener noreferrer"
                className={`${LINK} ${CONTACT}`}
              >
                <InstagramIcon className={ICON} />
                <span>{BRAND.instagramLabel}</span>
              </a>
            </li>
            <li>
              <a
                href={BRAND.facebookUrl}
                target="_blank"
                rel="noopener noreferrer"
                className={`${LINK} ${CONTACT}`}
              >
                <FacebookIcon className={ICON} />
                <span>{t('footer.facebook')}</span>
              </a>
            </li>
            <li className={`${CONTACT} text-stone-300`}>
              <MapPinIcon className={ICON} />
              <span>{t('footer.location')}</span>
            </li>
          </ul>
        </div>
      </div>
      <div className="border-t border-stone-700 px-4 py-4 text-center text-xs text-stone-400">
        <nav aria-label={t('footer.legal')}>
          <ul className="flex flex-wrap justify-center gap-x-5 gap-y-2">
            {(['terms', 'privacy', 'cancellation', 'complaints'] as const).map((doc) => (
              <li key={doc}>
                <Link to={`/legal/${doc}`} className={LINK}>
                  {t(`legal.links.${doc}`)}
                </Link>
              </li>
            ))}
          </ul>
        </nav>
        <p className="mt-3">{t('footer.rights', { year: new Date().getFullYear() })}</p>
      </div>
    </footer>
  );
}
