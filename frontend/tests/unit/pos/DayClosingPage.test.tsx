// Red until T100 (frontend/src/sections/pos/DayClosingPage.tsx) exists: the page is a stub that renders nothing.
// Contract: ui-routes.md "Day closing" (target, mode switch, difference line, hint, "Tag abschließen", lastNumberChanged),
// openapi `closeDay` (only `counted` and `expectedLastNumber` are sent), design-guidelines 3p.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DayClosingPage } from "../../../src/sections/pos/DayClosingPage";
import { t } from "../../../src/i18n/de";
import { REGISTER_ID, cashier, eur, json, renderRoutes, setLayout } from "./posTestUtils";
import { amountOf, closeRequests, goToCount, overviewOf, serveClosing } from "./closingTestUtils";

const routes = [
  {
    path: "/kassa/:id/tagesabschluss",
    element: (
      <main>
        <DayClosingPage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
  { path: "/kassa/:id", element: <main>Verkauf</main> },
];

function openClosing(options: Parameters<typeof serveClosing>[0] = {}) {
  const fetchMock = serveClosing(options);
  const router = renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);
  return { fetchMock, router };
}

const totalField = () => screen.getByRole("textbox", { name: "Gezählter Betrag" });
const countField = (label: string) => screen.getByRole("textbox", { name: label });
const submit = () => screen.getByRole("button", { name: t("pos.closing.submit") });
const modeRadio = (name: "Gesamtbetrag" | "Nach Stückelung") => screen.getByRole("radio", { name });
const bodyText = () => document.body.textContent ?? "";

/** Types an amount into the total field, replacing what is there. */
async function countTotal(user: ReturnType<typeof userEvent.setup>, amount: string) {
  // The count opens by denomination; the total is the other mode.
  await user.click(modeRadio("Gesamtbetrag"));
  await user.clear(totalField());
  await user.type(totalField(), amount);
}

beforeEach(() => {
  setLayout(false);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("DayClosingPage", () => {
  it("shows the register name and a Kasse wechseln link that asks for the selection", async () => {
    const { router } = openClosing();
    expect((await screen.findByTestId("register-name")).textContent).toContain("Kasse 1");
    await userEvent.click(screen.getByRole("link", { name: "Kasse wechseln" }));
    expect(router.state.location.pathname).toBe("/kassa");
    expect(router.state.location.state).toEqual({ chooseRegister: true });
  });

  it("shows the business day, the target and the two counting modes", async () => {
    openClosing();
    expect(
      await screen.findByRole("heading", { name: t("pos.closing.title", { date: "14.11.2026" }) }),
    ).toBeTruthy();
    await goToCount(userEvent.setup());
    expect(bodyText()).toContain(t("pos.closing.target", { amount: eur(165.6) }));
    expect(modeRadio("Nach Stückelung").getAttribute("aria-checked")).toBe("true");
    expect(modeRadio("Gesamtbetrag").getAttribute("aria-checked")).toBe("false");
    // The denomination dialog is open at once.
    expect(document.activeElement).toBe(countField("500 €"));
  });

  it("sets the document title to Tagesabschluss with the register name", async () => {
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await waitFor(() =>
      expect(document.title).toBe(
        `${t("pos.closing.documentTitle", { register: "Kasse 1" })} – KILIAN`,
      ),
    );
    expect(document.title).toBe("Tagesabschluss Kasse 1 – KILIAN");
  });

  it("starts with Tag abschließen disabled while nothing is counted", async () => {
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    expect(submit().hasAttribute("disabled")).toBe(true);
  });

  it("a total below the target shows the shortage, the hint, and keeps the closing disabled", async () => {
    const user = userEvent.setup();
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await countTotal(user, "165,50");
    expect(bodyText()).toContain(t("pos.closing.short", { amount: eur(0.1) }));
    expect(bodyText()).toContain(t("pos.closing.hint"));
    expect(submit().hasAttribute("disabled")).toBe(true);
  });

  it("a total above the target shows the surplus with a plus sign and stays disabled", async () => {
    const user = userEvent.setup();
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await countTotal(user, "165,70");
    expect(bodyText()).toContain(t("pos.closing.over", { amount: eur(0.1) }));
    expect(submit().hasAttribute("disabled")).toBe(true);
  });

  it("an equal total says Stimmt, enables Tag abschließen and shows no hint", async () => {
    const user = userEvent.setup();
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await countTotal(user, "165,60");
    expect(bodyText()).toContain(t("pos.closing.equal"));
    expect(bodyText()).not.toContain(t("pos.closing.hint"));
    expect(submit().hasAttribute("disabled")).toBe(false);
  });

  it("counting by denomination sums the counts; switching to the total keeps the total", async () => {
    const user = userEvent.setup();
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await user.type(countField("100 €"), "1");
    await user.type(countField("50 €"), "1");
    await user.type(countField("5 €"), "3");
    await user.type(countField("50 ct"), "1");
    await user.type(countField("10 ct"), "1");

    expect(bodyText()).toContain(t("pos.closing.counted", { amount: eur(165.6) }));
    expect(bodyText()).toContain(t("pos.closing.equal"));
    expect(submit().hasAttribute("disabled")).toBe(false);

    await user.click(modeRadio("Gesamtbetrag"));
    expect(amountOf((totalField() as HTMLInputElement).value)).toBe(165.6);
    expect(bodyText()).toContain(t("pos.closing.equal"));
  });

  it("sends only counted and expectedLastNumber, then goes to the selection page", async () => {
    const user = userEvent.setup();
    const { fetchMock, router } = openClosing({
      overviews: [overviewOf({ balance: 165.6, lastNumber: 4 })],
    });
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await countTotal(user, "165,60");
    await user.click(submit());

    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    expect(closeRequests(fetchMock)).toEqual([{ counted: 165.6, expectedLastNumber: 4 }]);
    expect(Object.keys(closeRequests(fetchMock)[0]!).sort()).toEqual([
      "counted",
      "expectedLastNumber",
    ]);
  });

  it("Enter in the total field closes the day without the mouse", async () => {
    const user = userEvent.setup();
    const { fetchMock, router } = openClosing({
      overviews: [overviewOf({ balance: 165.6, lastNumber: 4 })],
    });
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await countTotal(user, "165,60{Enter}");

    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    expect(closeRequests(fetchMock)).toEqual([{ counted: 165.6, expectedLastNumber: 4 }]);
  });

  it("the denomination count opens in a dialog with the first field focused; Tab skips the steps and Enter moves on", async () => {
    const user = userEvent.setup();
    openClosing({ overviews: [overviewOf({ balance: 165.6, lastNumber: 4 })] });
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    expect(document.activeElement).toBe(countField("500 €"));

    await user.keyboard("1{Tab}");
    expect(document.activeElement).toBe(countField("200 €"));
    await user.keyboard("{Enter}");
    expect(document.activeElement).toBe(countField("100 €"));
  });

  it("Enter in the last denomination field closes the dialog; the day is closed with the button", async () => {
    const user = userEvent.setup();
    const { fetchMock, router } = openClosing({
      overviews: [overviewOf({ balance: 165.6, lastNumber: 4 })],
    });
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await user.type(countField("100 €"), "1");
    await user.type(countField("50 €"), "1");
    await user.type(countField("5 €"), "3");
    await user.type(countField("50 ct"), "1");
    await user.type(countField("10 ct"), "1{Enter}");
    expect(closeRequests(fetchMock)).toEqual([]);
    expect(screen.getByRole("button", { name: "Stückelung ändern" })).toBeTruthy();

    await user.click(submit());
    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    // The counted denominations go along (feature 012: the day report lists them).
    expect(closeRequests(fetchMock)).toEqual([
      {
        counted: 165.6,
        expectedLastNumber: 4,
        denominations: [
          { value: 100, count: 1 },
          { value: 50, count: 1 },
          { value: 5, count: 3 },
          { value: 0.5, count: 1 },
          { value: 0.1, count: 1 },
        ],
      },
    ]);
  });

  it("lastNumberChanged: the dialog says so, the figures refresh, and the next closing uses the new number", async () => {
    const user = userEvent.setup();
    const before = overviewOf({ balance: 165.6, lastNumber: 4 });
    const after = overviewOf({ balance: 170, lastNumber: 5 });
    const { fetchMock, router } = openClosing({
      overviews: [before, after],
      close: (body) =>
        body.expectedLastNumber === 4
          ? json(409, { code: "lastNumberChanged", overview: after })
          : json(201, {
              id: "0195f6a0-0000-7000-8000-0000000000f1",
              date: "2026-11-14",
              counted: body.counted,
              expected: body.counted,
              lastNumber: 5,
              figures: after.day!.figures,
              closedAt: new Date().toISOString(),
              closedBy: "Erika Muster",
              reopenedAt: null,
              reopenedBy: null,
            }),
    });
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    await countTotal(user, "165,60");
    await user.click(submit());

    const message = t("pos.refusal.lastNumberChanged");
    const text = await screen.findByText(message);
    const dialog = text.closest('dialog, [role="alertdialog"], [role="dialog"]');
    expect(dialog).not.toBeNull();
    await user.click(within(dialog as HTMLElement).getAllByRole("button")[0]!);

    // The amount has a no-break space, which the default text matcher normalizes away; compare the raw text.
    await waitFor(() =>
      expect(bodyText()).toContain(t("pos.closing.target", { amount: eur(170) })),
    );

    await countTotal(user, "170,00");
    await user.click(submit());
    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    expect(closeRequests(fetchMock).map((body) => body.expectedLastNumber)).toEqual([4, 5]);
    expect(closeRequests(fetchMock)[1]!.counted).toBe(170);
  });

  it("is accessible", async () => {
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("touch targets", () => {
  it("marks Tag abschließen as a primary touch target (56 px, FR-045)", async () => {
    openClosing();
    await screen.findByRole("heading", { name: /Tagesabschluss/ });
    await goToCount(userEvent.setup());
    expect(submit().getAttribute("data-touch")).toBe("primary");
  });
});
