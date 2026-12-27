import { ConflictError } from "../../api/client";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import type { BasketState } from "./basketReducer";
import type { SaleInputWithCustomer, SaleLineCustomerInput, SaleLineInput } from "./types";

/** yyyy-MM-dd as dd.MM.yyyy. */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return year && month && day ? `${day}.${month}.${year}` : iso;
}

/** The German text of a refusal (409) of the sale. */
export function refusalText(error: ConflictError, customerName: string): string {
  switch (error.code) {
    case "customerInactive":
    case "customerNotFound":
      return t("pos.refusal.customerInactive", { name: error.displayName ?? customerName });
    case "insufficientCash":
      return t("pos.refusal.insufficientCash", {
        amount: formatEuro(error.available ?? 0),
      });
    case "dayClosed":
      return t("pos.refusal.dayClosed");
    case "dayNotClosed":
      return t("pos.refusal.dayNotClosed", { date: error.date ? germanDate(error.date) : "" });
    case "registerInactive":
      return t("pos.refusal.registerInactive");
    case "articleInactive":
      return t("pos.refusal.articleInactive", { name: error.article?.name ?? "" });
    case "articleDeleted":
      return t("pos.refusal.articleDeleted");
    case "idConflict":
      return t("pos.refusal.idConflict");
    case "noOpenDay":
      return t("pos.refusal.noOpenDay");
    default:
      return t("pos.refusal.other");
  }
}

/** Parses typed euros ("10", "10,5") into cents; null when it is no amount. */
export function parseGivenCents(text: string): number | null {
  const match = /^(\d+)(?:[.,](\d{1,2}))?$/.exec(text.trim());
  return match ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0")) : null;
}

/** The request line of a basket line: the amount or percent with its source, and the customer eligibility (contract). */
function toSaleLine(
  line: BasketState["lines"][number],
  customerLinked: boolean,
): SaleLineInput & SaleLineCustomerInput {
  const discount = line.discount ?? null;
  const percent = discount?.kind === "percent" ? discount : null;
  const base = {
    articleId: line.articleId,
    count: line.countTenths / 10,
    unitPrice: line.unitPriceCents / 100,
    // A percent and an amount exclude each other: the server recomputes the amount from the percent.
    ...(percent === null ? { lineDiscount: line.lineDiscountCents / 100 } : {}),
    ean: line.ean,
  } as SaleLineInput & SaleLineCustomerInput;
  if (line.priceEntered) {
    // Not recorded; it comes back with a card payment, so the restored basket can still correct the price.
    base.priceEntered = true;
  }
  if (line.customerDiscountEligible === false) {
    base.customerDiscountEligible = false;
  }
  if (percent !== null) {
    base.lineDiscountPercent = percent.percent;
    base.lineDiscountSource = percent.source;
  } else if (discount === null && customerLinked && line.discountRemoved) {
    // "entered" without an amount: the cashier removed the customer default (contract SaleLineInputCustomerFields).
    base.lineDiscountSource = "entered";
  }
  return base;
}

/** The request body of the basket; the server recomputes everything from counts and prices. */
export function toSale(
  id: string,
  state: BasketState,
  givenCents: number | null,
  paymentMethod: "cash" | "card" = "cash",
): SaleInputWithCustomer {
  const customer = state.customer ?? null;
  return {
    id,
    lines: state.lines.map((line) => toSaleLine(line, customer !== null)),
    discount: state.discount
      ? state.discount.kind === "amount"
        ? { kind: "amount", value: state.discount.cents / 100 }
        : { kind: "percent", value: state.discount.percent }
      : null,
    paymentMethod,
    given: givenCents === null ? null : givenCents / 100,
    ...(customer
      ? {
          customer: {
            id: customer.id,
            discountPercent: customer.discountPercent,
            discountLevelName: customer.discountLevelName,
          },
        }
      : {}),
  };
}
