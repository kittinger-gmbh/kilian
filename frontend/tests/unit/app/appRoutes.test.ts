import { describe, expect, it } from "vitest";
import { appRoutes } from "../../../src/app/appRoutes";
import { routes } from "../../../src/routes";
import { sections } from "../../../src/shell/sections";

function routePaths(): string[] {
  const paths: string[] = [];
  const walk = (list: typeof routes) =>
    list.forEach((r) => {
      if (r.path) paths.push(r.path);
      if (r.children) walk(r.children);
    });
  walk(routes);
  return paths;
}

describe("appRoutes registry", () => {
  it("has unique paths", () => {
    const paths = appRoutes.map((r) => r.path);
    expect(new Set(paths).size).toBe(paths.length);
  });

  it("resolves every sidebar link to a route with the same permission", () => {
    for (const section of sections) {
      for (const link of section.links ?? []) {
        const route = appRoutes.find((r) => r.path === link.path);
        expect(route, link.path).toBeDefined();
        expect(route!.permission, link.path).toBe(link.requiredPermission);
        expect(route!.nav?.section, link.path).toBe(section.path);
      }
    }
  });

  it("gives every section a route, and every admin tile a nav entry of the admin section", () => {
    for (const section of sections) {
      expect(
        appRoutes.some((r) => r.path === section.path),
        section.path,
      ).toBe(true);
    }
    for (const route of appRoutes.filter((r) => r.tile)) {
      expect(route.nav?.section, route.path).toBe("/admin");
    }
  });

  it("generates one router entry per registry route", () => {
    const paths = routePaths();
    for (const route of appRoutes) expect(paths, route.path).toContain(route.path);
  });
});
