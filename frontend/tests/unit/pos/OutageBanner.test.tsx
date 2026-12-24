// Feature 012 (T094): the outage banner above the basket of the sales screen. Texts per outage kind; only a device
// failure offers the null receipt that ends it. Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md
// "Kassa: sales screen (changed)", "Outage banner".
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { OutageBanner } from "../../../src/sections/pos/OutageBanner";
import { renderWithAuth } from "./posTestUtils";

// 09:05 in local time, so the HH:mm text does not depend on the test machine's zone.
const SINCE = new Date(2026, 11, 3, 9, 5).toISOString();

describe("OutageBanner", () => {
  it("names the outage and its time, and says that the receipts are outage receipts", () => {
    renderWithAuth(<OutageBanner kind="deviceFailed" since={SINCE} onNullReceipt={vi.fn()} />);

    expect(screen.getByRole("status").textContent).toContain(
      "Sicherheitseinrichtung ausgefallen seit 09:05. Belege werden als Ausfallbelege gedruckt.",
    );
    expect(
      screen.getByText(
        "Sicherheitseinrichtung ausgefallen seit 09:05. Belege werden als Ausfallbelege gedruckt.",
      ),
    ).toBeTruthy();
  });

  it("offers 'Nullbeleg erstellen (Ausfall beenden)' for a failed device and calls back", async () => {
    const onNullReceipt = vi.fn();
    renderWithAuth(
      <OutageBanner kind="deviceFailed" since={SINCE} onNullReceipt={onNullReceipt} />,
    );
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: "Nullbeleg erstellen (Ausfall beenden)" }));
    expect(onNullReceipt).toHaveBeenCalledTimes(1);
  });

  it("an unreachable fiskaltrust names the automatic re-signing and offers no null receipt", () => {
    renderWithAuth(
      <OutageBanner kind="middlewareUnreachable" since={SINCE} onNullReceipt={vi.fn()} />,
    );

    expect(
      screen.getByText(
        "Die Belege werden automatisch nachsigniert, sobald fiskaltrust wieder erreichbar ist.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("button", { name: /Nullbeleg/ })).toBeNull();
  });
});
