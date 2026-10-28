import { useState } from "react";
import logoSrc from "../assets/brand/kilian-logo-345x80.webp";
import iconSrc from "../assets/brand/kilian-icon-64.webp";
import styles from "./Logo.module.css";

/**
 * KILIAN logo: the full logo from 768 px up, the icon below. The box has a fixed size, so a failed
 * image load shows the text "KILIAN" in the same space instead of shifting the layout.
 */
export function Logo() {
  const [failed, setFailed] = useState(false);

  return (
    <span className={styles.box} data-state={failed ? "fallback" : "image"}>
      {failed ? (
        <span className={styles.text}>KILIAN</span>
      ) : (
        <picture>
          <source media="(min-width: 768px)" srcSet={logoSrc} type="image/webp" />
          <img
            className={styles.image}
            src={iconSrc}
            alt="KILIAN"
            width={32}
            height={32}
            onError={() => setFailed(true)}
          />
        </picture>
      )}
    </span>
  );
}
