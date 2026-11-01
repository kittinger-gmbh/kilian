import { NamedItemDetailsPage } from "../namedItems/NamedItemDetailsPage";
import { movementReasonConfig } from "../namedItems/namedItemConfig";

/** `/admin/bewegungsgruende/:id`: one movement reason with its history (US1). */
export default function MovementReasonDetailsPage() {
  return <NamedItemDetailsPage config={movementReasonConfig} />;
}
