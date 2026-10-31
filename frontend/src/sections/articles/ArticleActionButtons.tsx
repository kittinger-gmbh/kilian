import { Link } from "react-router";
import { PauseCircleIcon, PencilIcon, RotateCcwIcon, TrashIcon } from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import rowStyles from "../../components/RowActionButton.module.css";
import { t } from "../../i18n/de";
import type { ArticleConfirmKind } from "./articleConfirmTexts";

interface ArticleActionButtonsProps {
  article: { id: string; name: string; isActive: boolean };
  /** The delete action is for Admins (`articles.delete`) only. */
  canDelete: boolean;
  /** Opens the confirmation of the action. */
  onAction: (kind: ArticleConfirmKind) => void;
}

/**
 * Edit (a link), deactivate or reactivate, and delete for one article; the same icon buttons in the
 * list rows and in the details header. Labels name the article.
 */
export function ArticleActionButtons({ article, canDelete, onAction }: ArticleActionButtonsProps) {
  const { id, name, isActive } = article;
  const editLabel = t("articles.action.edit.label", { name });
  return (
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
          onClick={() => onAction("deactivate")}
        />
      ) : (
        <RowActionButton
          tone="success"
          icon={<RotateCcwIcon />}
          label={t("articles.action.reactivate.label", { name })}
          onClick={() => onAction("reactivate")}
        />
      )}
      {canDelete && (
        <RowActionButton
          tone="danger"
          icon={<TrashIcon />}
          label={t("articles.action.delete.label", { name })}
          onClick={() => onAction("delete")}
        />
      )}
    </>
  );
}
