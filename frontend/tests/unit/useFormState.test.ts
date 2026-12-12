import { act, renderHook, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { useFormState, type FormResult } from "../../src/components/useFormState";

interface Values {
  name: string;
}
type Key = "name";
type Submit = (input: string) => Promise<FormResult>;

function setup(overrides: { submit?: Submit; initialConflict?: boolean; initial?: Values } = {}) {
  const submit = overrides.submit ?? vi.fn<Submit>(() => Promise.resolve({ kind: "saved" }));
  const onSaved = vi.fn();
  const focusFirstInvalid = vi.fn();
  const hook = renderHook(
    (props: { version: number; initial: Values }) =>
      useFormState<Values, string, Key, string>({
        initial: props.initial,
        version: props.version,
        initialConflict: overrides.initialConflict,
        validate: (values) =>
          values.name.trim() === ""
            ? { errors: { name: "required" } }
            : { errors: {}, input: values.name },
        mapServerErrors: (errors) => (errors.name ? { name: "duplicate" } : null),
        submit,
        onSaved,
        focusFirstInvalid,
      }),
    { initialProps: { version: 0, initial: overrides.initial ?? { name: "" } } },
  );
  return { ...hook, submit, onSaved, focusFirstInvalid };
}

const event = () => ({ preventDefault: vi.fn() }) as never;

describe("useFormState", () => {
  it("validates on submit only, sets errors and focuses the first invalid field", async () => {
    const { result, submit, focusFirstInvalid } = setup();
    act(() => result.current.setValue("name", "  "));
    expect(result.current.errors).toEqual({});
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.errors).toEqual({ name: "required" });
    expect(submit).not.toHaveBeenCalled();
    await waitFor(() => expect(focusFirstInvalid).toHaveBeenCalledWith({ name: "required" }));
  });

  it("submits the validated input, is busy meanwhile and calls onSaved", async () => {
    let resolve: (r: FormResult) => void = () => undefined;
    const submit = vi.fn<Submit>(() => new Promise<FormResult>((r) => (resolve = r)));
    const { result, onSaved } = setup({ submit });
    act(() => result.current.setValue("name", "Acme"));
    let pending: Promise<void> = Promise.resolve();
    act(() => {
      pending = result.current.handleSubmit(event());
    });
    expect(result.current.saving).toBe(true);
    // A second submit while busy is ignored.
    await act(() => result.current.handleSubmit(event()));
    expect(submit).toHaveBeenCalledTimes(1);
    await act(async () => {
      resolve({ kind: "saved" });
      await pending;
    });
    expect(submit).toHaveBeenCalledWith("Acme");
    expect(onSaved).toHaveBeenCalledTimes(1);
    expect(result.current.saving).toBe(false);
  });

  it("maps server errors to fields; unmappable ones show the failed flag", async () => {
    const submit = vi
      .fn<Submit>()
      .mockResolvedValueOnce({ kind: "invalid", errors: { name: ["duplicate"] } })
      .mockResolvedValueOnce({ kind: "invalid", errors: { other: ["x"] } });
    const { result, focusFirstInvalid, onSaved } = setup({ submit });
    act(() => result.current.setValue("name", "Acme"));
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.errors).toEqual({ name: "duplicate" });
    expect(result.current.failed).toBe(false);
    await waitFor(() => expect(focusFirstInvalid).toHaveBeenCalledWith({ name: "duplicate" }));
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.failed).toBe(true);
    expect(onSaved).not.toHaveBeenCalled();
  });

  it("treats a rejected submit and a failed result as failed", async () => {
    const submit = vi
      .fn<Submit>()
      .mockRejectedValueOnce(new Error("network"))
      .mockResolvedValueOnce({ kind: "failed" });
    const { result } = setup({ submit });
    act(() => result.current.setValue("name", "Acme"));
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.failed).toBe(true);
    expect(result.current.saving).toBe(false);
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.failed).toBe(true);
  });

  it("leaves state alone after conflict or gone (the parent remounts or closes)", async () => {
    const submit = vi
      .fn<Submit>()
      .mockResolvedValueOnce({ kind: "conflict" })
      .mockResolvedValueOnce({ kind: "gone" });
    const { result, onSaved } = setup({ submit });
    act(() => result.current.setValue("name", "Acme"));
    await act(() => result.current.handleSubmit(event()));
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.failed).toBe(false);
    expect(result.current.errors).toEqual({});
    expect(result.current.saving).toBe(false);
    expect(onSaved).not.toHaveBeenCalled();
  });

  it("clears the conflict notice when submitting again", async () => {
    const { result } = setup({ initialConflict: true });
    expect(result.current.conflict).toBe(true);
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.conflict).toBe(false);
  });

  it("resets values, errors and flags when the version changes", async () => {
    const { result, rerender } = setup();
    await act(() => result.current.handleSubmit(event()));
    expect(result.current.errors).toEqual({ name: "required" });
    act(() => result.current.setValue("name", "typed"));
    rerender({ version: 1, initial: { name: "fresh" } });
    expect(result.current.values).toEqual({ name: "fresh" });
    expect(result.current.errors).toEqual({});
    expect(result.current.failed).toBe(false);
  });

  it("does not report a result after unmount", async () => {
    let resolve: (r: FormResult) => void = () => undefined;
    const submit = vi.fn<Submit>(() => new Promise<FormResult>((r) => (resolve = r)));
    const { result, unmount, onSaved } = setup({ submit });
    act(() => result.current.setValue("name", "Acme"));
    let pending: Promise<void> = Promise.resolve();
    act(() => {
      pending = result.current.handleSubmit(event());
    });
    unmount();
    resolve({ kind: "saved" });
    await pending;
    expect(onSaved).not.toHaveBeenCalled();
  });
});
