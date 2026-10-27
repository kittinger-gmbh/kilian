import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it } from "vitest";
import { ErrorFallback, type ErrorFallbackVariant } from "../../src/pages/ErrorFallback";
import { NotFound } from "../../src/pages/NotFound";
import { renderApp, setViewport } from "./shellTestUtils";

describe("accessibility", () => {
  beforeEach(() => {
    document.body.innerHTML = "";
  });

  it.each([
    ["desktop", false],
    ["phone", true],
  ])("shell has no violations on %s", async (_name, phone) => {
    setViewport(phone);
    renderApp("/start");
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("phone shell has no violations with the burger menu open", async () => {
    setViewport(true);
    renderApp("/start");
    await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("NotFound page has no violations", async () => {
    const { container } = render(
      <MemoryRouter>
        <main>
          <NotFound />
        </main>
      </MemoryRouter>,
    );
    expect((await axe(container)).violations).toEqual([]);
  });

  it.each<ErrorFallbackVariant>(["network", "unexpected", "signInFailed"])(
    "ErrorFallback %s has no violations",
    async (variant) => {
      const { container } = render(
        <main>
          <ErrorFallback variant={variant} traceId="abc" onAction={() => {}} />
        </main>,
      );
      expect((await axe(container)).violations).toEqual([]);
    },
  );
});
