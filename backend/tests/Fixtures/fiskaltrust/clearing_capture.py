#!/usr/bin/env python3
"""T014 (feature 017, research R13): which 0 % charge item does a Verrechnung amount need?

Sends two sales to the fiskaltrust SANDBOX, each with one normal 20 % line and one Verrechnung line
with VATRate 0: first 0x4154_2000_0000_0067, then the fallback 0x4154_2000_0000_0017. It reads the
RKSV signature of each answer and says whether the second amount is in the 0 % group ("Satz-Null").
Requests and answers are saved redacted to recorded/clearing-*.json.

Exit code 0: a verdict for both sales. 1: no verdict. 2: wrong call or missing credentials.
Standard library only, run it in Podman, see T014-SANDBOX.md.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
import urllib.parse
import urllib.request
import uuid
from dataclasses import dataclass
from decimal import Decimal
from pathlib import Path
from typing import Any, Dict, List, Optional

sys.dont_write_bytecode = True  # no __pycache__ in the fixtures folder

import s1_cloud_capture as s1

SANDBOX_HOST = urllib.parse.urlsplit(s1.DEFAULT_BASE_URL).hostname

SALE_CASE = 0x4154_2000_0000_0001
START_CASE = 0x4154_2000_0000_4001
NORMAL_GOODS_CASE = 0x4154_2000_0000_0013
CASH_PAY_CASE = 0x4154_2000_0000_0001
ERROR_STATE_LOW = 0xEEEE_EEEE
OUT_OF_OPERATION_BIT = 0x01
TERMINAL_ID = "00000000-0000-0000-0000-00000000e001"

GROUPS = ("Normal (20 %)", "Ermäßigt-1", "Ermäßigt-2", "Null (0 %)", "Besonders")
_AMOUNT = r"(-?\d+,\d\d)"
# _R1-ATn_register_receipt_time_normal_ermaessigt1_ermaessigt2_null_besonders_...
QR_PATTERN = re.compile(r"_R1-AT\d+_.+?_\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d_" + "_".join([_AMOUNT] * 5) + "_")


@dataclass(frozen=True)
class Sale:
    key: str
    case: int
    normal: Decimal
    clearing: Decimal

    @property
    def case_text(self) -> str:
        digits = f"{self.case:016X}"
        return "0x" + "_".join(digits[i : i + 4] for i in range(0, 16, 4))


# All four amounts differ, so no figure in a signature can be mistaken for another.
SALES = (
    Sale("0067", 0x4154_2000_0000_0067, Decimal("12.00"), Decimal("7.00")),
    Sale("0017", 0x4154_2000_0000_0017, Decimal("13.00"), Decimal("8.00")),
)


@dataclass
class Result:
    sale: Sale
    status: Optional[int] = None
    state: Optional[int] = None
    accepted: bool = False
    rejected: bool = False  # the sandbox refused this very request
    groups: Optional[List[Decimal]] = None
    problem: str = ""

    @property
    def clearing_in_null(self) -> Optional[bool]:
        if not self.accepted or self.groups is None:
            return None
        return self.groups == [self.sale.normal, 0, 0, self.sale.clearing, 0]


class NoRedirect(urllib.request.HTTPRedirectHandler):
    """A redirect would carry the credential headers to another host: never follow one."""

    def redirect_request(self, *args: Any, **kwargs: Any) -> None:
        return None


def is_sandbox_url(url: str) -> bool:
    try:
        parts = urllib.parse.urlsplit(url)
        return (
            parts.scheme == "https"
            and parts.hostname == SANDBOX_HOST
            and parts.port in (None, 443)
            and parts.username is None
            and parts.password is None
        )
    except ValueError:
        return False


def parse_groups(qr: str) -> Optional[List[Decimal]]:
    """The five VAT group amounts of an RKSV machine-readable code, or None."""
    match = QR_PATTERN.match(qr)
    if match is None:
        return None
    return [Decimal(value.replace(",", ".")) for value in match.groups()]


def qr_of(data: Dict[str, Any]) -> Optional[str]:
    signatures = data.get("ftSignatures")
    if isinstance(signatures, list):
        for item in signatures:
            if isinstance(item, dict) and str(item.get("Data", "")).startswith(s1.QR_PREFIX):
                return str(item["Data"])
    return None


def euro(amount: Decimal) -> str:
    return f"{amount:.2f}".replace(".", ",") + " €"


def yes_no(value: bool) -> str:
    return "ja" if value else "nein"


def build_sale(sale: Sale, creds: s1.Credentials) -> Dict[str, Any]:
    def line(description: str, amount: Decimal, rate: int, case: int, number: str) -> Dict[str, Any]:
        return {
            "Quantity": 1,
            "Description": description,
            "Amount": float(amount),
            "VATRate": rate,
            "ProductNumber": number,
            "ftChargeItemCase": case,
        }

    return {
        "ftCashBoxID": creds.cashbox_id,
        "ftQueueID": creds.queue_1,
        "cbTerminalID": TERMINAL_ID,
        "cbReceiptReference": str(uuid.uuid4()),
        "cbReceiptMoment": s1.iso_utc(s1.utc_now()),
        "ftReceiptCase": SALE_CASE,
        "cbChargeItems": [
            line("Testartikel 20 Prozent", sale.normal, 20, NORMAL_GOODS_CASE, "T014-1"),
            line("Testbetrag Verrechnung", sale.clearing, 0, sale.case, "T014-2"),
        ],
        "cbPayItems": [
            {"Description": "Bar", "Amount": float(sale.normal + sale.clearing), "ftPayItemCase": CASH_PAY_CASE}
        ],
    }


def build_start(creds: s1.Credentials) -> Dict[str, Any]:
    """The start receipt (Startbeleg), as recorded by S1: no items."""
    return {
        "ftCashBoxID": creds.cashbox_id,
        "ftQueueID": creds.queue_1,
        "cbTerminalID": TERMINAL_ID,
        "cbReceiptReference": str(uuid.uuid4()),
        "cbReceiptMoment": s1.iso_utc(s1.utc_now()),
        "ftReceiptCase": START_CASE,
        "cbChargeItems": [],
        "cbPayItems": [],
    }


def redaction_pairs(creds: s1.Credentials) -> List[tuple]:
    """The s1 pairs plus the JSON-escaped and URL-encoded spellings of each value."""
    pairs = []
    for real, placeholder in creds.secret_pairs():
        spellings = {real, json.dumps(real)[1:-1], real.replace("/", "\\/"), urllib.parse.quote(real, safe="")}
        pairs.extend((spelling, placeholder) for spelling in spellings)
    return pairs


class Run:
    def __init__(self, creds: s1.Credentials, base_url: str, out_dir: Path) -> None:
        self.creds = creds
        self.base_url = base_url.rstrip("/")
        self.folder = out_dir / s1.RECORDED_DIRNAME
        self.pairs = redaction_pairs(creds)
        self.redact = s1.Redactor(self.pairs)

    def emit(self, text: str = "") -> None:
        print(self.redact(text), flush=True)

    def hide_ids_of(self, data: Dict[str, Any]) -> None:
        """The answer can carry a queue or cashbox id that differs from the entered one: redact it too."""
        found = [
            (data[name], placeholder)
            for name, placeholder in (
                ("ftQueueID", s1.PLACEHOLDER_QUEUE_2),
                ("ftCashBoxID", s1.PLACEHOLDER_CASHBOX_ID),
            )
            if isinstance(data.get(name), str)
            and s1.GUID_PATTERN.fullmatch(data[name])
            and data[name].strip("0-")
            and not data[name].startswith("00000000-0000-0000-0000-")
        ]
        if found:
            self.redact = s1.Redactor(self.pairs + found)
            self.pairs = self.pairs + found

    def post(self, path: str, body: Dict[str, Any]):
        headers = s1.build_headers(self.creds, str(uuid.uuid4()))
        return s1.http_post(self.base_url + path, headers, s1.encode_body(body))

    def save(self, name: str, text: str) -> None:
        self.folder.mkdir(parents=True, exist_ok=True)
        (self.folder / name).write_text(self.redact(text) + "\n", encoding="utf-8")

    def echo(self) -> bool:
        status, _, _, error = self.post(s1.ECHO_PATH, {"Message": "Hello fiskaltrust!"})
        if status is not None and 200 <= status < 300:
            self.emit(f"Echo: in Ordnung (HTTP {status})")
            return True
        if status in (401, 403):
            self.emit(f"Echo fehlgeschlagen (HTTP {status}): Zugangsdaten abgelehnt. Cashbox-ID, Access-Token und POS-System-ID prüfen.")
        elif status is None:
            self.emit(f"Echo fehlgeschlagen: die Sandbox ist nicht erreichbar ({error}).")
        else:
            self.emit(f"Echo fehlgeschlagen (HTTP {status}). Später noch einmal versuchen.")
        self.emit("Kein Verkauf gesendet.")
        return False

    def start(self) -> bool:
        """Puts a new sandbox queue into operation. True when the queue answers as in operation."""
        body = build_start(self.creds)
        status, text, _, error = self.post(s1.RECEIPT_PATH, body)
        data = s1.parse_object(text)
        self.hide_ids_of(data)
        self.save("clearing-start.request.json", json.dumps(body, ensure_ascii=False, indent=2))
        self.save("clearing-start.response.json", s1.format_response(text, error))
        state = data.get("ftState")
        known = isinstance(state, int) and not isinstance(state, bool)
        started = (
            status in (200, 201)
            and known
            and state & 0xFFFF_FFFF != ERROR_STATE_LOW
            and not state & OUT_OF_OPERATION_BIT
        )
        self.emit(
            f"Startbeleg: {'in Ordnung' if started else 'nicht angenommen'} "
            f"(HTTP {status if status is not None else 'keine Antwort'}, "
            f"ftState {s1.format_state(state) if known else 'keiner'}, "
            f"Kassen-ID {data.get('ftCashBoxIdentification') or 'unbekannt'})"
        )
        if not started:
            self.emit("Kein Verkauf gesendet.")
        return started

    def sell(self, sale: Sale) -> Result:
        body = build_sale(sale, self.creds)
        status, text, _, error = self.post(s1.RECEIPT_PATH, body)
        data = s1.parse_object(text)
        self.hide_ids_of(data)
        self.save(f"clearing-{sale.key}.request.json", json.dumps(body, ensure_ascii=False, indent=2))
        self.save(f"clearing-{sale.key}.response.json", s1.format_response(text, error))

        result = Result(sale, status=status)
        state = data.get("ftState")
        if isinstance(state, int) and not isinstance(state, bool):
            result.state = state

        if status is None:
            result.problem = f"Keine Antwort ({error})."
        elif status in (401, 403):
            result.problem = "Zugangsdaten abgelehnt."
        elif status == 429:
            result.problem = "Zu viele Anfragen. Eine Minute warten und neu starten."
        elif status >= 500:
            result.problem = "Fehler auf der Seite von fiskaltrust. Später noch einmal versuchen."
        elif status not in (200, 201):
            result.rejected = status == 400
            detail = data.get("detail") or data.get("title") or "keine Begründung"
            result.problem = f"Abgelehnt: {str(detail)[:300]}"
        elif result.state is None:
            result.problem = "Die Antwort enthält keinen ftState."
        elif result.state & 0xFFFF_FFFF == ERROR_STATE_LOW:
            result.rejected = True
            result.problem = "Die Sandbox meldet einen Fehlerzustand."
        else:
            qr = qr_of(data)
            if qr is None:
                out = " (ftState: außer Betrieb)" if result.state & OUT_OF_OPERATION_BIT else ""
                result.problem = (
                    f"Der Beleg wurde nicht signiert{out}. Vermutlich wurde die Queue dieser Cashbox "
                    "nie gestartet (kein Startbeleg) oder schon stillgelegt (Schlussbeleg)."
                )
            else:
                result.accepted = True
                result.groups = parse_groups(qr)
                if result.groups is None:
                    result.problem = "Der RKSV-Code hat ein unerwartetes Format, bitte die Antwortdatei schicken."
        return result

    def report(self, number: int, result: Result) -> None:
        sale = result.sale
        self.emit()
        self.emit(
            f"Verkauf {number} ({sale.case_text}): {euro(sale.normal)} zu 20 % + {euro(sale.clearing)} "
            f"Verrechnung, bar {euro(sale.normal + sale.clearing)}"
        )
        accepted = "ja" if result.accepted else "nein" if result.rejected else "unklar"
        self.emit(f"  angenommen: {accepted}")
        self.emit(f"  HTTP-Status: {result.status if result.status is not None else 'keiner'}")
        self.emit(f"  ftState: {s1.format_state(result.state) or 'keiner'}")
        if result.groups is not None:
            for name, amount in zip(GROUPS, result.groups):
                self.emit(f"  Satz {name}: {euro(amount)}")
            self.emit(f"  {euro(sale.normal)} liegen in der 20-%-Gruppe: {yes_no(result.groups[0] == sale.normal)}")
            self.emit(f"  {euro(sale.clearing)} liegen in der 0-%-Gruppe: {yes_no(result.groups[3] == sale.clearing)}")
            if result.clearing_in_null is False:
                self.emit("  Achtung: die Gruppen entsprechen nicht dem Verkauf.")
        if result.problem:
            self.emit(f"  {result.problem}")

    def run(self, start: bool = False) -> int:
        # Never leave the files of an earlier run next to the answers of this one.
        for sale in SALES:
            for kind in ("request", "response"):
                (self.folder / f"clearing-{sale.key}.{kind}.json").unlink(missing_ok=True)
        if not self.echo():
            return 1
        if start and not self.start():
            return 1
        results = []
        for number, sale in enumerate(SALES, 1):
            results.append(self.sell(sale))
            self.report(number, results[-1])

        # A refusal only counts against a charge item when the other sale was signed; else the cause is elsewhere.
        signed = any(r.clearing_in_null is not None for r in results)
        complete = all(r.clearing_in_null is not None or (r.rejected and signed) for r in results)
        self.emit()
        self.emit("Ergebnis")
        for r in results:
            if r.clearing_in_null is not None:
                verdict = f"angenommen, {euro(r.sale.clearing)} in der 0-%-Gruppe: {yes_no(r.clearing_in_null)}"
            elif r.rejected and signed:
                verdict = "nicht angenommen"
            else:
                verdict = "kein Urteil"
            self.emit(f"  {r.sale.case_text}: {verdict}")
        if not complete:
            self.emit("Kein vollständiges Urteil. Ursache oben beheben und noch einmal starten.")
        elif results[0].clearing_in_null:
            self.emit(f"Entscheidung: {results[0].sale.case_text} verwenden.")
        elif results[1].clearing_in_null:
            self.emit(f"Entscheidung: Ersatzwert {results[1].sale.case_text} verwenden.")
        else:
            self.emit("Entscheidung: keiner der beiden Werte passt. Bitte Ausgabe und Dateien schicken.")
        self.emit(f"Gespeichert (ohne Zugangsdaten): {s1.RECORDED_DIRNAME}/clearing-*.json")
        return 0 if complete else 1


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description="T014: Verrechnung charge item check in the fiskaltrust sandbox.")
    parser.add_argument("--dry-run", action="store_true", help="print the planned requests, send and save nothing")
    parser.add_argument("--start", action="store_true", help="first send a start receipt (only for a new sandbox queue)")
    parser.add_argument("--base-url", default=s1.DEFAULT_BASE_URL, help="only the sandbox host is accepted")
    parser.add_argument("--out", type=Path, default=s1.FIXTURE_DIR, help="folder that receives recorded/")
    args = parser.parse_args(argv)

    if not is_sandbox_url(args.base_url):
        print(f"Fehler: Nur die Sandbox ist erlaubt (https://{SANDBOX_HOST}/...). Nichts gesendet.", file=sys.stderr)
        return 2
    missing = [name for name in s1.REQUIRED_ENV if not os.environ.get(name, "").strip()]
    if missing:
        print(f"Fehler: Es fehlen {', '.join(missing)}. Siehe T014-SANDBOX.md.", file=sys.stderr)
        return 2
    bad = [name for name in s1.REQUIRED_ENV if not re.fullmatch(r"[!-~]+", os.environ[name].strip())]
    bad += [
        name
        for name in (s1.ENV_CASHBOX_ID, s1.ENV_QUEUE_1)
        if name not in bad and not s1.GUID_PATTERN.fullmatch(os.environ[name].strip())
    ]
    if bad:
        print(f"Fehler: Ungültiger Wert in {', '.join(bad)} (Wert wird nicht angezeigt). Neu eingeben.", file=sys.stderr)
        return 2
    env = {name: os.environ[name] for name in s1.REQUIRED_ENV}  # queue 2 is not needed
    run = Run(s1.load_credentials(env), args.base_url, args.out)

    if args.dry_run:
        if args.start:
            run.emit(f"[dry-run] POST {run.base_url}{s1.RECEIPT_PATH}")
            run.emit(json.dumps(build_start(run.creds), ensure_ascii=False, indent=2))
        for sale in SALES:
            run.emit(f"[dry-run] POST {run.base_url}{s1.RECEIPT_PATH}")
            run.emit(json.dumps(build_sale(sale, run.creds), ensure_ascii=False, indent=2))
        run.emit("Probelauf: nichts gesendet, nichts gespeichert.")
        return 0
    urllib.request.install_opener(urllib.request.build_opener(NoRedirect))
    return run.run(args.start)


def safe_main(argv: Optional[List[str]] = None) -> int:
    """No stack trace and no exception text: either could hold a header value."""
    try:
        return main(argv)
    except KeyboardInterrupt:
        print("\nAbgebrochen.", file=sys.stderr)
    except Exception as exc:
        print(f"Unerwarteter Fehler ({type(exc).__name__}). Kein Urteil.", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(safe_main())
