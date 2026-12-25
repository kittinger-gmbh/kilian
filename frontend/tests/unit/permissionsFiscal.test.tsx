import { describe, expect, it } from "vitest";
import { hasPermission, type Permission } from "../../src/session/hasPermission";
import type { CurrentUser } from "../../src/session/sessionContext";
import { allPermissions } from "./shellTestUtils";

// Feature 012 (T005): fiscalization and the company profile are Admin only. Written before the permissions exist in the API schema and in
// the Admin permission list of shellTestUtils: these tests fail until both are added.

const base = { id: "00000000-0000-0000-0000-000000000001", displayName: "Erika Muster" };
const admin: CurrentUser = { ...base, role: "Admin", permissions: allPermissions };
const cashier: CurrentUser = {
  ...base,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.pos.view",
    "pos.sell",
    "registers.view",
    "printers.view",
    "printers.queue.clear",
  ] as CurrentUser["permissions"],
};
const noRole: CurrentUser = { ...base, role: null, permissions: [] };

describe("fiscalization and company profile permissions", () => {
  it("gives the Admin fiscal.manage and companyProfile.manage", () => {
    expect(allPermissions).toContain("fiscal.manage");
    expect(allPermissions).toContain("companyProfile.manage");
    expect(hasPermission(admin, "fiscal.manage" as Permission)).toBe(true);
    expect(hasPermission(admin, "companyProfile.manage" as Permission)).toBe(true);
  });

  it("denies fiscal.manage and companyProfile.manage to a User and to no role", () => {
    expect(hasPermission(cashier, "fiscal.manage" as Permission)).toBe(false);
    expect(hasPermission(cashier, "companyProfile.manage" as Permission)).toBe(false);
    expect(hasPermission(noRole, "fiscal.manage" as Permission)).toBe(false);
    expect(hasPermission(noRole, "companyProfile.manage" as Permission)).toBe(false);
  });

  it("leaves point of sale and printer permissions of a cashier unchanged", () => {
    expect(hasPermission(cashier, "pos.sell")).toBe(true);
    expect(hasPermission(cashier, "registers.view")).toBe(true);
    expect(hasPermission(cashier, "printers.view")).toBe(true);
    expect(hasPermission(cashier, "printers.queue.clear")).toBe(true);
    expect(hasPermission(cashier, "printers.manage")).toBe(false);
  });

  it("denies a fiscal permission that is not known", () => {
    expect(hasPermission(admin, "fiscal.refund" as Permission)).toBe(false);
    expect(hasPermission(cashier, "fiscal.refund" as Permission)).toBe(false);
  });
});
