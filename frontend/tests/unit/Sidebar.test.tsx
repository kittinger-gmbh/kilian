import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Sidebar } from "../../src/shell/Sidebar";
import type { CurrentUser } from "../../src/session/sessionContext";
import { renderApp } from "./shellTestUtils";

const customerViewer: CurrentUser["permissions"] = [
  "sections.start.view",
  "sections.customers.view",
  "customers.view",
];

function setViewport(phone: boolean) {
  window.matchMedia = ((query: string) => ({
    matches: phone,
    media: query,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    onchange: null,
    dispatchEvent: () => false,
  })) as unknown as typeof window.matchMedia;
}

describe("Sidebar on desktop", () => {
  it("renders an empty complementary landmark labelled Aktionen", () => {
    setViewport(false);
    render(<Sidebar />);
    const aside = screen.getByRole("complementary", { name: "Aktionen" });
    expect(aside.textContent).toBe("");
  });

  it("renders the given actions", () => {
    setViewport(false);
    render(
      <Sidebar>
        <a href="/x">Neu</a>
      </Sidebar>,
    );
    expect(screen.getByRole("link", { name: "Neu" })).toBeTruthy();
  });
});

describe("Sidebar on phone", () => {
  it("renders nothing; the links live in the burger menu", () => {
    setViewport(true);
    const { container } = render(
      <Sidebar>
        <a href="/x">Neu</a>
      </Sidebar>,
    );
    expect(container.textContent).toBe("");
  });
});

describe("Kunden section sidebar", () => {
  it("lists Kundenliste and Neuer Kunde for a user who may edit customers", () => {
    setViewport(false);
    renderApp("/kunden", {
      role: "User",
      permissions: [...customerViewer, "customers.edit"],
    });
    const aside = screen.getByRole("complementary", { name: "Aktionen" });
    expect(within(aside).getByRole("link", { name: "Kundenliste" }).getAttribute("href")).toBe(
      "/kunden",
    );
    expect(within(aside).getByRole("link", { name: "Neuer Kunde" }).getAttribute("href")).toBe(
      "/kunden/neu",
    );
  });

  it("hides Neuer Kunde without customers.edit", () => {
    setViewport(false);
    renderApp("/kunden", { role: "User", permissions: customerViewer });
    const aside = screen.getByRole("complementary", { name: "Aktionen" });
    expect(within(aside).getByRole("link", { name: "Kundenliste" })).toBeTruthy();
    expect(within(aside).queryByRole("link", { name: "Neuer Kunde" })).toBeNull();
  });
});
