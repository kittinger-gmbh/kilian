import { Link } from "react-router";
import { t } from "../../i18n/de";

const LIST = "/artikel";

/** The text of a refused manufacturer number with the article name as a link to its details. */
export function AssignedNumberText({ owner }: { owner: { id: string; name: string } }) {
  // The name is cut out of the sentence so it can be rendered as a link.
  const [before, after] = t("articles.error.manufacturerNumber.assigned", {
    name: "\u0001",
  }).split("\u0001");
  return (
    <>
      {before}
      <Link to={`${LIST}/${owner.id}`}>{owner.name}</Link>
      {after}
    </>
  );
}
