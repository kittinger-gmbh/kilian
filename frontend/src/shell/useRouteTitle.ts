import { useMatches } from "react-router";

/** The deepest matched route's `handle.title` (the current section name), if any. */
export function useRouteTitle(): string | undefined {
  const matches = useMatches();
  return [...matches]
    .reverse()
    .map((match) => (match.handle as { title?: string } | undefined)?.title)
    .find((value) => value !== undefined);
}
