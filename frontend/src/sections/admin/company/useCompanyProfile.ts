import { useCallback, useEffect, useMemo, useState } from "react";
import { PreconditionFailedError, createApiClient, type ApiClient } from "../../../api/client";
import { useAuth } from "../../../auth/authContext";

// The company endpoints (feature 012, contracts/openapi.yaml) are not in schema.d.ts yet. These types follow the
// schemas `CompanyProfileInput` and `CompanyProfile`; they are replaced by the generated ones when T023 regenerates.

/** Body of `PUT /api/company-profile` and `POST …/receipt-preview`. `logo` is base64 PBM; `null` removes the logo. */
export interface CompanyProfileInput {
  name: string;
  street: string;
  postalCode: string;
  town: string;
  country: string;
  vatId?: string | null;
  phone?: string | null;
  email?: string | null;
  website?: string | null;
  headerText?: string | null;
  footerText?: string | null;
  logo?: string | null;
}

export interface CompanyProfile extends CompanyProfileInput {
  /** Name and address set (needed for a start receipt). */
  complete: boolean;
  logoWidth: number | null;
  logoHeight: number | null;
  lastChanged: { at: string; by: string } | null;
}

export type SaveOutcome = "saved" | "conflict";

export interface UseCompanyProfile {
  /** The saved company data; `null` before the first save (the form starts empty). */
  profile: CompanyProfile | null;
  /** ETag of the data read; `null` before the first save (the first save sends `If-None-Match: *`). */
  etag: string | null;
  /** The data could not be read. */
  failed: boolean;
  /** Bumped on every read, so the form can start again with the data it got (a save keeps the form). */
  version: number;
  /**
   * Saves the data: the first save sends `If-None-Match: *`, later saves `If-Match`. 412 resolves "conflict";
   * every other failure (400 with field codes, network) rejects with the API error.
   */
  save(input: CompanyProfileInput, options: { firstSave: boolean }): Promise<SaveOutcome>;
  reload(): Promise<void>;
  /** The receipt preview as PNG for unsaved data. */
  previewPng(input: CompanyProfileInput): Promise<Blob>;
}

/** Reads and writes the company data (`companyProfile.manage`) and renders its receipt preview. */
export function useCompanyProfile(): UseCompanyProfile {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api: ApiClient = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [profile, setProfile] = useState<CompanyProfile | null>(null);
  const [etag, setEtag] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const [version, setVersion] = useState(0);

  /** Reads the data; the state is set only from the answer, never synchronously. */
  const read = useCallback(
    () =>
      api.send<CompanyProfile>("GET", "/api/company-profile").then(
        ({ data, etag: next }) => ({ profile: data ?? null, etag: next }),
        () => null,
      ),
    [api],
  );

  const applyRead = useCallback(
    (result: { profile: CompanyProfile | null; etag: string | null } | null) => {
      if (result) {
        setProfile(result.profile);
        setEtag(result.etag);
        setFailed(false);
      } else {
        setFailed(true);
      }
      setVersion((current) => current + 1);
    },
    [],
  );

  const reload = useCallback(async () => applyRead(await read()), [read, applyRead]);

  useEffect(() => {
    void read().then(applyRead);
  }, [read, applyRead]);

  const save = useCallback(
    async (input: CompanyProfileInput, options: { firstSave: boolean }): Promise<SaveOutcome> => {
      try {
        const { data, etag: next } = await api.send<CompanyProfile>("PUT", "/api/company-profile", {
          body: input,
          ...(options.firstSave ? { ifNoneMatch: "*" } : { etag: etag ?? undefined }),
        });
        setProfile(data ?? null);
        setEtag(next);
        return "saved";
      } catch (error) {
        if (error instanceof PreconditionFailedError) {
          return "conflict";
        }
        throw error;
      }
    },
    [api, etag],
  );

  const previewPng = useCallback(
    (input: CompanyProfileInput) =>
      api.sendForBlob("POST", "/api/company-profile/receipt-preview", { body: input }),
    [api],
  );

  return { profile, etag, failed, version, save, reload, previewPng };
}
