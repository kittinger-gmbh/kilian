import { useId, useState, type ReactNode } from "react";
import { ChevronDownIcon, ChevronRightIcon } from "./Icons";
import styles from "./Collapsible.module.css";

interface CollapsibleProps {
  /** The heading text and the name of the toggle. */
  title: string;
  /** Heading level; details pages use `h2` (the default). */
  level?: 2 | 3;
  /** Collapsed on opening unless stated otherwise (guidelines 3k). */
  defaultOpen?: boolean;
  /** Called after every toggle with the new state. */
  onToggle?: (open: boolean) => void;
  /** Extra class for the section (for example a wider maximum width). */
  className?: string;
  /** The panel content; it stays mounted while collapsed (`hidden`), so loaded data is kept. */
  children: ReactNode;
}

/**
 * A section that can be folded (guidelines 3k): the heading keeps its level and holds one button with a chevron, the title,
 * `aria-expanded` and `aria-controls`. The panel is hidden while collapsed. The state is component state only.
 */
export function Collapsible({
  title,
  level = 2,
  defaultOpen = false,
  onToggle,
  className,
  children,
}: CollapsibleProps) {
  const ids = useId();
  const headingId = `${ids}-heading`;
  const panelId = `${ids}-panel`;
  const [open, setOpen] = useState(defaultOpen);
  const Heading = level === 2 ? "h2" : "h3";
  const Chevron = open ? ChevronDownIcon : ChevronRightIcon;
  const toggle = () => {
    onToggle?.(!open);
    setOpen(!open);
  };
  return (
    <section className={className ? `${styles.section} ${className}` : styles.section}>
      <Heading id={headingId} className={styles.heading}>
        <button
          type="button"
          tabIndex={0}
          className={styles.toggle}
          aria-expanded={open}
          aria-controls={panelId}
          onClick={toggle}
        >
          <Chevron size={20} />
          <span>{title}</span>
        </button>
      </Heading>
      <div id={panelId} role="region" aria-labelledby={headingId} hidden={!open}>
        {children}
      </div>
    </section>
  );
}
