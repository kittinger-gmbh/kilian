import { useId } from "react";
import { Link } from "react-router";
import { t } from "../i18n/de";
import styles from "./RelatedLinks.module.css";
import { Badge } from "./Badge";

export interface RelatedLinkItem {
  id: string;
  to: string;
  label: string;
  isActive: boolean;
}

/** An `h2` and a list of links to related items; inactive ones carry a "Deaktiviert" text badge. */
export function RelatedLinks({
  heading,
  items,
}: {
  heading: string;
  items: readonly RelatedLinkItem[];
}) {
  const headingId = useId();
  return (
    <section className={styles.section} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.title}>
        {heading}
      </h2>
      {items.length === 0 ? (
        <p className={styles.empty}>{t("common.none")}</p>
      ) : (
        <ul className={styles.list}>
          {items.map((item) => (
            <li key={item.id}>
              <Link className={styles.link} to={item.to}>
                {item.label}
              </Link>
              {!item.isActive && (
                <>
                  {" "}
                  <Badge>{t("common.status.inactive")}</Badge>
                </>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
