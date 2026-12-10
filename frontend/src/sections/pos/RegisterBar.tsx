import { Link } from "react-router";
import { CashRegisterIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { CHOOSE_REGISTER_STATE } from "./chooseRegister";
import styles from "./RegisterBar.module.css";

/**
 * The header line of a register screen: the register's icon and name (the page title on the sale screen, a line above
 * the title elsewhere) and the link "Kasse wechseln" to the register selection, which it shows instead of reopening the
 * last register.
 */
export function RegisterBar({ name, heading = false }: { name: string | null; heading?: boolean }) {
  const label = (
    <>
      <CashRegisterIcon size={28} /> {name}
    </>
  );
  return (
    <div className={styles.bar}>
      {heading ? (
        <h1 className={styles.name}>{label}</h1>
      ) : (
        name !== null && (
          <p className={styles.name} data-testid="register-name">
            {label}
          </p>
        )
      )}
      <Link to="/kassa" state={CHOOSE_REGISTER_STATE} className={styles.switch}>
        {t("nav.pos.switch")}
      </Link>
    </div>
  );
}
