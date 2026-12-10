/**
 * Router state of a link to the register selection (`/kassa`) that must show the selection instead of reopening the
 * last register ("Kasse wechseln").
 */
export const CHOOSE_REGISTER_STATE = { chooseRegister: true } as const;

/** True when the location state asks for the selection. */
export function wantsRegisterSelection(state: unknown): boolean {
  return (state as { chooseRegister?: boolean } | null)?.chooseRegister === true;
}
