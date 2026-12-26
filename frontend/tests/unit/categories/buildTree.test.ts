import { describe, expect, it } from "vitest";
import { buildTree, type CategoryListItem } from "../../../src/sections/admin/categories/buildTree";

// Assumed contract (T078): `buildTree(categories, { showInactive, search, collapsed })` takes the flat
// list in server order (top-level by name, each followed by its subcategories) and returns one group
// per visible top-level category: `{ category, children, expanded, hiddenChildren }`.

const account = {
  id: "acc",
  accountNumber: 4020,
  kind: "proceeds",
  name: "Erlöse 20 %",
  isActive: true,
};

function top(id: string, name: string, isActive = true, subs = 0): CategoryListItem {
  return {
    id,
    name,
    displayName: name,
    parentId: null,
    proceedsAccount: account,
    isActive,
    isLeaf: subs === 0,
    subcategoryCount: subs,
    activeArticleCount: 0,
    isBuiltIn: false,
    isCommission: false,
    etag: `"${id}"`,
  };
}

function sub(
  id: string,
  parent: CategoryListItem,
  name: string,
  isActive = true,
): CategoryListItem {
  return {
    id,
    name,
    displayName: `${parent.name} | ${name}`,
    parentId: parent.id,
    proceedsAccount: account,
    isActive,
    isLeaf: true,
    subcategoryCount: 0,
    activeArticleCount: 0,
    isBuiltIn: false,
    isCommission: false,
    etag: `"${id}"`,
  };
}

const deko = top("d", "Deko", true, 3);
const weihnachten = top("w", "Weihnachten", true, 3);
const ostern = top("o", "Ostern", false, 2);
const solo = top("s", "Solo");
// Deliberately not alphabetical inside the families: the order of the server list is kept.
const list: CategoryListItem[] = [
  deko,
  sub("d2", deko, "Zierrahmen"),
  sub("d1", deko, "Bilder"),
  sub("d3", deko, "Vasen", false),
  ostern,
  sub("o1", ostern, "Eier", false),
  sub("o2", ostern, "Hasen", false),
  solo,
  weihnachten,
  sub("w1", weihnachten, "Kerzen"),
  sub("w2", weihnachten, "Kugeln"),
  sub("w3", weihnachten, "Sterne"),
];

const none = new Set<string>();
const ids = (items: readonly CategoryListItem[]) => items.map((c) => c.id);

describe("buildTree", () => {
  it("groups subcategories under their parent without re-sorting", () => {
    const groups = buildTree(list, { showInactive: true, search: "", collapsed: none });
    expect(groups.map((g) => g.category.id)).toEqual(["d", "o", "s", "w"]);
    expect(ids(groups[0]!.children)).toEqual(["d2", "d1", "d3"]);
    expect(ids(groups[2]!.children)).toEqual([]);
    expect(ids(groups[3]!.children)).toEqual(["w1", "w2", "w3"]);
  });

  it("hides deactivated categories, and a deactivated parent hides its whole family", () => {
    const groups = buildTree(list, { showInactive: false, search: "", collapsed: none });
    expect(groups.map((g) => g.category.id)).toEqual(["d", "s", "w"]);
    expect(ids(groups[0]!.children)).toEqual(["d2", "d1"]);
  });

  it("collapses by id; collapsed parents report their hidden subcategories", () => {
    const groups = buildTree(list, {
      showInactive: false,
      search: "",
      collapsed: new Set(["w"]),
    });
    const w = groups.find((g) => g.category.id === "w")!;
    expect(w.expanded).toBe(false);
    expect(w.hiddenChildren).toBe(3);
    expect(ids(w.children)).toEqual(["w1", "w2", "w3"]);
    const d = groups.find((g) => g.category.id === "d")!;
    expect(d.expanded).toBe(true);
    expect(d.hiddenChildren).toBe(0);
  });

  it("counts only visible subcategories as hidden", () => {
    const groups = buildTree(list, {
      showInactive: false,
      search: "",
      collapsed: new Set(["d"]),
    });
    expect(groups.find((g) => g.category.id === "d")!.hiddenChildren).toBe(2);
  });

  it("shows a matching subcategory with its parent, expanded although collapsed", () => {
    const groups = buildTree(list, {
      showInactive: false,
      search: "kerzen",
      collapsed: new Set(["w"]),
    });
    expect(groups.map((g) => g.category.id)).toEqual(["w"]);
    expect(groups[0]!.expanded).toBe(true);
    expect(groups[0]!.hiddenChildren).toBe(0);
    expect(ids(groups[0]!.children)).toEqual(["w1"]);
  });

  it("shows all visible subcategories of a matching parent", () => {
    const groups = buildTree(list, { showInactive: false, search: "deko", collapsed: none });
    expect(groups.map((g) => g.category.id)).toEqual(["d"]);
    expect(ids(groups[0]!.children)).toEqual(["d2", "d1"]);
  });

  it("matches the own name only, ignoring case and surrounding blanks", () => {
    // "Weihnachten | Kerzen" is the display name; the parent's name alone must not match a child.
    const byParentName = buildTree(list, {
      showInactive: false,
      search: "  WEIHNACHTEN ",
      collapsed: none,
    });
    expect(byParentName.map((g) => g.category.id)).toEqual(["w"]);
    expect(ids(byParentName[0]!.children)).toEqual(["w1", "w2", "w3"]);
    const subOnly = buildTree(list, { showInactive: false, search: "STERNE", collapsed: none });
    expect(ids(subOnly[0]!.children)).toEqual(["w3"]);
    expect(buildTree(list, { showInactive: false, search: "zzz", collapsed: none })).toEqual([]);
  });

  it("does not show a hidden deactivated subcategory found by search", () => {
    expect(buildTree(list, { showInactive: false, search: "vasen", collapsed: none })).toEqual([]);
    const shown = buildTree(list, { showInactive: true, search: "vasen", collapsed: none });
    expect(ids(shown[0]!.children)).toEqual(["d3"]);
  });
});
