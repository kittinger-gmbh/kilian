import { act, renderHook } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { useFormState, type FormResult } from "../../../src/components/useFormState";

interface Values {
  name: string;
  count: number;
}

function setup(submit: (input: string) => Promise<FormResult>, onSubmitStart?: () => void) {
  return renderHook(() =>
    useFormState<Values, string, "name", string>({
      initial: { name: "", count: 0 },
      validate: (v) =>
        v.name === "" ? { errors: { name: "required" } } : { errors: {}, input: v.name },
      mapServerErrors: () => null,
      submit,
      onSaved: () => {},
      focusFirstInvalid: () => {},
      onSubmitStart,
    }),
  );
}

const submitEvent = { preventDefault: () => {} } as never;

describe("useFormState", () => {
  it("sets a value directly or from the current value", () => {
    const { result } = setup(() => Promise.resolve({ kind: "saved" }));
    act(() => result.current.setValue("count", 2));
    act(() => result.current.setValue("count", (current) => current + 3));
    expect(result.current.values).toEqual({ name: "", count: 5 });
  });

  it("calls onSubmitStart on every accepted submit, also when validation fails", async () => {
    const start = vi.fn();
    const { result } = setup(() => Promise.resolve({ kind: "saved" }), start);
    await act(() => result.current.handleSubmit(submitEvent));
    expect(start).toHaveBeenCalledTimes(1);
    expect(result.current.errors).toEqual({ name: "required" });
    act(() => result.current.setValue("name", "x"));
    await act(() => result.current.handleSubmit(submitEvent));
    expect(start).toHaveBeenCalledTimes(2);
  });
});
