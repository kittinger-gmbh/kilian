import { useCallback, useEffect, useId, type ReactNode } from "react";
import { Link, useParams } from "react-router";
import { useResourceApi } from "../../api/useResourceApi";
import { BackLink } from "../../components/BackLink";
import {
  DetailsHeader,
  DetailsPlaceholder,
  Fields,
  detailsStyles as styles,
} from "../../components/DetailsParts";
import { formatDate, formatTime } from "../../components/formatStamp";
import { HistorySection, type Stamp } from "../../components/HistoryList";
import { useDetails } from "../../components/useDetails";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { articleHistoryFormat } from "./articleHistory";
import { formatForDisplay } from "./ean";
import { formatEuro } from "./formatEuro";
import type { ArticleDetails } from "./types";
import articleStyles from "./ArticleDetailsPage.module.css";

const LIST = "/artikelverwaltung/artikel";

function stampText(stamp: Stamp): string {
  const params = { date: formatDate(stamp.at), time: formatTime(stamp.at) };
  return stamp.by
    ? t("common.details.stamp", { ...params, name: stamp.by })
    : t("common.history.entry.when", params);
}

/**
 * A vendor or category as text, linked when the viewer may open its master data; a deactivated
 * one is marked "(deaktiviert)".
 */
function reference(name: string, isActive: boolean, link: string | null): ReactNode {
  return (
    <>
      {link ? <Link to={link}>{name}</Link> : name}
      {!isActive && ` ${t("articles.details.inactiveReference")}`}
    </>
  );
}

/** Read-only details of one article (`/artikelverwaltung/artikel/:id`) with the full history below. */
export function ArticleDetailsPage() {
  const { id = "" } = useParams();
  const { get, history } = useResourceApi("/api/articles");
  const { hasPermission } = useSession();
  const load = useCallback((articleId: string) => get<ArticleDetails>(articleId), [get]);
  const { state, version, retry } = useDetails(load, id);
  const headingId = useId();

  const article = state.status === "ready" ? state.details : null;
  const name = article?.name ?? null;
  useEffect(() => {
    document.title = `${name ?? t("articles.details.title")} – KILIAN`;
  }, [name]);

  if (!article || name === null) {
    return (
      <DetailsPlaceholder
        state={state.status === "ready" ? { status: "loading" } : state}
        fallback={LIST}
        title={t("articles.details.title")}
        goneText={t("articles.details.gone")}
        onRetry={retry}
      />
    );
  }

  const { vendor, category } = article;

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <DetailsHeader headingId={headingId} title={article.name} isActive={article.isActive}>
        {null}
      </DetailsHeader>
      <Fields
        items={[
          [t("articles.details.articleNumber"), String(article.articleNumber)],
          [
            t("articles.form.vendor"),
            reference(
              vendor.name,
              vendor.isActive,
              hasPermission("vendors.manage") ? `/admin/lieferanten/${vendor.id}` : null,
            ),
          ],
          [
            t("articles.form.category"),
            reference(
              category.displayName,
              category.isActive,
              hasPermission("categories.manage") ? `/admin/kategorien/${category.id}` : null,
            ),
          ],
          [t("articles.form.buyingPrice"), formatEuro(Number(article.buyingPrice))],
          [t("articles.form.sellingPrice"), formatEuro(Number(article.sellingPrice))],
          [
            t("common.status"),
            t(article.isActive ? "common.status.active" : "common.status.inactive"),
          ],
          [
            t("articles.ean.label"),
            article.eans.length === 0 ? (
              t("common.none")
            ) : (
              <ul className={articleStyles.eans}>
                {article.eans.map((ean) => (
                  <li key={ean.ean}>
                    {formatForDisplay(ean.ean)}
                    {ean.isCustom && (
                      <>
                        {" "}
                        <span className={styles.badge}>{t("articles.ean.custom")}</span>
                      </>
                    )}
                  </li>
                ))}
              </ul>
            ),
          ],
        ]}
      />
      <div className={styles.stamps} role="group" aria-label={t("common.details.stamps")}>
        <Fields
          items={[
            [t("common.details.created"), stampText(article.created)],
            [t("common.details.lastChanged"), stampText(article.lastChanged)],
          ]}
        />
      </div>
      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...articleHistoryFormat}
      />
    </section>
  );
}
