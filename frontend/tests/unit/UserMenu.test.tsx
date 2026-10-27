import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { UserMenu } from "../../src/shell/UserMenu";

describe("UserMenu", () => {
  it("shows who is signed in and offers sign-out", async () => {
    const onSignOut = vi.fn();
    render(<UserMenu displayName="Erika Muster" onSignOut={onSignOut} />);

    expect(screen.getByText("Angemeldet als Erika Muster")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Benutzermenü" })).toBeNull();

    await userEvent.click(screen.getByRole("button", { name: "Abmelden" }));
    expect(onSignOut).toHaveBeenCalledOnce();
  });

  it("has no accessibility violations", async () => {
    const { container } = render(<UserMenu displayName="Erika Muster" onSignOut={() => {}} />);
    const results = await axe(container);
    expect(results.violations).toEqual([]);
  });
});
