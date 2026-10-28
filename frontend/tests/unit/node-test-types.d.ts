// Minimal typings for the few Node APIs used by unit tests. @types/node is not a dependency of
// this project, so only the declarations needed here are provided.
declare module "node:fs" {
  export function statSync(path: string): { size: number };
  export function readFileSync(path: string, encoding: "utf8"): string;
}

declare module "node:path" {
  export function resolve(...paths: string[]): string;
}

interface ImportMeta {
  readonly dirname: string;
}
