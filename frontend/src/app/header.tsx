import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom';
import { CartLink } from '../features/cart/components/cart-link';
import {
  auth,
  hasAccount,
  isGuestSession,
  isStaffRole,
  landingPath,
  useSession,
} from '../shared/auth';
import { Button, ButtonLink } from '../shared/ui/button';
import { CloseIcon, MenuIcon, UserIcon } from '../shared/ui/icons';
import { navLabelKey, visibleNavItems } from './navigation';

const LINK =
  'border-b-2 border-transparent py-1 text-xs font-semibold uppercase tracking-[0.18em] text-stone-800 hover:text-accent aria-[current=page]:border-accent aria-[current=page]:text-accent';

export function Header() {
  const { t } = useTranslation();
  const session = useSession();
  const navigate = useNavigate();
  const location = useLocation();
  const [open, setOpen] = useState(false);
  const items = visibleNavItems(session.user?.role ?? null);
  // Los enlaces de administración son muchos y no caben junto al logo: van en una segunda fila, solo para el personal
  const publicItems = items.filter((item) => item.roles === undefined);
  const staffItems = items.filter((item) => item.roles !== undefined);
  const inAccount = hasAccount(session);

  // Al cambiar de página el menú del teléfono se cierra solo
  useEffect(() => {
    setOpen(false);
  }, [location.pathname]);

  const signOut = (): void => {
    // En la portada la ruta no cambia al salir: el menú se cierra aquí
    setOpen(false);
    void auth.logout().then(() => navigate('/'));
  };

  const account =
    hasAccount(session) && session.user !== null ? (
      <div className="flex items-center gap-2">
        {/* El nombre lleva a la cuenta propia; en el teléfono no cabe junto al logo y va en el menú */}
        <Link
          to="/account"
          className="hidden min-h-11 items-center gap-2 text-sm text-stone-700 hover:underline md:flex"
        >
          <UserIcon />
          <span className="sr-only">{t('account.title')}: </span>
          <span className="max-w-40 truncate">{session.user.fullName}</span>
        </Link>
        {/* En el teléfono va en el menú, igual que "Iniciar sesión" */}
        <span className="hidden sm:block">
          <Button variant="ghost" className="whitespace-nowrap" onClick={signOut}>
            {t('nav.signOut')}
          </Button>
        </span>
      </div>
    ) : (
      <div className="flex items-center gap-1">
        {/* Un invitado compra sin cuenta: se le recuerda, y desde aquí puede entrar o crear una */}
        {isGuestSession(session) ? (
          <span className="hidden text-sm text-stone-600 lg:block">{t('nav.guest')}</span>
        ) : null}
        {/* En el teléfono "Iniciar sesión" no cabe junto al logo y el carrito: va en el menú */}
        <span className="hidden sm:block">
          <ButtonLink to="/login" variant="ghost" className="whitespace-nowrap">
            {t('nav.signIn')}
          </ButtonLink>
        </span>
        {/* Envuelto: `hidden` y `inline-flex` en el mismo elemento se pisan. "Crear cuenta" cabe desde pantallas grandes; antes va en el menú o en la pantalla de iniciar sesión */}
        <span className="hidden lg:block">
          <ButtonLink to="/register" variant="secondary">
            {t('nav.register')}
          </ButtonLink>
        </span>
      </div>
    );

  return (
    <header className="sticky top-0 z-30 border-b-2 border-stone-900 bg-stone-50/95 backdrop-blur">
      <div className="mx-auto grid h-[72px] max-w-[1200px] grid-cols-[1fr_auto_1fr] items-center px-4 md:px-6">
        <nav className="hidden gap-6 md:flex" aria-label={t('common.mainNavigation')}>
          {publicItems.map((item) => (
            <NavLink key={item.to} to={item.to} end={item.to === '/admin'} className={LINK}>
              {t(navLabelKey(item, inAccount))}
            </NavLink>
          ))}
        </nav>
        <div className="md:hidden">
          <button
            type="button"
            className="grid size-11 place-items-center rounded-control text-stone-800 hover:bg-stone-100"
            aria-expanded={open}
            aria-controls="mobile-menu"
            aria-label={t('common.menu')}
            onClick={() => {
              setOpen((current) => !current);
            }}
          >
            {open ? <CloseIcon /> : <MenuIcon />}
          </button>
        </div>

        <Link
          to={landingPath(session.user?.role)}
          className="flex flex-col items-center leading-none text-stone-900"
        >
          <span className="whitespace-nowrap font-display text-xl font-semibold italic tracking-tight sm:text-3xl md:text-4xl">
            {t('common.appName')}
          </span>
          <span
            aria-hidden="true"
            className="mt-1 hidden text-[0.625rem] font-semibold uppercase tracking-[0.3em] text-accent sm:block"
          >
            {t('common.tagline')}
          </span>
        </Link>

        <div className="flex items-center justify-end gap-1">
          {isStaffRole(session.user?.role) ? null : <CartLink />}
          {account}
        </div>
      </div>

      {staffItems.length === 0 ? null : (
        <nav
          className="mx-auto hidden max-w-[1200px] flex-wrap gap-x-6 gap-y-1 border-t border-stone-200 px-6 py-2 md:flex"
          aria-label={t('common.adminNavigation')}
        >
          {staffItems.map((item) => (
            <NavLink key={item.to} to={item.to} end={item.to === '/admin'} className={LINK}>
              {t(navLabelKey(item, inAccount))}
            </NavLink>
          ))}
        </nav>
      )}

      <nav
        id="mobile-menu"
        hidden={!open}
        className="border-t-2 border-stone-900 bg-stone-50 px-4 py-3 md:hidden"
        aria-label={t('common.mainNavigation')}
      >
        <ul className="space-y-1">
          {items.map((item) => (
            <li key={item.to}>
              <NavLink
                to={item.to}
                end={item.to === '/admin'}
                className={`${LINK} flex min-h-11 items-center`}
              >
                {t(navLabelKey(item, inAccount))}
              </NavLink>
            </li>
          ))}
          {inAccount ? (
            <>
              <li>
                <NavLink to="/account" className={`${LINK} flex min-h-11 items-center`}>
                  {t('account.title')}
                </NavLink>
              </li>
              <li>
                <button
                  type="button"
                  className={`${LINK} flex min-h-11 w-full items-center`}
                  onClick={signOut}
                >
                  {t('nav.signOut')}
                </button>
              </li>
            </>
          ) : null}
          {/* También para el invitado: tiene sesión, pero no cuenta */}
          {inAccount ? null : (
            <>
              <li>
                <NavLink to="/login" className={`${LINK} flex min-h-11 items-center`}>
                  {t('nav.signIn')}
                </NavLink>
              </li>
              <li>
                <NavLink to="/register" className={`${LINK} flex min-h-11 items-center`}>
                  {t('nav.register')}
                </NavLink>
              </li>
            </>
          )}
        </ul>
      </nav>
    </header>
  );
}
