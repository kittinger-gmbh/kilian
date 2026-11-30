import { Link } from "react-router";
import {
  PauseCircleIcon,
  PencilIcon,
  PrinterIcon,
  RotateCcwIcon,
  TrashIcon,
} from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import rowStyles from "../../components/RowActionButton.module.css";
import { t } from "../../i18n/de";
import type { ArticleConfirmKind } from "./articleConfirmTexts";

interface ArticleActionButtonsProps {
  article: { id: string; name: string; isActive: boolean };
  /** The delete action is for Admins (`articles.delete`) only. */
  canDelete?: boolean;
  /** Edit, deactivate or reactivate and delete need `articles.edit`; without it only the print action shows. */
  canEdit?: boolean;
  /** Opens the confirmation of the action. */
  onAction?: (kind: ArticleConfirmKind) => void;
  /** The print action (`labels.print`), before the edit action; omitted where printing is not offered. */
  /** `unavailable`: the hint while no label printer can print (ui-routes "Print actions (changed)"). */
  print?: { hasMainEan: boolean; unavailable?: string | null; onPrint: () => void };
}

/**
 * Print (details page only), edit (a link), deactivate or reactivate, and delete for one article; the same icon
 * buttons in the list rows and in the details header. Labels name the article.
 */
export function ArticleActionButtons({
  article,
  canDelete = false,
  canEdit = true,
  onAction,
  print,
}: ArticleActionButtonsProps) {
  const { id, name, isActive } = article;
  const editLabel = t("articles.action.edit.label", { name });
  return (
    <>
      {print && (
        <RowActionButton
          tone="info"
          icon={<PrinterIcon />}
          label={t("labels.details.action", { name })}
          disabled={!print.hasMainEan || Boolean(print.unavailable)}
          disabledReason={
            print.hasMainEan ? (print.unavailable ?? undefined) : t("labels.unavailable.noEan")
          }
          onClick={print.onPrint}
        />
      )}
      {canEdit && (
        <>
          <Link
            to={`/artikelverwaltung/artikel/${id}/bearbeiten`}
            className={rowStyles.button}
            data-tone="info"
            aria-label={editLabel}
            title={editLabel}
          >
            <PencilIcon />
          </Link>
          {isActive ? (
            <RowActionButton
              tone="accent"
              icon={<PauseCircleIcon />}
              label={t("articles.action.deactivate.label", { name })}
              onClick={() => onAction?.("deactivate")}
            />
          ) : (
            <RowActionButton
              tone="success"
              icon={<RotateCcwIcon />}
              label={t("articles.action.reactivate.label", { name })}
              onClick={() => onAction?.("reactivate")}
            />
          )}
          {canDelete && (
            <RowActionButton
              tone="danger"
              icon={<TrashIcon />}
              label={t("articles.action.delete.label", { name })}
              onClick={() => onAction?.("delete")}
            />
          )}
        </>
      )}
    </>
  );
}
