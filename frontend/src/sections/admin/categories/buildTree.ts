/** Minimal category shape the tree needs (compatible with the generated API type). */
export interface CategoryListItem {
  id: string;
  name: string;
  displayName: string;
  parentId: string | null;
  /** `null` only for the built-in category "Kommissionsware" (feature 017). */
  proceedsAccount: { id: string; accountNumber: number; name: string; isActive: boolean } | null;
  isActive: boolean;
  isLeaf: boolean;
  subcategoryCount: number;
  /** Active articles of the category; a parent shows the sum of its subcategories (backend). */
  activeArticleCount: number;
  /** "Kommissionsware" itself (feature 017): fixed, so it cannot be renamed, deactivated or deleted. */
  isBuiltIn: boolean;
  /** "Kommissionsware" or one of its subcategories; a subcategory may book on a Verrechnungskonto. */
  isCommission: boolean;
  etag: string;
}

/** One top-level category with the subcategories that are visible under the current filters. */
export interface TreeGroup {
  category: CategoryListItem;
  /** Visible subcategories in server order (also while collapsed). */
  children: CategoryListItem[];
  /** `false` when collapsed: the children are not shown. */
  expanded: boolean;
  /** How many visible subcategories are hidden by the collapsed state. */
  hiddenChildren: number;
}

export interface TreeOptions {
  showInactive: boolean;
  search: string;
  /** Ids of collapsed parents; ignored for parents that are shown because a subcategory matches. */
  collapsed: ReadonlySet<string>;
}

const normalise = (text: string) => text.trim().toLocaleLowerCase("de");

/**
 * Turns the flat server list (top-level by name, each followed by its subcategories) into groups
 * without re-sorting. A deactivated parent hides its whole family unless `showInactive`; a search
 * matches the own name; a matching subcategory brings its parent along and forces it expanded, a
 * matching parent shows all its visible subcategories.
 */
export function buildTree(
  categories: readonly CategoryListItem[],
  { showInactive, search, collapsed }: TreeOptions,
): TreeGroup[] {
  const term = normalise(search);
  const matches = (c: CategoryListItem) => term === "" || normalise(c.name).includes(term);
  const childrenOf = new Map<string, CategoryListItem[]>();
  for (const c of categories) {
    if (c.parentId !== null) {
      const siblings = childrenOf.get(c.parentId) ?? [];
      siblings.push(c);
      childrenOf.set(c.parentId, siblings);
    }
  }

  const groups: TreeGroup[] = [];
  for (const parent of categories) {
    if (parent.parentId !== null || (!showInactive && !parent.isActive)) {
      continue;
    }
    const visible = (childrenOf.get(parent.id) ?? []).filter((c) => showInactive || c.isActive);
    const parentMatches = matches(parent);
    const children = parentMatches ? visible : visible.filter(matches);
    if (!parentMatches && children.length === 0) {
      continue;
    }
    const forcedOpen = term !== "" && !parentMatches;
    const expanded = forcedOpen || !collapsed.has(parent.id);
    groups.push({
      category: parent,
      children,
      expanded,
      hiddenChildren: expanded ? 0 : children.length,
    });
  }
  return groups;
}
