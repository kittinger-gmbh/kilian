import type { StatusMessage } from "../../components/StatusBar";

/**
 * A message handed over from another article page (after a save, a delete or a gone article) in the
 * router state; the page shows it once.
 */
export function handedOver(state: unknown): StatusMessage | null {
  return (state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null;
}
