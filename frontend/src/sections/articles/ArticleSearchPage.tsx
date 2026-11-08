import { useId } from "react";
import { t } from "../../i18n/de";
import { ArticleSearchForm, useSearchReferences } from "./ArticleSearchForm";
import { ArticleSearchResults } from "./ArticleSearchResults";
import { useArticleSearch, useUrlSearchStore } from "./useArticleSearch";
import styles from "./ArticleSearchPage.module.css";

/** The advanced search (`/artikelverwaltung/suche`): a form on top, the result below it. The state is the address. */
export function ArticleSearchPage() {
  const search = useArticleSearch(useUrlSearchStore());
  const references = useSearchReferences();
  const idPrefix = useId();
  const headingId = useId();

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("articles.search.title")}</h1>
      <ArticleSearchForm search={search} references={references} idPrefix={idPrefix} />
      <ArticleSearchResults search={search} locations={references.locations} />
    </section>
  );
}
