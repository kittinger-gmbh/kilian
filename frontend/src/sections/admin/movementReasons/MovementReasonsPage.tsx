import { NamedItemsPage } from "../namedItems/NamedItemsPage";
import { movementReasonConfig } from "../namedItems/namedItemConfig";

/** `/admin/bewegungsgruende`: the list of movement reasons; the four seeded reasons are fixed (US1). */
export default function MovementReasonsPage() {
  return <NamedItemsPage config={movementReasonConfig} />;
}
