import { useState } from "react";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListPage.module.css";
import { AdminListBody, useListPage } from "../../../components/AdminListPage";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { ListToolbar } from "../../../components/ListToolbar";
import {
  PauseCircleIcon,
  PercentIcon,
  RotateCcwIcon,
  TagIcon,
  TrashIcon,
} from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar } from "../../../components/StatusBar";
import { NotFoundError, PreconditionFailedError, ValidationError } from "../../../api/client";
import { useAdminResource } from "../useAdminResource";
import {
  TaxRateFormDialog,
  type TaxRateInput,
  type TaxRateSubmitResult,
} from "./TaxRateFormDialog";
import { TaxRateRksvDialog } from "./TaxRateRksvDialog";
import type { RksvCategory } from "./rksv";
import { closedTexts, confirmTexts, type TaxRateConfirmKind } from "./confirmTexts";
import { formatPercentage } from "./formatPercentage";
import { TaxRateList, type TaxRateListItem } from "./TaxRateList";
import { taxRateResource } from "./taxRateResource";

/** A rate as the search matches it: the shown percentage with plain spaces, lower-cased. */
const searchable = (rate: TaxRateListItem) =>
  formatPercentage(rate.percentage)
    .replace(/\u00a0/g, " ")
    .toLocaleLowerCase("de");

const normalise = (search: string) => search.replace(/\u00a0/g, " ");

export default function TaxRatesPage() {
  const { state, reload, refresh, create, setActive, remove, resource } =
    useAdminResource(taxRateResource);
  const [formOpen, setFormOpen] = useState(false);
  const [rksvRate, setRksvRate] = useState<TaxRateListItem | null>(null);
  const [pending, setPending] = useState<{
    kind: TaxRateConfirmKind;
    rate: TaxRateListItem;
  } | null>(null);
  const page = useListPage(
    state.status === "ready" ? state.items : null,
    (rate, term) => searchable(rate).includes(term),
    normalise,
  );

  /**
   * Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). The confirmation
   * text names the accounts that keep a deactivated rate, which the shared confirmation does not take, so it stays here.
   */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const { kind, rate } = pending;
    const name = formatPercentage(rate.percentage);
    const result =
      kind === "delete"
        ? await remove(rate.id, rate.etag)
        : await setActive(rate.id, kind === "reactivate", rate.etag);
    if (result.kind === "failed" || result.kind === "invalid") {
      return true;
    }
    if (result.kind === "saved") {
      page.success(
        t(
          `taxRates.${kind === "delete" ? "deleted" : kind === "reactivate" ? "reactivated" : "deactivated"}`,
          { name },
        ),
      );
      if (kind === "delete" || (kind === "deactivate" && !page.showInactive)) {
        page.focusNeighbourOf(rate.id);
      }
    } else if (result.kind === "refused") {
      page.failure(
        result.count === 1
          ? t("taxRates.inUse.one")
          : t("taxRates.inUse.other", { count: result.count }),
      );
    } else if (result.kind === "conflict") {
      page.setMessage({ tone: "warning", text: t("taxRates.conflict") });
    } else {
      page.failure(t("taxRates.gone"));
      page.focusNeighbourOf(rate.id);
    }
    setPending(null);
    return false;
  };

  const submit = async (input: TaxRateInput) => {
    const result = await create(input);
    if (result.kind === "saved") {
      page.success(t("taxRates.created", { name: formatPercentage(input.percentage) }));
    }
    return result;
  };

  /** Saves the category chosen in the dialog; a concurrent change or a deleted rate closes it with a message. */
  const submitRksv = async (category: RksvCategory): Promise<TaxRateSubmitResult> => {
    if (!rksvRate) {
      return { kind: "failed" };
    }
    try {
      await resource.api.send(
        "PUT",
        `/api/tax-rates/${encodeURIComponent(rksvRate.id)}/rksv-category`,
        { body: { rksvCategory: category }, etag: rksvRate.etag },
      );
    } catch (error) {
      if (error instanceof ValidationError) {
        return { kind: "invalid", errors: error.errors };
      }
      if (error instanceof PreconditionFailedError) {
        await refresh();
        page.setMessage({ tone: "warning", text: t("taxRates.conflict") });
        return { kind: "saved" };
      }
      if (error instanceof NotFoundError) {
        await refresh();
        page.failure(t("taxRates.gone"));
        return { kind: "saved" };
      }
      return { kind: "failed" };
    }
    await refresh();
    page.success(t("taxRates.rksvUpdated", { name: formatPercentage(rksvRate.percentage) }));
    return { kind: "saved" };
  };

  return (
    <section className={styles.page} aria-labelledby={page.headingId}>
      <h1 id={page.headingId}>{t("taxRates.title")}</h1>
      <ListToolbar
        searchLabel={t("taxRates.search.label")}
        searchPlaceholder={t("taxRates.search.placeholder")}
        search={page.search}
        onSearchChange={page.setSearch}
        showInactive={page.showInactive}
        onShowInactiveChange={page.setShowInactive}
        addLabel={t("taxRates.add")}
        onAdd={() => setFormOpen(true)}
        addButtonRef={page.addButton}
      />
      <AdminListBody
        state={state}
        visibleCount={page.visible.length}
        searching={page.term !== ""}
        onRetry={() => void reload()}
        emptyIcon={PercentIcon}
        texts={{
          resultCountOne: t("taxRates.resultCount.one"),
          resultCountOther: (count) => t("taxRates.resultCount.other", { count }),
          empty: t("taxRates.empty"),
          noResults: t("taxRates.noResults"),
          onlyInactive: t("taxRates.onlyInactive"),
        }}
      >
        <TaxRateList
          rates={page.visible}
          renderActions={(rate) => {
            const name = formatPercentage(rate.percentage);
            return (
              <>
                {rate.isActive ? (
                  <RowActionButton
                    tone="accent"
                    icon={<PauseCircleIcon />}
                    label={t("taxRates.action.deactivate.label", { name })}
                    buttonRef={page.rowRef(rate.id)}
                    onClick={() => setPending({ kind: "deactivate", rate })}
                  />
                ) : (
                  <RowActionButton
                    tone="success"
                    icon={<RotateCcwIcon />}
                    label={t("taxRates.action.reactivate.label", { name })}
                    buttonRef={page.rowRef(rate.id)}
                    onClick={() => setPending({ kind: "reactivate", rate })}
                  />
                )}
                <RowActionButton
                  tone="accent"
                  icon={<TagIcon />}
                  label={t("taxRates.action.rksv.label", { name })}
                  onClick={() => setRksvRate(rate)}
                />
                <RowActionButton
                  tone="danger"
                  icon={<TrashIcon />}
                  label={t("taxRates.action.delete.label", { name })}
                  onClick={() => setPending({ kind: "delete", rate })}
                />
              </>
            );
          }}
        />
      </AdminListBody>
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? confirmTexts(pending.kind, pending.rate.percentage, pending.rate.proceedsAccountCount)
          : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <TaxRateRksvDialog rate={rksvRate} onClose={() => setRksvRate(null)} onSubmit={submitRksv} />
      <TaxRateFormDialog open={formOpen} onClose={() => setFormOpen(false)} onSubmit={submit} />
      <StatusBar message={page.message} onDismiss={page.dismissMessage} />
    </section>
  );
}
