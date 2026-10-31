import { useParams } from "react-router";
import { t } from "../../i18n/de";

/** Create (`/neu`) and edit (`/:id/bearbeiten`); the form itself follows. */
export function ArticleFormPage() {
  const { id } = useParams();
  return <h1>{t(id ? "articles.edit.title" : "articles.new.title")}</h1>;
}
