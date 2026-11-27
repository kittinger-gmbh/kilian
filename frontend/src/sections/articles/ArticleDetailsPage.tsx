import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { readPrintDialog } from "../labels/printDialogRestore";
import { useResourceApi } from "../../api/useResourceApi";
import { BackLink } from "../../components/BackLink";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { Collapsible } from "../../components/Collapsible";
import {
  DetailsHeader,
  DetailsPlaceholder,
  Fields,
  detailsStyles as styles,
} from "../../components/DetailsParts";
import tableStyles from "../../components/ListTable.module.css";
import { formatDate, formatTime } from "../../components/formatStamp";
import { HistorySection, type Stamp } from "../../components/HistoryList";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { useDetails } from "../../components/useDetails";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { LabelPrintDialog } from "../labels/LabelPrintDialog";
import { usePrintAvailability } from "../printers/usePrintAvailability";
import { labelSentToText } from "../labels/labelTexts";
import { ArticleActionButtons } from "./ArticleActionButtons";
import { ArticleMovements } from "./ArticleMovements";
import {
  articleConfirmTexts,
  articleDoneText,
  closedArticleTexts,
  type ArticleConfirmKind,
} from "./articleConfirmTexts";
import { articleHistoryFormat } from "./articleHistory";
import { formatForDisplay } from "./ean";
import { formatQuantity } from "../stock/formatQuantity";
import type { ArticleDetails } from "./types";
import { formatEuro } from "./formatEuro";
import { handedOver } from "./handedOver";
import { readArticle } from "./readArticle";
import articleStyles from "./ArticleDetailsPage.module.css";
import { Badge } from "../../components/Badge";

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
  const { api, history, setActive, remove } = useResourceApi("/api/articles");
  const { hasPermission } = useSession();
  const load = useCallback((articleId: string) => readArticle(api, articleId), [api]);
  const { state, version, refresh, retry } = useDetails(load, id);
  const headingId = useId();
  const navigate = useNavigate();
  const location = useLocation();
  const [message, setMessage] = useState<StatusMessage | null>(() => handedOver(location.state));
  const dismissMessage = useCallback(() => setMessage(null), []);
  const [pending, setPending] = useState<ArticleConfirmKind | null>(null);
  // A quantity dialog left for the printer page is opened again on return (printDialogRestore.ts).
  const [restoringPrint] = useState(() => readPrintDialog("article", id) !== null);
  const [printing, setPrinting] = useState(restoringPrint);
  // The print action polls the printers every 30 s while visible (ui-routes "Print actions (changed)").
  const availability = usePrintAvailability();
  // The movements are read on the first expansion only.
  const [movementsOpened, setMovementsOpened] = useState(false);

  // A message handed over by the edit page is shown once: the address is replaced without it.
  useEffect(() => {
    if (handedOver(location.state)) {
      void navigate(`${location.pathname}${location.search}`, { replace: true, state: null });
    }
  }, [location, navigate]);

  const article = state.status === "ready" ? state.details.article : null;
  const etag = state.status === "ready" ? state.details.etag : "";
  const name = article?.name ?? null;
  useEffect(() => {
    document.title = `${name ?? t("articles.details.title")} – KILIAN`;
  }, [name]);

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!article || pending === null) return false;
    const kind = pending;
    const result =
      kind === "delete" ? await remove(id, etag) : await setActive(id, kind === "reactivate", etag);
    if (result.kind === "hasStockMovements") {
      setPending(null);
      setMessage({
        tone: "error",
        text: t(
          result.count === 1 ? "articles.hasStockMovements.one" : "articles.hasStockMovements",
          { name: article.name, count: result.count },
        ),
      });
      return false;
    }
    if (result.kind === "hasInventoryEntries") {
      setPending(null);
      setMessage({
        tone: "error",
        text: t(
          result.count === 1 ? "articles.hasInventoryEntries.one" : "articles.hasInventoryEntries",
          { name: article.name, count: result.count },
        ),
      });
      return false;
    }
    if (result.kind === "hasStock") {
      setPending(null);
      setMessage({
        tone: "error",
        text: t("articles.hasStock", {
          name: article.name,
          count: formatQuantity(result.stockTotal ?? 0),
        }),
      });
      refresh();
      return false;
    }
    if (result.kind !== "saved" && result.kind !== "conflict" && result.kind !== "gone") {
      return true;
    }
    setPending(null);
    if (result.kind === "gone") {
      void navigate(LIST, {
        state: { statusMessage: { tone: "error", text: t("articles.gone") } },
      });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("articles.conflict") });
      refresh();
    } else if (kind === "delete") {
      const text = articleDoneText(kind, article.name);
      void navigate(LIST, { state: { statusMessage: { tone: "success", text } } });
    } else {
      setMessage({ tone: "success", text: articleDoneText(kind, article.name) });
      refresh();
    }
    return false;
  };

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
  const canEdit = hasPermission("articles.edit");
  const canDelete = hasPermission("articles.delete");
  const canViewMovements = hasPermission("stockMovements.view");
  const canPrint = hasPermission("labels.print");
  const hasMainEan = article.eans.some((ean) => ean.isMain);

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <DetailsHeader headingId={headingId} title={article.name} isActive={article.isActive}>
        {(canEdit || canPrint) && (
          <ArticleActionButtons
            article={{ id, name: article.name, isActive: article.isActive }}
            canDelete={canDelete}
            canEdit={canEdit}
            onAction={setPending}
            print={
              canPrint
                ? {
                    hasMainEan,
                    unavailable: availability.hint,
                    onPrint: () => setPrinting(true),
                  }
                : undefined
            }
          />
        )}
      </DetailsHeader>
      {canPrint && !hasMainEan && (
        <p className={articleStyles.muted}>{t("labels.unavailable.noEan")}</p>
      )}
      {canPrint && hasMainEan && availability.hint && (
        <p className={articleStyles.muted}>{availability.hint}</p>
      )}
      <div className={articleStyles.groups}>
        <Group title={t("articles.details.group.article")}>
          <Terms
            items={[
              [
                t("articles.form.vendor"),
                reference(
                  vendor.name,
                  vendor.isActive,
                  hasPermission("vendors.manage") ? `/admin/lieferanten/${vendor.id}` : null,
                ),
              ],
              [t("articles.details.manufacturerNumber"), article.manufacturerNumber ?? "—"],
              [
                t("articles.form.category"),
                reference(
                  category.displayName,
                  category.isActive,
                  hasPermission("categories.manage") ? `/admin/kategorien/${category.id}` : null,
                ),
              ],
              [
                t("common.status"),
                t(article.isActive ? "common.status.active" : "common.status.inactive"),
              ],
            ]}
          />
        </Group>
        <Group title={t("articles.details.group.prices")}>
          <Terms
            items={[
              [t("articles.form.buyingPrice"), formatEuro(Number(article.buyingPrice))],
              [t("articles.form.sellingPrice"), formatEuro(Number(article.sellingPrice))],
              [
                t("articles.form.valuation"),
                article.valuation === null || article.valuation === undefined
                  ? t("articles.details.noValuation")
                  : formatEuro(Number(article.valuation)),
              ],
            ]}
          />
        </Group>
        <Group title={t("articles.ean.label")}>
          {article.eans.length === 0 ? (
            <p className={articleStyles.none}>{t("common.none")}</p>
          ) : (
            <ul className={articleStyles.eans}>
              {/* The main EAN first; the others keep the order they were added in (the sort is stable). */}
              {[...article.eans]
                .sort((a, b) => Number(b.isMain) - Number(a.isMain))
                .map((ean) => (
                  <li key={ean.ean}>
                    {formatForDisplay(ean.ean)}
                    {ean.isMain && (
                      <>
                        {" "}
                        <Badge>{t("articles.ean.main.badge")}</Badge>
                      </>
                    )}
                    {ean.isCustom && (
                      <>
                        {" "}
                        <Badge>{t("articles.ean.custom")}</Badge>
                      </>
                    )}
                  </li>
                ))}
            </ul>
          )}
        </Group>
      </div>
      <div className={styles.stamps} role="group" aria-label={t("common.details.stamps")}>
        <Fields
          items={[
            [t("common.details.created"), stampText(article.created)],
            [t("common.details.lastChanged"), stampText(article.lastChanged)],
          ]}
        />
      </div>
      <StockSection stock={article.stock} />
      {canViewMovements && (
        <Collapsible
          title={t("stock.movements.title")}
          className={styles.wide}
          onToggle={(open) => open && setMovementsOpened(true)}
        >
          <ArticleMovements api={api} articleId={id} active={movementsOpened} />
        </Collapsible>
      )}
      <HistorySection
        collapsible
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...articleHistoryFormat}
      />
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? articleConfirmTexts(pending, article.name) : closedArticleTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      {printing && (
        <LabelPrintDialog
          articleId={id}
          prefill={1}
          restoring={restoringPrint}
          onClose={() => setPrinting(false)}
          onPrinted={({ labelCount, articleName, printerName }) => {
            setPrinting(false);
            setMessage({
              tone: "success",
              text: labelSentToText(labelCount, articleName, printerName),
            });
          }}
        />
      )}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}

/** A labelled group of the data block: a `section` with an `h2` title (guidelines 3a). */
function Group({ title, children }: { title: string; children: ReactNode }) {
  const headingId = useId();
  return (
    <section className={articleStyles.group} aria-labelledby={headingId}>
      <h2 id={headingId} className={articleStyles.groupTitle}>
        {title}
      </h2>
      {children}
    </section>
  );
}

/** The terms of one group: a single-column `<dl>`, each term above its value. */
function Terms({ items }: { items: readonly (readonly [string, ReactNode])[] }) {
  return (
    <dl className={articleStyles.terms}>
      {items.map(([term, value]) => (
        <div key={term}>
          <dt>{term}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

/** The stock of the article per location with the total (feature 005, ui-routes "Article details"). */
function StockSection({ stock }: { stock: ArticleDetails["stock"] }) {
  const headingId = useId();
  return (
    <section aria-labelledby={headingId}>
      <h2 id={headingId}>{t("articles.details.stock")}</h2>
      {stock.locations.length === 0 ? (
        <p>{t("articles.details.stock.none")}</p>
      ) : (
        <table className={tableStyles.table} aria-labelledby={headingId}>
          <thead>
            <tr>
              <th scope="col">{t("articles.details.stock.location")}</th>
              <th scope="col" className={tableStyles.numeric}>
                {t("articles.details.stock.quantity")}
              </th>
            </tr>
          </thead>
          <tbody>
            {stock.locations.map((entry) => (
              <tr key={entry.location.id}>
                <td>
                  {entry.location.name}
                  {!entry.location.isActive && (
                    <>
                      {" "}
                      <span className={articleStyles.muted}>
                        {t("articles.details.inactiveReference")}
                      </span>
                    </>
                  )}
                </td>
                <td className={tableStyles.numeric}>{formatQuantity(Number(entry.quantity))}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">{t("articles.details.stock.total")}</th>
              <td className={tableStyles.numeric}>{formatQuantity(Number(stock.total))}</td>
            </tr>
          </tfoot>
        </table>
      )}
    </section>
  );
}
