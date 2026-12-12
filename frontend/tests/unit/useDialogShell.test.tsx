import { act, fireEvent, render, renderHook, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeAll, describe, expect, it, vi } from "vitest";
import { NotFoundError } from "../../src/api/client";
import { useDialogShell, useEditLoader } from "../../src/components/useDialogShell";

beforeAll(() => {
  HTMLDialogElement.prototype.showModal = function showModal() {
    this.setAttribute("open", "");
  };
  HTMLDialogElement.prototype.close = function close() {
    this.removeAttribute("open");
  };
});

afterEach(() => vi.restoreAllMocks());

function Harness({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);
  return (
    <>
      <button>opener</button>
      <dialog {...dialogProps} data-testid="dialog">
        {open && (
          <>
            <h2 id={titleId}>Title</h2>
            <input aria-label="first" />
            <button>last</button>
          </>
        )}
      </dialog>
    </>
  );
}

describe("useDialogShell", () => {
  it("opens modally, focuses the first input and labels the dialog by the title", () => {
    const { rerender } = render(<Harness open={false} onClose={vi.fn()} />);
    rerender(<Harness open onClose={vi.fn()} />);
    const dialog = screen.getByTestId("dialog");
    expect(dialog.hasAttribute("open")).toBe(true);
    expect(screen.getByLabelText("first")).toBe(document.activeElement);
    expect(dialog.getAttribute("aria-labelledby")).toBe(screen.getByText("Title").id);
  });

  it("returns focus to the opener on close", () => {
    const { rerender } = render(<Harness open={false} onClose={vi.fn()} />);
    const opener = screen.getByText("opener");
    opener.focus();
    rerender(<Harness open onClose={vi.fn()} />);
    rerender(<Harness open={false} onClose={vi.fn()} />);
    expect(screen.getByTestId("dialog").hasAttribute("open")).toBe(false);
    expect(document.activeElement).toBe(opener);
  });

  it("traps Tab and Shift+Tab inside the dialog", () => {
    render(<Harness open onClose={vi.fn()} />);
    const dialog = screen.getByTestId("dialog");
    const first = screen.getByLabelText("first");
    const last = screen.getByText("last");
    last.focus();
    fireEvent.keyDown(dialog, { key: "Tab" });
    expect(document.activeElement).toBe(first);
    fireEvent.keyDown(dialog, { key: "Tab", shiftKey: true });
    expect(document.activeElement).toBe(last);
  });

  it("calls onClose on cancel (Esc) without closing itself, and on native close while open", () => {
    const onClose = vi.fn();
    render(<Harness open onClose={onClose} />);
    const dialog = screen.getByTestId("dialog");
    const cancel = new Event("cancel", { cancelable: true });
    dialog.dispatchEvent(cancel);
    expect(cancel.defaultPrevented).toBe(true);
    expect(onClose).toHaveBeenCalledTimes(1);
    dialog.dispatchEvent(new Event("close"));
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("ignores the native close event while not open", () => {
    const onClose = vi.fn();
    render(<Harness open={false} onClose={onClose} />);
    screen.getByTestId("dialog").dispatchEvent(new Event("close"));
    expect(onClose).not.toHaveBeenCalled();
  });
});

type Result = { kind: "saved" } | { kind: "conflict" } | { kind: "gone" };

function loaderSetup(load: (id: string) => Promise<string>) {
  const onGone = vi.fn();
  const onClose = vi.fn();
  const hook = renderHook(() => useEditLoader({ id: "1", load, onGone, onClose }));
  return { ...hook, onGone, onClose };
}

describe("useEditLoader", () => {
  it("loads the entity at version 0 without conflict", async () => {
    const { result } = loaderSetup(() => Promise.resolve("a"));
    await waitFor(() =>
      expect(result.current.loaded).toEqual({ data: "a", version: 0, conflict: false }),
    );
  });

  it("calls onGone then onClose when the entity is gone on load", async () => {
    const { onGone, onClose } = loaderSetup(() => Promise.reject(new NotFoundError()));
    await waitFor(() => expect(onClose).toHaveBeenCalled());
    expect(onGone).toHaveBeenCalledTimes(1);
  });

  it("flags other load errors", async () => {
    const { result, onClose } = loaderSetup(() => Promise.reject(new Error("x")));
    await waitFor(() => expect(result.current.loadFailed).toBe(true));
    expect(onClose).not.toHaveBeenCalled();
  });

  it("afterSubmit passes saved through, closes on gone and re-reads on conflict", async () => {
    const load = vi.fn<(id: string) => Promise<string>>().mockResolvedValue("a");
    const { result, onClose } = loaderSetup(load);
    await waitFor(() => expect(result.current.loaded).not.toBeNull());
    const current = result.current.loaded!;

    let out: unknown;
    await act(async () => {
      out = await result.current.afterSubmit<Result>({ kind: "saved" }, current);
    });
    expect(out).toEqual({ kind: "saved" });

    await act(async () => {
      out = await result.current.afterSubmit<Result>({ kind: "gone" }, current);
    });
    expect(out).toEqual({ kind: "gone" });
    expect(onClose).toHaveBeenCalledTimes(1);

    load.mockResolvedValueOnce("b");
    await act(async () => {
      out = await result.current.afterSubmit<Result>({ kind: "conflict" }, current);
    });
    expect(out).toEqual({ kind: "conflict" });
    expect(result.current.loaded).toEqual({ data: "b", version: 1, conflict: true });
  });

  it("afterSubmit conflict: re-read 404 closes, other error reports failed", async () => {
    const load = vi.fn<(id: string) => Promise<string>>().mockResolvedValue("a");
    const { result, onClose } = loaderSetup(load);
    await waitFor(() => expect(result.current.loaded).not.toBeNull());
    const current = result.current.loaded!;

    let out: unknown;
    load.mockRejectedValueOnce(new NotFoundError());
    await act(async () => {
      out = await result.current.afterSubmit<Result>({ kind: "conflict" }, current);
    });
    expect(out).toEqual({ kind: "gone" });
    expect(onClose).toHaveBeenCalledTimes(1);

    load.mockRejectedValueOnce(new Error("x"));
    await act(async () => {
      out = await result.current.afterSubmit<Result>({ kind: "conflict" }, current);
    });
    expect(out).toEqual({ kind: "failed" });
  });
});
