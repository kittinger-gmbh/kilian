// Red until T072 (frontend/src/sections/articles/ArticleSearchDialog.tsx): `initial.q` and `pickActiveOnly` are
// accepted by the props but have no effect yet. Contract: research R9 (point of sale), ui-routes "Changes in other
// screens" (article search dialog). The existing behaviour is covered by ArticleSearchDialog.test.tsx.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ArticleSearchDialog } from "../../../src/sections/articles/ArticleSearchDialog";
import type { Article } from "../../../src/sections/articles/types";
import { renderWithAuth, servePos } from "../pos/posTestUtils";
import { setViewport } from "../shellTestUtils";

let onPick: ReturnType<typeof vi.fn<(article: Article) => void>>;
let onClose: ReturnType<typeof vi.fn<() => void>>;
let fetchMock: ReturnType<typeof servePos>;

function renderDialog(props: {
  initial?: { name?: string; ean?: string; q?: string };
  pickActiveOnly?: boolean;
}) {
  return renderWithAuth(
    <MemoryRouter initialEntries={["/kassa/0195f6a0-0000-7000-8000-000000000001"]}>
      <ArticleSearchDialog onPick={onPick} onClose={onClose} {...props} />
    </MemoryRouter>,
  );
}

const searches = () =>
  fetchMock.mock.calls
    .map(([url]) => String(url))
    .filter((url) => url.startsWith("/api/articles?"));

beforeEach(() => {
  setViewport(false);
  onPick = vi.fn<(article: Article) => void>();
  onClose = vi.fn<() => void>();
  fetchMock = servePos();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("article search dialog for the point of sale", () => {
  it("prefills the scanned text as the name and searches at once, without Suchen", async () => {
    renderDialog({ initial: { q: "Duft" } });

    expect(await screen.findByText("2 Artikel gefunden")).toBeTruthy();
    expect(searches()).toEqual([expect.stringContaining("name=Duft")]);
    expect(screen.getByRole("textbox", { name: "Name enthält" })).toHaveProperty("value", "Duft");
    expect(onPick).not.toHaveBeenCalled();
  });

  it("shows Deaktiviert and disables Auswählen for deactivated rows with pickActiveOnly", async () => {
    const user = userEvent.setup();
    renderDialog({ initial: { q: "Kerze" }, pickActiveOnly: true });
    await screen.findByText("2 Artikel gefunden");

    const deactivated = screen.getByRole("row", { name: /Restposten Kerze/ });
    expect(within(deactivated).getByText("Deaktiviert")).toBeTruthy();
    expect(within(deactivated).getByRole("button", { name: "Auswählen" })).toHaveProperty(
      "disabled",
      true,
    );

    const active = screen.getByRole("row", { name: /Stumpenkerze rot/ });
    expect(within(active).getByRole("button", { name: "Auswählen" })).toHaveProperty(
      "disabled",
      false,
    );
    await user.click(within(active).getByRole("button", { name: "Auswählen" }));
    await waitFor(() => expect(onPick).toHaveBeenCalledTimes(1));
  });

  it("keeps Auswählen enabled for deactivated rows without pickActiveOnly", async () => {
    renderDialog({ initial: { q: "Kerze" } });
    await screen.findByText("2 Artikel gefunden");

    const deactivated = screen.getByRole("row", { name: /Restposten Kerze/ });
    expect(within(deactivated).getByRole("button", { name: "Auswählen" })).toHaveProperty(
      "disabled",
      false,
    );
  });
});
