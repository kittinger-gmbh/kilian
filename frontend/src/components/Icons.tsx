import type { ReactNode } from "react";

/** Inline 24x24 stroke icons (no icon dependency). Decorative: always `aria-hidden`. */
function Icon({ children, size = 24 }: { children: ReactNode; size?: number }) {
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={2}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {children}
    </svg>
  );
}

type IconProps = { size?: number };

export const PencilIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M12 20h9" />
    <path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4Z" />
  </Icon>
);

/** Pause symbol in a circle: "deactivate". */
export const PauseCircleIcon = (p: IconProps) => (
  <Icon {...p}>
    <circle cx="12" cy="12" r="10" />
    <line x1="10" y1="9" x2="10" y2="15" />
    <line x1="14" y1="9" x2="14" y2="15" />
  </Icon>
);

/** Counter-clockwise arrow: "reactivate" (restore). */
export const RotateCcwIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="1 4 1 10 7 10" />
    <path d="M3.51 15a9 9 0 1 0 2.13-9.36L1 10" />
  </Icon>
);

export const TrashIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="3 6 5 6 21 6" />
    <path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6" />
    <path d="M10 11v6" />
    <path d="M14 11v6" />
    <path d="M9 6V4a1 1 0 0 1 1-1h4a1 1 0 0 1 1 1v2" />
  </Icon>
);

export const PlusIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="12" y1="5" x2="12" y2="19" />
    <line x1="5" y1="12" x2="19" y2="12" />
  </Icon>
);

export const CheckCircleIcon = (p: IconProps) => (
  <Icon {...p}>
    <circle cx="12" cy="12" r="10" />
    <polyline points="8 12.5 11 15.5 16 9" />
  </Icon>
);

export const AlertCircleIcon = (p: IconProps) => (
  <Icon {...p}>
    <circle cx="12" cy="12" r="10" />
    <line x1="12" y1="7" x2="12" y2="13" />
    <line x1="12" y1="16.5" x2="12" y2="16.6" />
  </Icon>
);

export const AlertTriangleIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0Z" />
    <line x1="12" y1="9" x2="12" y2="13" />
    <line x1="12" y1="17" x2="12" y2="17.1" />
  </Icon>
);

export const CloseIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="18" y1="6" x2="6" y2="18" />
    <line x1="6" y1="6" x2="18" y2="18" />
  </Icon>
);

/** Chevron pointing down: an expanded tree row. */
export const ChevronDownIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="6 9 12 15 18 9" />
  </Icon>
);

/** Chevron pointing right: a collapsed tree row. */
export const ChevronRightIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="9 6 15 12 9 18" />
  </Icon>
);

/** Two chevrons pointing together: "Alle einklappen". */
export const CollapseAllIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="7 4 12 9 17 4" />
    <polyline points="7 20 12 15 17 20" />
  </Icon>
);

/** Two chevrons pointing apart: "Alle ausklappen". */
export const ExpandAllIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="7 9 12 4 17 9" />
    <polyline points="7 15 12 20 17 15" />
  </Icon>
);

/** Folder with a plus: "Unterkategorie hinzufügen". */
export const FolderPlusIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2Z" />
    <line x1="12" y1="11" x2="12" y2="17" />
    <line x1="9" y1="14" x2="15" y2="14" />
  </Icon>
);

/** Arrow pointing left: the back link. */
export const ArrowLeftIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="19" y1="12" x2="5" y2="12" />
    <polyline points="12 19 5 12 12 5" />
  </Icon>
);

/** Delivery truck: "Lieferanten". */
export const TruckIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M1 3h15v13H1z" />
    <path d="M16 8h4l3 3v5h-7z" />
    <circle cx="5.5" cy="18.5" r="2.5" />
    <circle cx="18.5" cy="18.5" r="2.5" />
  </Icon>
);

/** Percent sign: "Steuersätze". */
export const PercentIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="19" y1="5" x2="5" y2="19" />
    <circle cx="6.5" cy="6.5" r="2.5" />
    <circle cx="17.5" cy="17.5" r="2.5" />
  </Icon>
);

/** Open book: "Erlöskonten" (accounts). */
export const BookIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M4 19.5A2.5 2.5 0 0 1 6.5 17H20" />
    <path d="M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2Z" />
  </Icon>
);

/** Tag: "Kategorien". */
export const TagIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M20.59 13.41 13.42 20.58a2 2 0 0 1-2.83 0L2 12V2h10l8.59 8.59a2 2 0 0 1 0 2.82Z" />
    <line x1="7" y1="7" x2="7.01" y2="7" />
  </Icon>
);

/** Box: "Lieferung erfassen". */
export const PackageIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M21 8 12 3 3 8v8l9 5 9-5z" />
    <path d="M3 8l9 5 9-5" />
    <line x1="12" y1="13" x2="12" y2="21" />
  </Icon>
);

/** Two opposing arrows: "Umlagern". */
export const ArrowsLeftRightIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="4" y1="8" x2="20" y2="8" />
    <polyline points="16 4 20 8 16 12" />
    <line x1="20" y1="16" x2="4" y2="16" />
    <polyline points="8 12 4 16 8 20" />
  </Icon>
);

/** Sliders: "Korrektur". */
export const SlidersIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="4" y1="21" x2="4" y2="14" />
    <line x1="4" y1="10" x2="4" y2="3" />
    <line x1="12" y1="21" x2="12" y2="12" />
    <line x1="12" y1="8" x2="12" y2="3" />
    <line x1="20" y1="21" x2="20" y2="16" />
    <line x1="20" y1="12" x2="20" y2="3" />
    <line x1="1" y1="14" x2="7" y2="14" />
    <line x1="9" y1="8" x2="15" y2="8" />
    <line x1="17" y1="16" x2="23" y2="16" />
  </Icon>
);

/** Lines: "Lagerbewegungen". */
export const ListIcon = (p: IconProps) => (
  <Icon {...p}>
    <line x1="9" y1="6" x2="20" y2="6" />
    <line x1="9" y1="12" x2="20" y2="12" />
    <line x1="9" y1="18" x2="20" y2="18" />
    <line x1="4" y1="6" x2="4.01" y2="6" />
    <line x1="4" y1="12" x2="4.01" y2="12" />
    <line x1="4" y1="18" x2="4.01" y2="18" />
  </Icon>
);

/** Map pin: "Lagerorte". */
export const MapPinIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M12 21s-7-6.2-7-11.5a7 7 0 0 1 14 0C19 14.8 12 21 12 21z" />
    <circle cx="12" cy="9.5" r="2.5" />
  </Icon>
);

/** Eye: "ansehen" (read-only view). */
export const EyeIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
    <circle cx="12" cy="12" r="3" />
  </Icon>
);

/** Bookmark: "Bewegungsgründe". */
export const BookmarkIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M6 3h12v18l-6-4-6 4z" />
  </Icon>
);

/** Magnifying glass: the lookup of articles in movements. */
export const SearchIcon = (p: IconProps) => (
  <Icon {...p}>
    <circle cx="11" cy="11" r="7" />
    <line x1="21" y1="21" x2="16.65" y2="16.65" />
  </Icon>
);

/** Person with a magnifying glass: "Kunde suchen" at the till. */
export const UserSearchIcon = (p: IconProps) => (
  <Icon {...p}>
    <circle cx="10" cy="8" r="4" />
    <path d="M2 21v-1a6 6 0 0 1 6-6h1" />
    <circle cx="17" cy="17" r="3" />
    <line x1="22" y1="22" x2="19.2" y2="19.2" />
  </Icon>
);

/** Printer with a sheet coming out: "Etiketten drucken" (one label or one article). */
export const PrinterIcon = (p: IconProps) => (
  <Icon {...p}>
    <polyline points="6 9 6 2 18 2 18 9" />
    <path d="M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2" />
    <rect x="6" y="14" width="12" height="8" />
  </Icon>
);

/** Three stacked labels with a down arrow: "Alle Etiketten drucken" (a whole delivery). */
export const PrinterStackIcon = (p: IconProps) => (
  <Icon {...p}>
    <rect x="2" y="3" width="12" height="4" rx="1" />
    <rect x="2" y="9" width="12" height="4" rx="1" />
    <rect x="2" y="15" width="12" height="4" rx="1" />
    <line x1="20" y1="3" x2="20" y2="20" />
    <polyline points="16 16 20 20 24 16" />
  </Icon>
);

/** Camera: "Mit Kamera scannen". */
export const CameraIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M14.5 4h-5L7 7H4a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V9a2 2 0 0 0-2-2h-3l-2.5-3z" />
    <circle cx="12" cy="13" r="3" />
  </Icon>
);

/** Sun: the camera light ("Licht"). */
export const SunIcon = (p: IconProps) => (
  <Icon {...p}>
    <circle cx="12" cy="12" r="4" />
    <path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M4.93 19.07l1.41-1.41M17.66 6.34l1.41-1.41" />
  </Icon>
);

/** Up and down arrows: a sortable column that is not sorted. */
export const SortOffIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M8 4v16" />
    <path d="m4 8 4-4 4 4" />
    <path d="M16 20V4" />
    <path d="m12 16 4 4 4-4" />
  </Icon>
);

/** Arrow up: sorted ascending. */
export const SortAscIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M12 20V4" />
    <path d="m6 10 6-6 6 6" />
  </Icon>
);

/** Arrow down: sorted descending. */
export const SortDescIcon = (p: IconProps) => (
  <Icon {...p}>
    <path d="M12 4v16" />
    <path d="m6 14 6 6 6-6" />
  </Icon>
);

/** Cash register: "Kassa". */
export const BuildingIcon = (p: IconProps) => (
  <Icon {...p}>
    <rect x="4" y="3" width="16" height="18" rx="1" />
    <path d="M9 7h1M14 7h1M9 11h1M14 11h1M9 15h1M14 15h1" />
    <path d="M10 21v-3h4v3" />
  </Icon>
);

export const CashRegisterIcon = (p: IconProps) => (
  <Icon {...p}>
    <rect x="3" y="4" width="18" height="6" rx="1" />
    <path d="M5 10v10h14V10" />
    <line x1="9" y1="14" x2="15" y2="14" />
    <line x1="9" y1="17" x2="15" y2="17" />
  </Icon>
);

/** Card with a stripe: "Kartenterminal" (card payments, feature 013). */
export const CreditCardIcon = (p: IconProps) => (
  <Icon {...p}>
    <rect x="2" y="5" width="20" height="14" rx="2" />
    <line x1="2" y1="10" x2="22" y2="10" />
    <line x1="6" y1="15" x2="10" y2="15" />
  </Icon>
);
