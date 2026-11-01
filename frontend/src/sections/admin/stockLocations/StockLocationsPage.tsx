import { NamedItemsPage } from "../namedItems/NamedItemsPage";
import { stockLocationConfig } from "../namedItems/namedItemConfig";

/** `/admin/lagerorte`: the list of stock locations (US1). */
export default function StockLocationsPage() {
  return <NamedItemsPage config={stockLocationConfig} />;
}
