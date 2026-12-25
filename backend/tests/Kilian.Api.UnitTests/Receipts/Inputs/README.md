# Receipt renderer inputs (SYNTHETIC)

Every `*.json` file in this folder is **synthetic test data**. There are no fiskaltrust S1 responses in the repository yet, so
these fixtures were written by hand to look like what the middleware returns. Do not read them as real signatures.

- **QR data** follows the RKSV syntax of research R6/R10:
  `_R1-AT1_<KassenID>_<Belegnummer>_<ISO date-time>_<5 amounts, comma decimals>_<counter base64>_<certificate serial hex>_<previous signature base64>_<signature base64>`.
  The five amounts are the gross sums for the tax categories normal, reduced 1, reduced 2, zero and special (here 20 %, 10 %, 13 %, 0 %, other).
  The counter, the previous-signature value and the signature are random bytes from a seeded generator. The certificate serial
  `5A3C1F` and the Kassen-ID `KILIAN-TEST-1` are made up. The device-failed fixture carries the base64 of
  `Sicherheitseinrichtung ausgefallen` as its signature value, as an RKSV failed-signature value does.
- **Text signatures** (`Startbeleg`, `Monatsbeleg 2026-10`, `Jahresbeleg 2026`, `Schlussbeleg`) are plausible stand-ins for the
  text items of the S1 responses. Replace them with the real captions when real responses are captured (spike S1).
- **Company** is the invented "Beispiel Kleiderstube GmbH".
- `logo-576x200.json` has `"logo": { "width": 576, "height": 200 }` instead of image data: the test generates a PBM pattern of that size
  and sets it as the company logo.

Each file has the shape `{ synthetic, description, logo, model, expectText, expectNoText }`. `model` deserializes into
`ReceiptModel` (see the header of `ReceiptRendererTests.cs`); `expectText` and `expectNoText` are substrings that must (not) appear in
the printed rows.
