import { describe, expect, it } from "vitest";
import { de } from "./de";

describe("de", () => {
  it("keeps every German text key and value", () => {
    expect(de).toMatchSnapshot();
  });
});
