import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  ArticleSearchForm,
  type SearchReferences,
} from "../../../src/sections/articles/ArticleSearchForm";
import type { ArticleSearch, SearchDrafts } from "../../../src/sections/articles/useArticleSearch";
import { t } from "../../../src/i18n/de";

// Camera (the real CameraScanButton and dialog, as tests/unit/camera does): the detector is replaced; a code the
// detector "sees" reaches the EAN field the same way as typed digits (changeDrafts), and the form is not submitted.
const VALID = "4006381333931";

const scene = vi.hoisted(() => ({ visible: null as string | null }));

vi.mock("../../../src/components/camera/loadDetector", () => ({
  loadDetector: async () => ({
    detect: async () => (scene.visible ? [{ rawValue: scene.visible, format: "ean_13" }] : []),
  }),
  DetectorLoadError: class DetectorLoadError extends Error {
    code = "detector-load-failed";
  },
}));

const EMPTY_DRAFTS: SearchDrafts = {
  name: "",
  manufacturerNumber: "",
  vendorId: "",
  categoryId: "",
  buyingPriceFrom: "",
  buyingPriceTo: "",
  sellingPriceFrom: "",
  sellingPriceTo: "",
  ean: "",
  status: "all",
  stock: "all",
  stockLocationId: "",
};

const cameraButton = () => screen.queryByRole("button", { name: "Mit Kamera scannen" });
const eanInput = () => screen.getByRole("textbox", { name: t("articles.search.ean") });

function renderForm() {
  const search = {
    drafts: EMPTY_DRAFTS,
    errors: {},
    changeDrafts: vi.fn(),
    submit: vi.fn(() => ({})),
    reset: vi.fn(),
  };
  const references = {
    lists: { vendors: [], categories: [] },
    locations: [],
  } as unknown as SearchReferences;
  render(
    <ArticleSearchForm
      search={search as unknown as ArticleSearch}
      references={references}
      idPrefix="test"
    />,
  );
  return search;
}

describe("ArticleSearchForm field order (regular layout)", () => {
  it("puts the EAN below the name and the vendor article number below the vendor, then the price ranges", () => {
    const { container } = render(
      <ArticleSearchForm
        search={
          {
            drafts: EMPTY_DRAFTS,
            errors: {},
            changeDrafts: vi.fn(),
            submit: vi.fn(() => ({})),
            reset: vi.fn(),
          } as unknown as ArticleSearch
        }
        references={
          { lists: { vendors: [], categories: [] }, locations: [] } as unknown as SearchReferences
        }
        idPrefix="order"
      />,
    );
    // The labels in document (and tab) order: the grid places name over EAN and vendor over vendor article number.
    const labels = Array.from(container.querySelectorAll("form label[for]")).map(
      (label) => label.textContent,
    );
    expect(labels).toEqual([
      "Name enthält",
      "EAN",
      "Lieferant",
      "Herstellerartikelnummer",
      "Kategorie",
      "VK von",
      "VK bis",
      "EK von",
      "EK bis",
      "Lagerort",
    ]);
    // Stock location and the stock filter are the last two fields of the form, one row in the grid.
    expect(screen.getByRole("radiogroup", { name: "Bestand" })).toBeTruthy();
  });
});

describe("ArticleSearchForm camera", () => {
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

  it("shows the camera button only at the EAN field, when a camera exists", async () => {
    renderForm();

    expect(await screen.findByRole("button", { name: "Mit Kamera scannen" })).toBeTruthy();
    expect(screen.getAllByRole("button", { name: "Mit Kamera scannen" })).toHaveLength(1);
    const camera = cameraButton()!;
    expect(eanInput().parentElement?.contains(camera)).toBe(true);
  });

  it("hides the camera button without a camera", async () => {
    Reflect.deleteProperty(navigator, "mediaDevices");
    renderForm();

    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(cameraButton()).toBeNull();
    expect(eanInput()).toBeTruthy();
  });

  it("a camera code fills the EAN field like typed digits, without submitting, and keeps focus there", async () => {
    const search = renderForm();
    await userEvent.click(await screen.findByRole("button", { name: "Mit Kamera scannen" }));

    scene.visible = VALID;

    await waitFor(() => expect(search.changeDrafts).toHaveBeenCalledWith({ ean: VALID }));
    expect(search.submit).not.toHaveBeenCalled();
    expect(screen.queryByRole("dialog", { name: "Kamera-Scanner" })).toBeNull();
    expect(document.activeElement).toBe(eanInput());
  });

  it("has no axe violations with the camera button", async () => {
    const { container } = render(
      <ArticleSearchForm
        search={
          {
            drafts: EMPTY_DRAFTS,
            errors: {},
            changeDrafts: vi.fn(),
            submit: vi.fn(() => ({})),
            reset: vi.fn(),
          } as unknown as ArticleSearch
        }
        references={
          { lists: { vendors: [], categories: [] }, locations: [] } as unknown as SearchReferences
        }
        idPrefix="axe"
      />,
    );
    expect(await screen.findByRole("button", { name: "Mit Kamera scannen" })).toBeTruthy();
    expect((await axe(container)).violations).toEqual([]);
  });
});
