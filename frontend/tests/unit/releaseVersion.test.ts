import { describe, expect, it } from "vitest";
import { shortVersion } from "../../src/config/releaseVersion";

describe("shortVersion", () => {
  it("shortens a full git SHA to 7 characters", () => {
    expect(shortVersion("51fbb9e0123456789abcdef0123456789abcdef0")).toBe("51fbb9e");
  });

  it("leaves non-SHA versions such as dev unchanged", () => {
    expect(shortVersion("dev")).toBe("dev");
  });
});
