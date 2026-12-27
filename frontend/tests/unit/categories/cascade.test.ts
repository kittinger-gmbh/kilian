import { describe, expect, it } from "vitest";
import type { CategoryListItem } from "../../../src/sections/admin/categories/buildTree";
import { cascadeTexts, successText } from "../../../src/sections/admin/categories/cascade";

// FR-029 confirmation texts (contracts/ui-routes.md "Kategorien"), built from the loaded list.

const account = { id: "a", accountNumber: 4020, kind: "proceeds", name: "Erlöse", isActive: true };

function cat(
  id: string,
  name: string,
  opts: { parent?: CategoryListItem; isActive?: boolean; subs?: number } = {},
): CategoryListItem {
  return {
    id,
    name,
    displayName: opts.parent ? `${opts.parent.name} | ${name}` : name,
    parentId: opts.parent?.id ?? null,
    proceedsAccount: account,
    isActive: opts.isActive ?? true,
    isLeaf: (opts.subs ?? 0) === 0,
    subcategoryCount: opts.subs ?? 0,
    activeArticleCount: 0,
    isBuiltIn: false,
    isCommission: false,
    etag: `"${id}"`,
  };
}

const tail =
  "und können nicht mehr für neue Artikel gewählt werden. Bestehende Artikel bleiben unverändert.";

describe("cascadeTexts", () => {
  it("deactivating a parent names its three active subcategories", () => {
    const weih = cat("w", "Weihnachten", { subs: 3 });
    const list = [
      weih,
      cat("k", "Kerzen", { parent: weih }),
      cat("g", "Kugeln", { parent: weih }),
      cat("s", "Sterne", { parent: weih }),
    ];
    const texts = cascadeTexts("deactivate", weih, list);
    expect(texts.title).toBe("Kategorie deaktivieren?");
    expect(texts.body).toBe(
      `„Weihnachten“ und ihre 3 Unterkategorien „Kerzen“, „Kugeln“ und „Sterne“ werden deaktiviert ${tail}`,
    );
    expect(texts.confirmLabel).toBe("Deaktivieren");
    expect(texts.tone).toBe("accent");
  });

  it("deactivating a parent with one active subcategory uses the singular", () => {
    const weih = cat("w", "Weihnachten", { subs: 1 });
    const texts = cascadeTexts("deactivate", weih, [weih, cat("k", "Kerzen", { parent: weih })]);
    expect(texts.body).toBe(
      `„Weihnachten“ und ihre Unterkategorie „Kerzen“ werden deaktiviert ${tail}`,
    );
  });

  it("does not name subcategories that are already deactivated", () => {
    const weih = cat("w", "Weihnachten", { subs: 3 });
    const list = [
      weih,
      cat("k", "Kerzen", { parent: weih }),
      cat("g", "Kugeln", { parent: weih, isActive: false }),
      cat("s", "Sterne", { parent: weih }),
    ];
    const body = cascadeTexts("deactivate", weih, list).body;
    expect(body).toBe(
      `„Weihnachten“ und ihre 2 Unterkategorien „Kerzen“ und „Sterne“ werden deaktiviert ${tail}`,
    );
    expect(body).not.toContain("Kugeln");
  });

  it("deactivating a parent whose subcategories are all deactivated names only the parent", () => {
    const weih = cat("w", "Weihnachten", { subs: 1 });
    const list = [weih, cat("k", "Kerzen", { parent: weih, isActive: false })];
    expect(cascadeTexts("deactivate", weih, list).body).toBe(
      "„Weihnachten“ wird deaktiviert und kann nicht mehr für neue Artikel gewählt werden. Bestehende Artikel bleiben unverändert.",
    );
  });

  it("deactivating a leaf or a subcategory names only itself (subcategory with its display name)", () => {
    const weih = cat("w", "Weihnachten", { subs: 1 });
    const kerzen = cat("k", "Kerzen", { parent: weih });
    const deko = cat("d", "Deko");
    const list = [deko, weih, kerzen];
    expect(cascadeTexts("deactivate", deko, list).body).toBe(
      "„Deko“ wird deaktiviert und kann nicht mehr für neue Artikel gewählt werden. Bestehende Artikel bleiben unverändert.",
    );
    expect(cascadeTexts("deactivate", kerzen, list).body).toBe(
      "„Weihnachten | Kerzen“ wird deaktiviert und kann nicht mehr für neue Artikel gewählt werden. Bestehende Artikel bleiben unverändert.",
    );
  });

  it("reactivating a subcategory with a deactivated parent reactivates the parent too", () => {
    const weih = cat("w", "Weihnachten", { subs: 2, isActive: false });
    const kerzen = cat("k", "Kerzen", { parent: weih, isActive: false });
    const texts = cascadeTexts("reactivate", kerzen, [
      weih,
      kerzen,
      cat("g", "Kugeln", { parent: weih, isActive: false }),
    ]);
    expect(texts.title).toBe("Kategorie reaktivieren?");
    expect(texts.body).toBe(
      "„Weihnachten | Kerzen“ und die übergeordnete Kategorie „Weihnachten“ werden reaktiviert und können wieder für neue Artikel gewählt werden. Die anderen Unterkategorien bleiben deaktiviert.",
    );
    expect(texts.confirmLabel).toBe("Reaktivieren");
    expect(texts.tone).toBe("success");
  });

  it("reactivating a parent with deactivated subcategories keeps them deactivated", () => {
    const weih = cat("w", "Weihnachten", { subs: 1, isActive: false });
    const texts = cascadeTexts("reactivate", weih, [
      weih,
      cat("k", "Kerzen", { parent: weih, isActive: false }),
    ]);
    expect(texts.body).toBe(
      "„Weihnachten“ wird reaktiviert. Die Unterkategorien bleiben deaktiviert und können einzeln reaktiviert werden.",
    );
  });

  it("reactivating with nothing extra names only the category", () => {
    const weih = cat("w", "Weihnachten", { subs: 1 });
    const kerzen = cat("k", "Kerzen", { parent: weih, isActive: false });
    const deko = cat("d", "Deko", { isActive: false });
    const list = [deko, weih, kerzen];
    expect(cascadeTexts("reactivate", deko, list).body).toBe(
      "„Deko“ wird reaktiviert und kann wieder für neue Artikel gewählt werden.",
    );
    expect(cascadeTexts("reactivate", kerzen, list).body).toBe(
      "„Weihnachten | Kerzen“ wird reaktiviert und kann wieder für neue Artikel gewählt werden.",
    );
  });
});

describe("successText", () => {
  it("counts the changed categories on deactivation", () => {
    expect(
      successText("deactivate", [
        { displayName: "Weihnachten" },
        { displayName: "Weihnachten | Kerzen" },
        { displayName: "Weihnachten | Kugeln" },
      ]),
    ).toBe("3 Kategorien deaktiviert.");
    expect(successText("deactivate", [{ displayName: "Deko" }])).toBe(
      "Kategorie Deko wurde deaktiviert.",
    );
  });

  it("counts the changed categories on reactivation", () => {
    expect(
      successText("reactivate", [
        { displayName: "Weihnachten | Kerzen" },
        { displayName: "Weihnachten" },
      ]),
    ).toBe("2 Kategorien reaktiviert.");
    expect(successText("reactivate", [{ displayName: "Deko" }])).toBe(
      "Kategorie Deko wurde reaktiviert.",
    );
  });
});
