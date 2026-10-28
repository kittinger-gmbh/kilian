import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ReleaseVersionContext } from "../../src/config/releaseVersion";
import { ErrorFallback, type ErrorFallbackVariant } from "../../src/pages/ErrorFallback";

describe("ErrorFallback version", () => {
  it.each<ErrorFallbackVariant>(["network", "unexpected", "signInFailed"])(
    "%s shows the version outside the alert",
    (variant) => {
      render(
        <ReleaseVersionContext value="1.2.3">
          <ErrorFallback variant={variant} traceId="abc" onAction={() => {}} />
        </ReleaseVersionContext>,
      );
      const version = screen.getByText("Version 1.2.3");
      expect(within(screen.getByRole("alert")).queryByText("Version 1.2.3")).toBeNull();
      expect(version.closest("[role=alert]")).toBeNull();
    },
  );

  it("falls back to the build-time version without a provider", () => {
    render(<ErrorFallback variant="unexpected" traceId="abc" />);
    expect(screen.getByText("Version dev")).toBeTruthy();
  });
});
