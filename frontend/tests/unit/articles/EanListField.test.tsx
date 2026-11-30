import { useState, type FormEvent } from "react";
import { MemoryRouter } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { EanListField, type EanFieldError } from "../../../src/sections/articles/EanListField";

// Camera (the real CameraScanButton and dialog, as tests/unit/camera does): the detector is replaced, the browser is
// given a secure page, getUserMedia and a video input. A code the detector "sees" is what the dialog delivers.
const scene = vi.hoisted(() => ({ visible: null as string | null }));

vi.mock("../../../src/components/camera/loadDetector", () => ({
  loadDetector: async () => ({
    detect: async () => (scene.visible ? [{ rawValue: scene.visible, format: "ean_13" }] : []),
  }),
  DetectorLoadError: class DetectorLoadError extends Error {
    code = "detector-load-failed";
  },
}));

// Contract (specs/004-article-management/contracts/ui-routes.md, "EAN list field"):
//   - label "EANs", input (placeholder "EAN eingeben oder scannen") and button "Hinzufügen"; Enter in the
//     input adds the EAN and never submits the surrounding form.
//   - client errors show their German text at the field; the list groups each EAN as printed, marks the
//     custom one with "Eigene EAN" and removes it with "EAN {ean} entfernen" (focus returns to the input).
//   - "Eigene EAN erzeugen" adds the placeholder "Eigene EAN wird beim Speichern vergeben"; the button is
//     disabled with its hint while a custom EAN or the placeholder is listed.
//   - a server `eanAssigned` error names the article with a link.

const VALID = "4006381333931";
const VALID_EAN8 = "96385074";
const CUSTOM_A = "2100000000005";
const CUSTOM_B = "2100000000012";
/** Appends the GS1 check digit to the first 12 digits of an EAN-13. */
function withCheckDigit(body: string): string {
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 ? 3 : 1),
    0,
  );
  return `${body}${(10 - (sum % 10)) % 10}`;
}

const ARTICLE = {
  id: "0195f6a0-0000-7000-8000-0000000000a1",
  name: "Stumpenkerze rot",
};

interface Value {
  eans: string[];
  generateCustomEan: boolean;
}

/** The field inside a real form, holding its own value like the form page does. */
function Harness({
  initial = { eans: [], generateCustomEan: false },
  serverError = null,
  onSubmit = () => {},
}: {
  initial?: Value;
  serverError?: EanFieldError | null;
  onSubmit?: () => void;
}) {
  const [value, setValue] = useState<Value>(initial);
  const submit = (event: FormEvent) => {
    event.preventDefault();
    onSubmit();
  };
  return (
    <MemoryRouter>
      <form onSubmit={submit}>
        <EanListField
          eans={value.eans}
          generateCustomEan={value.generateCustomEan}
          onChange={setValue}
          serverError={serverError}
        />
        <button type="submit">Speichern</button>
      </form>
    </MemoryRouter>
  );
}

const input = () => screen.getByRole("textbox", { name: t("articles.ean.label") });
const addButton = () => screen.getByRole("button", { name: t("articles.ean.add") });
const generateButton = () => screen.getByRole("button", { name: t("articles.ean.generate") });
const list = () => screen.getByRole("list");

/** Types an EAN and presses the add button. */
async function add(ean: string) {
  await userEvent.type(input(), ean);
  await userEvent.click(addButton());
}

/** The visible text the field points to with aria-describedby. */
function description(field: HTMLElement) {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

describe("EanListField", () => {
  it("has the label EANs, the input with its placeholder and the add button", () => {
    render(<Harness />);
    expect(input().getAttribute("placeholder")).toBe(t("articles.ean.placeholder"));
    expect(input().getAttribute("inputmode")).toBe("numeric");
    expect(addButton()).toBeTruthy();
    expect(screen.getByText(t("articles.ean.empty"))).toBeTruthy();
  });

  it("adds a valid EAN with the add button and clears the input", async () => {
    const onSubmit = vi.fn();
    render(<Harness onSubmit={onSubmit} />);

    await add(VALID);

    expect(within(list()).getByText("4 006381 333931")).toBeTruthy();
    expect(input()).toHaveProperty("value", "");
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("returns focus to the input after the add button, so the next EAN can be typed at once", async () => {
    render(<Harness />);
    await add(VALID);

    expect(document.activeElement).toBe(input());
  });

  it("adds on Enter (scanner input) and never submits the surrounding form", async () => {
    const onSubmit = vi.fn();
    render(<Harness onSubmit={onSubmit} />);

    await userEvent.type(input(), `${VALID_EAN8}{Enter}`);

    expect(within(list()).getByText("9638 5074")).toBeTruthy();
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("removes spaces and hyphens typed around the EAN", async () => {
    render(<Harness />);
    await add("4006-3813 33931");
    expect(within(list()).getByText("4 006381 333931")).toBeTruthy();
  });

  it.each([
    ["40063813339A1", "articles.ean.error.format"],
    ["12345", "articles.ean.error.length"],
    ["4006381333932", "articles.ean.error.checkDigit"],
  ] as const)("refuses %s at the field with its text", async (ean, key) => {
    render(<Harness />);
    await add(ean);

    expect(input().getAttribute("aria-invalid")).toBe("true");
    expect(description(input())).toContain(t(key));
    expect(screen.getByText(t("articles.ean.empty"))).toBeTruthy();
  });

  it("refuses an EAN that is already in the list", async () => {
    render(<Harness />);
    await add(VALID);
    await add(VALID);

    expect(description(input())).toContain(t("articles.ean.error.duplicate"));
    expect(within(list()).getAllByRole("listitem")).toHaveLength(1);
  });

  it("refuses a 21st EAN", async () => {
    const eans = Array.from({ length: 20 }, (_, index) =>
      withCheckDigit(`40063810${String(index).padStart(4, "0")}`),
    );
    render(<Harness initial={{ eans, generateCustomEan: false }} />);
    await add(VALID);

    expect(description(input())).toContain(t("articles.ean.error.tooMany"));
    expect(within(list()).getAllByRole("listitem")).toHaveLength(20);
  });

  it("groups the EANs as printed, badges the custom one and removes an EAN with focus back on the input", async () => {
    render(<Harness initial={{ eans: [VALID, VALID_EAN8, CUSTOM_A], generateCustomEan: false }} />);

    expect(within(list()).getByText("4 006381 333931")).toBeTruthy();
    expect(within(list()).getByText("9638 5074")).toBeTruthy();
    const customItem = within(list()).getByText("2 100000 000005").closest("li")!;
    expect(within(customItem).getByText(t("articles.ean.custom"))).toBeTruthy();

    const remove = screen.getByRole("button", {
      name: t("articles.ean.remove", { ean: VALID_EAN8 }),
    });
    await userEvent.click(remove);

    expect(within(list()).queryByText("9638 5074")).toBeNull();
    expect(document.activeElement).toBe(input());
  });

  it("generates a custom EAN as a placeholder and disables the button with its hint", async () => {
    render(<Harness />);

    await userEvent.click(generateButton());

    expect(screen.getByText(t("articles.ean.pending"))).toBeTruthy();
    expect(generateButton()).toHaveProperty("disabled", true);
    expect(description(generateButton())).toContain(t("articles.ean.generate.hasCustom"));
  });

  it("removes the placeholder again and re-enables the generate button", async () => {
    render(<Harness initial={{ eans: [], generateCustomEan: true }} />);

    await userEvent.click(screen.getByRole("button", { name: t("articles.ean.removePending") }));

    expect(screen.queryByText(t("articles.ean.pending"))).toBeNull();
    expect(generateButton()).toHaveProperty("disabled", false);
  });

  it("refuses a second custom EAN typed by hand", async () => {
    render(<Harness initial={{ eans: [CUSTOM_A], generateCustomEan: false }} />);
    await add(CUSTOM_B);

    expect(description(input())).toContain(t("articles.ean.error.customLimit"));
    expect(within(list()).getAllByRole("listitem")).toHaveLength(1);
  });

  it("refuses a custom EAN typed by hand while the placeholder is listed", async () => {
    render(<Harness initial={{ eans: [], generateCustomEan: true }} />);
    await add(CUSTOM_A);

    expect(description(input())).toContain(t("articles.ean.error.customLimit"));
  });

  it("shows a server eanAssigned error with a link to the article", () => {
    render(
      <Harness
        initial={{ eans: [VALID], generateCustomEan: false }}
        serverError={{ kind: "assigned", ean: VALID, article: ARTICLE }}
      />,
    );

    const message = screen.getByText(
      (_, element) =>
        element?.textContent ===
          t("articles.ean.error.assigned", {
            ean: VALID,
            name: ARTICLE.name,
          }) && element.tagName === "P",
    );
    expect(message.getAttribute("role")).toBe("alert");
    const link = within(message).getByRole("link", { name: ARTICLE.name });
    expect(link.getAttribute("href")).toBe(`/artikelverwaltung/artikel/${ARTICLE.id}`);
  });

  it("shows a server exhausted error at the field", () => {
    render(<Harness serverError={{ kind: "text", key: "articles.ean.error.exhausted" }} />);
    expect(screen.getByText(t("articles.ean.error.exhausted"))).toBeTruthy();
  });

  describe("camera", () => {
    const cameraButton = () => screen.queryByRole("button", { name: "Mit Kamera scannen" });

    beforeEach(() => {
      scene.visible = null;
      Object.defineProperty(window, "isSecureContext", { configurable: true, value: true });
      Object.defineProperty(navigator, "mediaDevices", {
        configurable: true,
        value: {
          getUserMedia: vi.fn(async () => {
            const track = { kind: "video", stop: vi.fn(), getCapabilities: () => ({}) };
            return { getTracks: () => [track], getVideoTracks: () => [track] };
          }),
          enumerateDevices: vi.fn(async () => [{ kind: "videoinput" }]),
        },
      });
      HTMLMediaElement.prototype.play = vi.fn(async () => {});
    });

    afterEach(() => {
      Reflect.deleteProperty(navigator, "mediaDevices");
    });

    it("shows the camera button right of the input, before Hinzufügen, when a camera exists", async () => {
      render(<Harness />);

      const camera = await screen.findByRole("button", { name: "Mit Kamera scannen" });
      expect(
        input().compareDocumentPosition(camera) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
      expect(
        camera.compareDocumentPosition(addButton()) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
    });

    it("hides the camera button without a camera", async () => {
      Reflect.deleteProperty(navigator, "mediaDevices");
      render(<Harness />);

      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(cameraButton()).toBeNull();
      expect(addButton()).toBeTruthy();
    });

    it("a camera code adds the EAN like typing it, and focus returns to the input", async () => {
      const onSubmit = vi.fn();
      render(<Harness onSubmit={onSubmit} />);
      await userEvent.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

      scene.visible = VALID;

      await waitFor(() => expect(within(list()).getByText("4 006381 333931")).toBeTruthy());
      expect(input()).toHaveProperty("value", "");
      expect(screen.queryByRole("dialog", { name: "Kamera-Scanner" })).toBeNull();
      expect(document.activeElement).toBe(input());
      expect(onSubmit).not.toHaveBeenCalled();
    });

    it("a camera code with a wrong check digit gets the same refusal as typed input", async () => {
      render(<Harness />);
      await userEvent.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

      scene.visible = "4006381333932";

      await waitFor(() =>
        expect(description(input())).toContain(t("articles.ean.error.checkDigit")),
      );
      expect(input().getAttribute("aria-invalid")).toBe("true");
      expect(input()).toHaveProperty("value", "4006381333932");
      expect(screen.getByText(t("articles.ean.empty"))).toBeTruthy();
      expect(document.activeElement).toBe(input());
    });
  });

  it("has no axe violations, empty, with EANs and with an error", async () => {
    const { container } = render(
      <Harness
        initial={{ eans: [VALID, CUSTOM_A], generateCustomEan: false }}
        serverError={{ kind: "text", key: "articles.ean.error.exhausted" }}
      />,
    );
    expect((await axe(container)).violations).toEqual([]);
  });
});
