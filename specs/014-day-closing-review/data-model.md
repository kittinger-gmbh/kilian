# Data Model: Day closing review

No stored data changes. Reads: `RegisterOverview` (register, balance, day status, day figures, transactions) as in
[010](../010-pos-checkout/data-model.md) and the card figures of [013](../013-card-payments-sumup/data-model.md).

View-only groups of `RegisterTransaction.kind`:

| Section | Kinds | Count / total from |
|---|---|---|
| Einlagen | deposit | `group=cashMovements` list, kind = deposit |
| Entnahmen | withdrawal | `group=cashMovements` list, kind = withdrawal (amounts signed negative) |
| Belege | sale, cancellation | `group=receipts` `totalCount`; total = `figures.grossTurnover` |
| Kartenzahlungen | – | `figures.cardPayments`, `figures.cardTurnover` |
