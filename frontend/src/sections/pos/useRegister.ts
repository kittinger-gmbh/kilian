import { useEffect, useState } from "react";
import { writeLastRegister } from "./lastRegister";
import type { Register } from "./types";
import { usePosApi } from "./usePosApi";

export type RegisterState =
  { status: "loading" } | { status: "failed" } | { status: "ready"; register: Register };

/** Loads the register of the sales screen and remembers it as the last used register. */
export function useRegister(registerId: string) {
  const api = usePosApi();
  const [registerState, setRegisterState] = useState<RegisterState>({ status: "loading" });

  useEffect(() => {
    let cancelled = false;
    api
      .getRegister(registerId)
      .then((register) => {
        if (!cancelled) {
          setRegisterState({ status: "ready", register });
          writeLastRegister(register.id);
        }
      })
      .catch(() => {
        if (!cancelled) {
          setRegisterState({ status: "failed" });
        }
      });
    return () => {
      cancelled = true;
    };
  }, [api, registerId]);

  return [registerState, setRegisterState] as const;
}
