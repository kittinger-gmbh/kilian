import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { RouterProvider, createMemoryRouter, useLocation } from "react-router";
import { describe, expect, it } from "vitest";
import { axe } from "vitest-axe";
import { BackLink } from "../../../src/components/BackLink";

function Where() {
  const location = useLocation();
  return <p data-testid="where">{location.pathname}</p>;
}

function renderAt(entries: string[], index?: number) {
  const router = createMemoryRouter(
    [
      {
        path: "/admin/steuersaetze/:id",
        element: (
          <>
            <BackLink fallback="/admin/steuersaetze" />
            <Where />
          </>
        ),
      },
      { path: "/admin/steuersaetze", element: <Where /> },
      { path: "/start", element: <Where /> },
    ],
    { initialEntries: entries, initialIndex: index },
  );
  const view = render(<RouterProvider router={router} />);
  return { router, ...view };
}

describe("BackLink", () => {
  it("shows the text Zurück with an aria-hidden arrow icon", async () => {
    const { container } = renderAt(["/admin/steuersaetze/1"]);
    const control = screen.getByRole("link", { name: "Zurück" });
    expect(control).toBeTruthy();
    const icon = control.querySelector("svg");
    expect(icon).not.toBeNull();
    expect(icon?.getAttribute("aria-hidden")).toBe("true");
    expect((await axe(container)).violations).toEqual([]);
  });

  it("is at least 44 px high", () => {
    // jsdom has no layout: the minimum height is declared in the CSS module.
    const css = readFileSync(
      resolve(import.meta.dirname, "../../../src/components/BackLink.module.css"),
      "utf8",
    );
    expect(css).toMatch(/min-height:\s*2\.75rem/);
  });

  it("navigates back when the page was reached inside the app", async () => {
    const { router } = renderAt(["/start", "/admin/steuersaetze/1"], 1);
    // MemoryRouter gives the second entry a real key, not "default".
    expect(router.state.location.key).not.toBe("default");
    await userEvent.click(screen.getByRole("link", { name: "Zurück" }));
    expect(screen.getByTestId("where").textContent).toBe("/start");
  });

  it("goes to the fallback when the page was opened directly", async () => {
    const { router } = renderAt(["/admin/steuersaetze/1"]);
    expect(router.state.location.key).toBe("default");
    await userEvent.click(screen.getByRole("link", { name: "Zurück" }));
    expect(screen.getByTestId("where").textContent).toBe("/admin/steuersaetze");
  });
});
