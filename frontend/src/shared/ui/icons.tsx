import type { SVGProps } from 'react';

// Iconos de trazo simple. Son decorativos: el texto o el aria-label del control que los contiene es quien informa.
function Icon({ children, ...rest }: Readonly<SVGProps<SVGSVGElement>>) {
  return (
    <svg
      viewBox="0 0 24 24"
      width="20"
      height="20"
      fill="none"
      className="stroke-current"
      strokeWidth="1.75"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
      {...rest}
    >
      {children}
    </svg>
  );
}

export const MenuIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M4 7h16M4 12h16M4 17h16" />
  </Icon>
);

export const CloseIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M6 6l12 12M18 6L6 18" />
  </Icon>
);

export const UserIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <circle cx="12" cy="8" r="4" />
    <path d="M4 20c1-4 4-6 8-6s7 2 8 6" />
  </Icon>
);

export const SearchIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <circle cx="11" cy="11" r="6" />
    <path d="M20 20l-4.5-4.5" />
  </Icon>
);

export const CartIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M3 4h2.2l2.3 10.4a1.5 1.5 0 0 0 1.5 1.2h8.1a1.5 1.5 0 0 0 1.5-1.1L20 8H6.1" />
    <circle cx="9.5" cy="19.5" r="1.4" />
    <circle cx="17" cy="19.5" r="1.4" />
  </Icon>
);

export const CakeIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M4 20h16M5 20v-6a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v6" />
    <path d="M5 15c2 1.5 3.5 1.5 5 0s3-1.5 4 0 3 1.5 5 0" />
    <path d="M12 12V8M12 5.5v.01" />
  </Icon>
);

export const ChevronLeftIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M15 6l-6 6 6 6" />
  </Icon>
);

export const ChevronRightIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M9 6l6 6-6 6" />
  </Icon>
);

export const PlayIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M8 5l11 7-11 7z" />
  </Icon>
);

export const ChevronDownIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M6 9l6 6 6-6" />
  </Icon>
);

// Los cuatro de contacto: trazos del conjunto Feather (licencia MIT)
export const WhatsAppIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M21 11.5a8.38 8.38 0 0 1-.9 3.8 8.5 8.5 0 0 1-7.6 4.7 8.38 8.38 0 0 1-3.8-.9L3 21l1.9-5.7a8.38 8.38 0 0 1-.9-3.8 8.5 8.5 0 0 1 4.7-7.6 8.38 8.38 0 0 1 3.8-.9h.5a8.48 8.48 0 0 1 8 8v.5z" />
  </Icon>
);

export const InstagramIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <rect x="2" y="2" width="20" height="20" rx="5" ry="5" />
    <path d="M16 11.37A4 4 0 1 1 12.63 8 4 4 0 0 1 16 11.37zM17.5 6.5h.01" />
  </Icon>
);

export const FacebookIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M18 2h-3a5 5 0 0 0-5 5v3H7v4h3v8h4v-8h3l1-4h-4V7a1 1 0 0 1 1-1h3z" />
  </Icon>
);

export const MapPinIcon = (props: Readonly<SVGProps<SVGSVGElement>>) => (
  <Icon {...props}>
    <path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z" />
    <circle cx="12" cy="10" r="3" />
  </Icon>
);
