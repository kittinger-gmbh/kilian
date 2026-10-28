let current: string | undefined;

/** Remembers the release version from app-config.json so any component can show it. */
export function setReleaseVersion(version: string): void {
  current = version;
}

/** The full release version (the git SHA in deployed builds, `dev` locally), once the config is loaded. */
export function getReleaseVersion(): string | undefined {
  return current;
}

const FULL_SHA = /^[0-9a-f]{40}$/i;

/** Git's usual short form: the first 7 characters of a full SHA; other values (e.g. `dev`) stay as they are. */
export function shortVersion(version: string): string {
  return FULL_SHA.test(version) ? version.slice(0, 7) : version;
}
