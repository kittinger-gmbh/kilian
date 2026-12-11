/// <reference types="node" />
import { execFile } from "node:child_process";
import { promisify } from "node:util";

import { expect, type APIRequestContext, type Page } from "@playwright/test";
import { adminHeaders } from "../support/accounts";

const execFileAsync = promisify(execFile);

/**
 * Set-up helpers of the customer E2E specs (feature 015, T008). Customers and discount levels are created through the API as
 * Admin; the UI checks run in the viewports of the point of sale (`posViewports`, re-used, not a new list). Names carry a tag so
 * that parallel and repeated runs never clash (one database for the whole run).
 */
export { posViewports } from "../posHelpers";

/** A customer as the API returns it (only the fields the specs read). */
export interface SeededCustomer {
  id: string;
  number: number;
  status: "active" | "deactivated" | "anonymised";
  displayName: string;
  cardNumber: string | null;
}

export interface CustomerSeedInput {
  firstName?: string;
  lastName?: string;
  /** Pre-printed card number; omitted means the shop generates one. */
  cardNumber?: string | null;
  discountLevelId?: string | null;
  street?: string | null;
  houseNumber?: string | null;
  plz?: string | null;
  place?: string | null;
  email?: string | null;
  phone?: string | null;
}

/** A customer with a tag in the name so that a spec finds its own rows (`tag` is unique per spec and run). */
export async function seedCustomer(
  request: APIRequestContext,
  tag: string,
  input: CustomerSeedInput = {},
): Promise<SeededCustomer> {
  const headers = await adminHeaders(request);
  const response = await request.post("/api/customers", {
    headers,
    data: {
      firstName: input.firstName ?? `Anna ${tag}`,
      lastName: input.lastName ?? "Muster",
      street: input.street ?? "Hauptstraße",
      houseNumber: input.houseNumber ?? "5",
      plz: input.plz ?? "6020",
      place: input.place ?? "Innsbruck",
      email: input.email ?? null,
      phone: input.phone ?? null,
      discountLevelId: input.discountLevelId ?? null,
      ...(input.cardNumber !== undefined ? { cardNumber: input.cardNumber } : {}),
    },
  });
  expect(response.status(), "POST /api/customers").toBe(201);
  return (await response.json()) as SeededCustomer;
}

/** A discount level with a tag in its name (names are unique, case-insensitively). */
export async function seedDiscountLevel(
  request: APIRequestContext,
  tag: string,
  percent: number,
): Promise<{ id: string; name: string; percent: number }> {
  const headers = await adminHeaders(request);
  const name = `E2E Stufe ${tag} ${percent}`;
  const response = await request.post("/api/discount-levels", { headers, data: { name, percent } });
  expect(response.status(), "POST /api/discount-levels").toBe(201);
  return (await response.json()) as { id: string; name: string; percent: number };
}

/** The current ETag of a resource (every customer and level change needs `If-Match`, see contracts/openapi.yaml). */
async function etagOf(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
): Promise<string> {
  const response = await request.get(path, { headers });
  expect(response.status(), `GET ${path}`).toBe(200);
  const etag = response.headers()["etag"];
  if (!etag) throw new Error(`GET ${path} sent no ETag`);
  return etag;
}

/** Marks the level as the default (`true`) or clears the mark (`false`). At most one default exists (FR-018). */
export async function setDefaultDiscountLevel(
  request: APIRequestContext,
  levelId: string,
  isDefault: boolean,
): Promise<void> {
  const headers = await adminHeaders(request);
  const path = `/api/discount-levels/${levelId}`;
  const ifMatch = await etagOf(request, headers, path);
  const response = await request.put(`${path}/default`, {
    headers: { ...headers, "If-Match": ifMatch },
    data: { isDefault },
  });
  expect(response.status(), `PUT ${path}/default`).toBe(200);
}

/**
 * Deactivates or reactivates a customer (FR-042). The body property is `active`; the contract does not define the
 * `ActiveInput` schema yet, so this follows the endpoint's intent and must be aligned with it in the contract phase.
 */
export async function setCustomerActive(
  request: APIRequestContext,
  customerId: string,
  active: boolean,
): Promise<void> {
  const headers = await adminHeaders(request);
  const path = `/api/customers/${customerId}`;
  const ifMatch = await etagOf(request, headers, path);
  const response = await request.put(`${path}/active`, {
    headers: { ...headers, "If-Match": ifMatch },
    data: { active },
  });
  expect(response.status(), `PUT ${path}/active`).toBe(200);
}

/** Anonymises a customer with sales (FR-044, irreversible). The customer keeps its number and its sales. */
export async function anonymiseCustomer(
  request: APIRequestContext,
  customerId: string,
): Promise<void> {
  const headers = await adminHeaders(request);
  const path = `/api/customers/${customerId}`;
  const ifMatch = await etagOf(request, headers, path);
  const response = await request.post(`${path}/anonymise`, {
    headers: { ...headers, "If-Match": ifMatch },
  });
  expect(response.status(), `POST ${path}/anonymise`).toBe(200);
}

/**
 * Moves the browser clock to a fixed instant (Playwright fake clock, used like `us1-signin.spec.ts`). Pass the instant in
 * ISO 8601 with offset; the due date of the retention sweep is evaluated on the Vienna calendar day.
 */
export async function fakeClock(page: Page, iso: string): Promise<void> {
  await page.clock.install({ time: new Date(iso) });
}

/** Environment variable of the job that replaces its clock (`Maintenance:Now`, honoured outside Production, MaintenanceJob.cs). */
export const FAKE_NOW_VARIABLE = "Maintenance__Now";

/**
 * Arguments of the container CLI for the retention job (`--job maintenance`, research R1) at the fake instant `iso`: a throw-away
 * container on `kilian-net` from the E2E image (`kilian:ci`, see CLAUDE.md), with the E2E environment (the generic host reads DOTNET_ENVIRONMENT,
 * not ASPNETCORE_ENVIRONMENT; the clock is only honoured outside Production) and the fake instant. The connection string is passed by name only: `runMaintenanceJob` sets it in the
 * environment of the CLI, so it never appears in the argument list.
 */
export function maintenanceJobArgs(iso: string, image = "kilian:ci"): string[] {
  return [
    "run",
    "--rm",
    "--network",
    "kilian-net",
    "-e",
    "DOTNET_ENVIRONMENT=E2E",
    "-e",
    `${FAKE_NOW_VARIABLE}=${iso}`,
    "-e",
    "ConnectionStrings__Kilian",
    image,
    "--job",
    "maintenance",
  ];
}

/**
 * Runs the retention job once at the fake instant (T106, quickstart journey 7) and returns its output. The container CLI is
 * `docker` on CI (the runner's) and `E2E_CONTAINER_CLI` where another one is needed (a local run uses podman-remote). The job
 * exits 0 with `Maintenance job finished 0` when no customer failed.
 */
export async function runMaintenanceJob(iso: string): Promise<string> {
  const connection = process.env.E2E_SQL_CONNECTION;
  if (!connection)
    throw new Error("E2E_SQL_CONNECTION is not set (the job needs the database of the E2E stack)");
  const cli = process.env.E2E_CONTAINER_CLI ?? "docker";
  const { stdout, stderr } = await execFileAsync(cli, maintenanceJobArgs(iso), {
    env: { ...process.env, ConnectionStrings__Kilian: connection },
    maxBuffer: 16 * 1024 * 1024,
  });
  const output = `${stdout}${stderr}`;
  expect(output, "the job finished without failures").toContain("Maintenance job finished 0");
  return output;
}
