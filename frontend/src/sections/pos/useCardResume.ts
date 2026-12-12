import { useEffect, useState, type Dispatch, type SetStateAction } from "react";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { basketFromSale, type BasketAction } from "./basketReducer";
import {
  cardSoldMessage,
  markCardPaymentSeen,
  wasCardPaymentFollowed,
  wasCardPaymentSeen,
} from "./cardMessages";
import { newId } from "./newId";
import type { CardPayment, CardPaymentAnswer, SaleInputWithCustomer } from "./types";
import { usePosApi } from "./usePosApi";

export interface CardResume {
  saleId: string;
  payment: CardPayment;
  etag: string | null;
}

/** The stored sale request of a card payment that has not been recorded (`sale` is the request until the sale is settled). */
function storedSale(payment: CardPayment): SaleInputWithCustomer | null {
  const sale = payment.sale;
  return sale && "lines" in sale && !("number" in sale) ? sale : null;
}

/**
 * Resume (FR-026): the register's current card payment is read before the screen is shown. An active one restores the basket
 * and the panel; an ended one of the last 10 minutes is shown once on this device.
 */
export function useCardResume(
  registerId: string,
  dispatch: Dispatch<BasketAction>,
  setNotice: Dispatch<SetStateAction<StatusMessage | null>>,
  setStep: Dispatch<SetStateAction<"basket" | "pay">>,
) {
  const api = usePosApi();
  const [resume, setResume] = useState<CardResume | null>(null);
  const [resumeChecked, setResumeChecked] = useState(false);

  useEffect(() => {
    let cancelled = false;
    const restore = async (answer: CardPaymentAnswer) => {
      const { payment, etag } = answer;
      if (!payment.active && wasCardPaymentSeen(payment.id)) return;
      if (!payment.active) markCardPaymentSeen(payment.id);
      if (payment.status === "succeeded") {
        // The server keeps a settled payment for 10 minutes. Announce it only in the tab that followed it (a reload during
        // the payment); on another device or in a new tab it is no news and would read like a sale just made here.
        if (!wasCardPaymentFollowed(payment.id)) return;
        setNotice({ tone: "success", text: cardSoldMessage(payment) });
        return;
      }
      const sale = storedSale(payment);
      if (sale === null) return;
      const names = new Map<string, string>();
      await Promise.all(
        [...new Set(sale.lines.map((line) => line.articleId))].map((articleId) =>
          api.getArticleName(articleId).then(
            (name) => void names.set(articleId, name),
            () => undefined,
          ),
        ),
      );
      if (cancelled) return;
      // The stored request carries no customer name: the bar shows "Kunde" until another customer is linked.
      if (sale.customer) names.set(sale.customer.id, t("pos.customer.restoredName"));
      dispatch({
        type: "restore",
        state: basketFromSale(sale, names, t("pos.card.unknownArticle"), newId),
      });
      setResume({ saleId: sale.id, payment, etag });
      setStep("pay");
      // The name of the restored customer comes from the customer lookup; a failure keeps the fallback and the payment runs on.
      if (sale.customer) {
        const customerId = sale.customer.id;
        api.getCustomerName(customerId).then(
          (name) => {
            if (!cancelled) dispatch({ type: "setCustomerName", customerId, name });
          },
          () => undefined,
        );
      }
    };
    api
      .getCurrentCardPayment(registerId)
      .then((answer) => (answer && !cancelled ? restore(answer) : undefined))
      .catch(() => undefined)
      .finally(() => {
        if (!cancelled) setResumeChecked(true);
      });
    return () => {
      cancelled = true;
    };
  }, [api, registerId, dispatch, setNotice, setStep]);

  return { resume, setResume, resumeChecked };
}
