import type { ReactNode } from "react";
import { Link } from "react-router";
import { ChevronDownIcon, ChevronRightIcon } from "../../../components/Icons";
import styles from "../../../components/ListTable.module.css";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import type { CategoryListItem, TreeGroup } from "./buildTree";
import tree from "./CategoryTree.module.css";
import { Badge } from "../../../components/Badge";

interface CategoryTreeProps {
  groups: readonly TreeGroup[];
  onToggle: (id: string) => void;
  /** `isTopLevel` is true for parents and leaf top-level rows (they can take subcategories). */
  renderActions?: (category: CategoryListItem, isTopLevel: boolean) => ReactNode;
}

export const rowId = (id: string) => `category-row-${id}`;

function AccountCell({ category }: { category: CategoryListItem }) {
  const account = category.proceedsAccount;
  return (
    <td className={styles.labelled} data-label={t("categories.column.account")}>
      <span className={styles.nameText}>
        {account ? formatAccountLabel(account.accountNumber, account.name) : "–"}
      </span>
      {account && !account.isActive && <Badge>{t("common.status.inactive")}</Badge>}
    </td>
  );
}

/** Active articles of one category (the parents show the sum of their subcategories). */
function CountCell({ category }: { category: CategoryListItem }) {
  return (
    <td className={styles.numeric} data-label={t("categories.column.activeArticles")}>
      {category.activeArticleCount.toLocaleString("de-DE")}
    </td>
  );
}

/** One semantic table; subcategory rows follow their parent. Below 768 px it is laid out as cards. */
export function CategoryTree({ groups, onToggle, renderActions }: CategoryTreeProps) {
  return (
    <table className={`${styles.table} ${tree.tree}`}>
      <caption className={styles.visuallyHidden}>{t("categories.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("categories.column.name")}</th>
          <th scope="col" className={`${styles.secondary} ${tree.account}`}>
            {t("categories.column.account")}
          </th>
          <th scope="col" className={styles.numeric}>
            {t("categories.column.activeArticles")}
          </th>
          <th scope="col" className={`${styles.actionsHeader} ${tree.actions}`}>
            {t("common.column.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {groups.map((group) => (
          <GroupRows
            key={group.category.id}
            group={group}
            onToggle={onToggle}
            renderActions={renderActions}
          />
        ))}
      </tbody>
    </table>
  );
}

interface GroupRowsProps extends Pick<CategoryTreeProps, "onToggle" | "renderActions"> {
  group: TreeGroup;
}

function GroupRows({
  group: { category, children: subs, expanded, hiddenChildren },
  onToggle,
  renderActions,
}: GroupRowsProps) {
  const hasChildren = subs.length > 0;
  return (
    <>
      <tr id={rowId(category.id)}>
        <th scope="row" className={styles.name}>
          <span className={tree.nameCell}>
            {hasChildren ? (
              <button
                type="button"
                tabIndex={0}
                className={tree.toggle}
                aria-expanded={expanded}
                aria-controls={subs.map((c) => rowId(c.id)).join(" ")}
                aria-label={t(expanded ? "categories.collapse" : "categories.expand", {
                  name: category.name,
                })}
                title={t(expanded ? "categories.collapse" : "categories.expand", {
                  name: category.name,
                })}
                onClick={() => onToggle(category.id)}
              >
                {expanded ? <ChevronDownIcon /> : <ChevronRightIcon />}
              </button>
            ) : (
              <span className={tree.toggleSpace} aria-hidden="true" />
            )}
            <Link className={styles.nameLink} to={`/admin/kategorien/${category.id}`}>
              {category.name}
            </Link>
            {!category.isActive && <Badge>{t("common.status.inactive")}</Badge>}
            {category.isBuiltIn && <Badge>{t("categories.builtIn")}</Badge>}
            {(!category.isLeaf || category.isBuiltIn) && (
              <Badge>{t("categories.notSelectable")}</Badge>
            )}
            {hiddenChildren > 0 && (
              <span className={tree.collapsedCount}>
                {hiddenChildren === 1
                  ? t("categories.collapsedChildren.one")
                  : t("categories.collapsedChildren.other", { count: hiddenChildren })}
              </span>
            )}
          </span>
        </th>
        <AccountCell category={category} />
        <CountCell category={category} />
        <td className={styles.actions}>{renderActions?.(category, true)}</td>
      </tr>
      {expanded &&
        subs.map((child) => (
          <tr key={child.id} id={rowId(child.id)} data-parent={category.id} className={tree.sub}>
            <th scope="row" className={styles.name}>
              <span className={tree.nameCell}>
                <Link className={styles.nameLink} to={`/admin/kategorien/${child.id}`}>
                  {child.name}
                  <span className={styles.visuallyHidden}>
                    {t("categories.subcategoryOf", { name: "", parent: category.name })}
                  </span>
                </Link>
                {!child.isActive && <Badge>{t("common.status.inactive")}</Badge>}
              </span>
            </th>
            <AccountCell category={child} />
            <CountCell category={child} />
            <td className={styles.actions}>{renderActions?.(child, false)}</td>
          </tr>
        ))}
    </>
  );
}
