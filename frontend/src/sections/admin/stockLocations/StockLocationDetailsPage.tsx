import { NamedItemDetailsPage } from "../namedItems/NamedItemDetailsPage";
import { stockLocationConfig } from "../namedItems/namedItemConfig";

/** `/admin/lagerorte/:id`: one stock location with its history (US1). */
export default function StockLocationDetailsPage() {
  return <NamedItemDetailsPage config={stockLocationConfig} />;
}
