#!/usr/bin/env python3
"""Spike S1: capture fiskaltrust CloudCashBox sandbox behaviour (PosSystem API v2).

Sends the provisional request fixtures to the sandbox, replays and looks up receipts,
tries the journal endpoints and writes every exchange to recorded/ (redacted), plus
recorded/S1-summary.json. Credentials come only from environment variables. They are
redacted from every saved file and every printed line.

Standard library only. Run it in Podman, see S1-CLOUD.md.
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request
import uuid
from dataclasses import dataclass, field
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any, Dict, List, Mapping, Optional, Tuple

DEFAULT_BASE_URL = "https://possystem-api-sandbox.fiskaltrust.eu/v2"
FIXTURE_DIR = Path(__file__).resolve().parent
RECORDED_DIRNAME = "recorded"
SUMMARY_NAME = "S1-summary.json"
REQUEST_TIMEOUT_SECONDS = 60
MAX_SAVED_BODY_BYTES = 1_000_000

ECHO_PATH = "/echo"
RECEIPT_PATH = "/sign"
JOURNAL_PATH = "/journal"

# PosSystem API v2 authentication: these four headers on every request, no bearer token.
HEADER_CASHBOX_ID = "x-cashbox-id"
HEADER_ACCESS_TOKEN = "x-cashbox-accesstoken"
HEADER_POSSYSTEM_ID = "x-possystem-id"
HEADER_OPERATION_ID = "x-operation-id"

ENV_CASHBOX_ID = "FISKALTRUST_CASHBOX_ID"
ENV_ACCESS_TOKEN = "FISKALTRUST_ACCESS_TOKEN"
ENV_POSSYSTEM_ID = "FISKALTRUST_POSSYSTEM_ID"
ENV_QUEUE_1 = "FISKALTRUST_QUEUE_1"
ENV_QUEUE_2 = "FISKALTRUST_QUEUE_2"
REQUIRED_ENV = (ENV_CASHBOX_ID, ENV_ACCESS_TOKEN, ENV_POSSYSTEM_ID, ENV_QUEUE_1)

PLACEHOLDER_CASHBOX_ID = "00000000-0000-0000-0000-000000000000"
PLACEHOLDER_QUEUE_1 = "00000000-0000-0000-0000-0000000000a1"
PLACEHOLDER_QUEUE_2 = "00000000-0000-0000-0000-0000000000a2"
PLACEHOLDER_POSSYSTEM_ID = "<REDACTED-POSSYSTEM-ID>"
PLACEHOLDER_ACCESS_TOKEN = "<REDACTED-ACCESS-TOKEN>"

FLAG_LATE = 0x0001 << 16
FLAG_LOOKUP = 0x8000 << 16
JOURNAL_STATUS_TYPE = 0x4154_2000_0000_1000
JOURNAL_DEP7_TYPE = 0x4154_2000_0000_1002
QR_PREFIX = "_R1-"
QR_SIGNATURE_FORMAT = 3

GUID_PATTERN = re.compile(
    r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"
)

# Order matters: start first, cancellations after the sale they void. Stop is run last
# (it ends the queue), and yearly and stop are optional.
RECEIPT_SEQUENCE: Tuple[Tuple[str, str, Optional[str]], ...] = (
    ("start", "start", None),
    ("sale", "sale", None),
    ("sale-return", "sale-return", None),
    ("cancellation", "cancellation", "sale"),
    ("deposit", "deposit", None),
    ("withdrawal", "withdrawal", None),
    ("sale-card", "sale-card", None),
    ("sale-split", "sale-split", None),
    ("cancellation-card", "cancellation-card", "sale-card"),
    ("null", "null", None),
    ("monthly", "monthly", None),
)

MANUAL_DEVICE_FAILURE_TEXT = (
    "device-failure: NOT TESTABLE from the client side in the cloud sandbox.",
    "  The failure state (ftState bit 0x02, QR caption 'Sicherheitseinrichtung ausgefallen')",
    "  cannot be forced by a client call. To capture it, ask fiskaltrust support to put a",
    "  sandbox queue into a failure state, then record one sale and one null receipt by hand",
    "  and save the responses as device-failed-sale.response.json and",
    "  device-failed-null.response.json in the recorded/ folder (see S1-CLOUD.md).",
)


class ConfigError(Exception):
    """Raised when the environment does not provide valid credentials."""


class SkipReceipt(Exception):
    """Raised when a fixture cannot be sent with the configured credentials."""


@dataclass(frozen=True)
class Credentials:
    """Sandbox identifiers and token, read from the environment only."""

    cashbox_id: str
    access_token: str
    possystem_id: str
    queue_1: str
    queue_2: Optional[str]

    def secret_pairs(self) -> List[Tuple[str, str]]:
        """Return (real value, placeholder) pairs used for redaction."""
        pairs = [
            (self.cashbox_id, PLACEHOLDER_CASHBOX_ID),
            (self.access_token, PLACEHOLDER_ACCESS_TOKEN),
            (self.possystem_id, PLACEHOLDER_POSSYSTEM_ID),
            (self.queue_1, PLACEHOLDER_QUEUE_1),
        ]
        if self.queue_2:
            pairs.append((self.queue_2, PLACEHOLDER_QUEUE_2))
        return pairs


class Redactor:
    """Replaces credential values with placeholders in any text."""

    def __init__(self, pairs: List[Tuple[str, str]]) -> None:
        variants: Dict[str, str] = {}
        for real, placeholder in pairs:
            for value in {real, real.lower(), real.upper()}:
                variants[value] = placeholder
        self._pairs = sorted(variants.items(), key=lambda item: len(item[0]), reverse=True)

    def __call__(self, text: str) -> str:
        """Return text with every known secret replaced."""
        for real, placeholder in self._pairs:
            text = text.replace(real, placeholder)
        # The status journal carries the queue's receipt encryption key and certificate material: never keep them.
        text = re.sub(r'("EncryptionKeyBase64"\s*:\s*)"[^"]*"', r'\1"<REDACTED-ENCRYPTION-KEY>"', text)
        text = re.sub(r'("(?:Certificate|CertificateBase64|CertificateSerialNumber)\w*"\s*:\s*)"[^"]*"', r'\1"<REDACTED-CERTIFICATE>"', text)
        return text


@dataclass
class Exchange:
    """One request/response pair, or a step that was skipped or is manual."""

    case: str
    kind: str  # "sent", "skipped" or "manual"
    path: str = ""
    headers: Dict[str, str] = field(default_factory=dict)
    body_bytes: Optional[bytes] = None
    operation_id: Optional[str] = None
    status: Optional[int] = None
    latency_ms: Optional[float] = None
    response_text: str = ""
    error: Optional[str] = None
    note: str = ""


def load_credentials(env: Mapping[str, str]) -> Credentials:
    """Read the credentials from the environment. Error messages name variables, never values."""
    missing = [name for name in REQUIRED_ENV if not env.get(name, "").strip()]
    if missing:
        raise ConfigError(
            "missing environment variables: " + ", ".join(missing)
            + ". Pass them with podman -e, see S1-CLOUD.md."
        )
    cashbox_id = env[ENV_CASHBOX_ID].strip()
    queue_1 = env[ENV_QUEUE_1].strip()
    queue_2 = env.get(ENV_QUEUE_2, "").strip() or None
    for name, value in ((ENV_CASHBOX_ID, cashbox_id), (ENV_QUEUE_1, queue_1), (ENV_QUEUE_2, queue_2)):
        if value is not None and not GUID_PATTERN.fullmatch(value):
            raise ConfigError(f"{name} is not a GUID (value not shown)")
    return Credentials(
        cashbox_id=cashbox_id,
        access_token=env[ENV_ACCESS_TOKEN].strip(),
        possystem_id=env[ENV_POSSYSTEM_ID].strip(),
        queue_1=queue_1,
        queue_2=queue_2,
    )


def utc_now() -> datetime:
    """Return the current time in UTC."""
    return datetime.now(timezone.utc)


def iso_utc(moment: datetime) -> str:
    """Format a datetime the way the fixtures do, for example 2026-12-01T09:15:30Z."""
    return moment.strftime("%Y-%m-%dT%H:%M:%SZ")


def encode_body(body: Any) -> bytes:
    """Serialise a JSON body to UTF-8 bytes. The same bytes are reused for replays."""
    return json.dumps(body, ensure_ascii=False).encode("utf-8")


def load_fixture(name: str) -> Dict[str, Any]:
    """Load a provisional request fixture by case name."""
    text = (FIXTURE_DIR / f"{name}.request.json").read_text(encoding="utf-8")
    body = json.loads(text)
    if not isinstance(body, dict):
        raise ValueError(f"fixture {name} is not a JSON object")
    return body


def queue_for(placeholder: Any, creds: Credentials) -> str:
    """Map a fixture queue placeholder to the real queue id."""
    if placeholder == PLACEHOLDER_QUEUE_2:
        if creds.queue_2 is None:
            raise SkipReceipt("FISKALTRUST_QUEUE_2 not set")
        return creds.queue_2
    return creds.queue_1


def fill_identifiers(
    body: Dict[str, Any],
    creds: Credentials,
    reference: str,
    moment: str,
    previous_reference: Optional[str],
) -> Dict[str, Any]:
    """Substitute the real cashbox, queue, reference, moment and previous reference."""
    if body.get("ftCashBoxID") == PLACEHOLDER_CASHBOX_ID:
        body["ftCashBoxID"] = creds.cashbox_id
    body["ftQueueID"] = queue_for(body.get("ftQueueID"), creds)
    body["cbReceiptReference"] = reference
    body["cbReceiptMoment"] = moment
    if previous_reference is not None:
        body["cbPreviousReceiptReference"] = previous_reference
    return body


def build_headers(creds: Credentials, operation_id: Optional[str]) -> Dict[str, str]:
    """Build request headers. The operation id header is set on every call.

    Values of the cashbox id, access token and POS system id are redacted when saved.
    """
    headers = {
        "Content-Type": "application/json",
        "Accept": "application/json",
        HEADER_CASHBOX_ID: creds.cashbox_id,
        HEADER_ACCESS_TOKEN: creds.access_token,
        HEADER_POSSYSTEM_ID: creds.possystem_id,
    }
    if operation_id is not None:
        headers[HEADER_OPERATION_ID] = operation_id
    return headers


def http_post(
    url: str, headers: Dict[str, str], data: bytes
) -> Tuple[Optional[int], str, float, Optional[str]]:
    """POST and return (status, body text, latency ms, error text or None)."""
    request = urllib.request.Request(url, data=data, headers=headers, method="POST")
    status: Optional[int] = None
    text = ""
    error: Optional[str] = None
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(request, timeout=REQUEST_TIMEOUT_SECONDS) as response:
            status = response.status
            text = response.read().decode("utf-8", errors="replace")
    except urllib.error.HTTPError as exc:
        status = exc.code
        text = exc.read().decode("utf-8", errors="replace")
    except (urllib.error.URLError, OSError) as exc:
        reason = exc.reason if isinstance(exc, urllib.error.URLError) else exc
        error = f"{type(exc).__name__}: {reason}"
    latency_ms = (time.perf_counter() - started) * 1000.0
    return status, text, latency_ms, error


def parse_object(text: str) -> Dict[str, Any]:
    """Parse a JSON object, or return an empty dict."""
    try:
        data = json.loads(text)
    except ValueError:
        return {}
    return data if isinstance(data, dict) else {}


def format_state(value: Any) -> Optional[str]:
    """Format ftState as 0x-prefixed 16-digit hex."""
    if isinstance(value, int) and not isinstance(value, bool):
        return f"0x{value:016X}"
    return None


def has_qr_signature(data: Dict[str, Any]) -> bool:
    """Tell whether any signature item looks like the RKSV QR code item."""
    signatures = data.get("ftSignatures")
    if not isinstance(signatures, list):
        return False
    return any(
        isinstance(item, dict)
        and (
            item.get("ftSignatureFormat") == QR_SIGNATURE_FORMAT
            or str(item.get("Data", "")).startswith(QR_PREFIX)
        )
        for item in signatures
    )


def format_response(text: str, error: Optional[str]) -> str:
    """Render a saved response: pretty JSON, a raw wrapper, a truncation wrapper or an error."""
    if not text:
        return json.dumps({"_error": error}, ensure_ascii=False, indent=2)
    encoded = text.encode("utf-8")
    if len(encoded) > MAX_SAVED_BODY_BYTES:
        prefix = encoded[:MAX_SAVED_BODY_BYTES].decode("utf-8", errors="ignore")
        wrapper = {"_truncated": True, "_original_bytes": len(encoded), "_prefix": prefix}
        return json.dumps(wrapper, ensure_ascii=False, indent=2)
    try:
        return json.dumps(json.loads(text), ensure_ascii=False, indent=2)
    except ValueError:
        return json.dumps({"_non_json_text": text}, ensure_ascii=False, indent=2)


def summarise(ex: Exchange) -> Dict[str, Any]:
    """Build one summary entry for S1-summary.json."""
    status_label = {"sent": "sent", "skipped": "skipped", "manual": "not testable"}[ex.kind]
    entry: Dict[str, Any] = {"case": ex.case, "status": status_label, "note": ex.note}
    if ex.kind != "sent":
        return entry
    data = parse_object(ex.response_text)
    entry.update(
        {
            "http_status": ex.status,
            "latency_ms": None if ex.latency_ms is None else round(ex.latency_ms, 1),
            "ft_state_hex": format_state(data.get("ftState")),
            "receipt_identification": data.get("ftReceiptIdentification"),
            "qr_signature_present": has_qr_signature(data),
            "error": ex.error,
        }
    )
    return entry


class Capture:
    """Runs the S1 steps, keeps every exchange and writes the redacted results."""

    def __init__(
        self,
        creds: Credentials,
        base_url: str,
        out_dir: Path,
        dry_run: bool,
        include_yearly: bool,
        include_stop: bool,
    ) -> None:
        self.creds = creds
        self.base_url = base_url.rstrip("/")
        self.out_dir = out_dir
        self.dry_run = dry_run
        self.include_yearly = include_yearly
        self.include_stop = include_stop
        self.redact = Redactor(creds.secret_pairs())
        self.exchanges: List[Exchange] = []
        self.by_case: Dict[str, Exchange] = {}
        self.references: Dict[str, str] = {}

    # Output helpers

    def _emit(self, text: str) -> None:
        """Print a line with every secret redacted."""
        print(self.redact(text), flush=True)

    def _write(self, path: Path, text: str) -> None:
        """Write a file with every secret redacted."""
        path.write_text(self.redact(text) + "\n", encoding="utf-8")

    def _record(self, ex: Exchange) -> None:
        """Keep an exchange for saving and lookup by case."""
        self.exchanges.append(ex)
        if ex.kind == "sent":
            self.by_case[ex.case] = ex

    def _emit_planned(self, ex: Exchange) -> None:
        """Dry-run output: show the request that would be sent, without headers or secrets."""
        self._emit(f"[dry-run] {ex.case}: POST {self.base_url}{ex.path} {ex.note}".rstrip())
        if ex.body_bytes:
            pretty = json.dumps(json.loads(ex.body_bytes.decode("utf-8")), ensure_ascii=False, indent=2)
            self._emit(pretty)

    # Sending

    def _send(
        self, case: str, path: str, body_bytes: bytes, operation_id: Optional[str] = None, note: str = ""
    ) -> Exchange:
        """Send one POST, or only print it in dry-run mode.

        The cloud rejects every call without x-operation-id (echo and journal included), so a fresh one is set when none is given.
        """
        if operation_id is None:
            operation_id = str(uuid.uuid4())
        headers = build_headers(self.creds, operation_id)
        ex = Exchange(
            case=case,
            kind="sent",
            path=path,
            headers=headers,
            body_bytes=body_bytes,
            operation_id=operation_id,
            note=note,
        )
        self._record(ex)
        if self.dry_run:
            ex.note = f"{note} (dry run, not sent)".strip()
            self._emit_planned(ex)
            return ex
        ex.status, ex.response_text, ex.latency_ms, ex.error = http_post(
            self.base_url + path, headers, body_bytes
        )
        suffix = f" error {ex.error}" if ex.error else ""
        self._emit(f"{case}: HTTP {ex.status} in {ex.latency_ms:.0f} ms{suffix}")
        return ex

    def _skip(self, case: str, reason: str) -> Exchange:
        """Record a step that was not sent."""
        ex = Exchange(case=case, kind="skipped", note=reason)
        self._record(ex)
        self._emit(f"{case}: skipped ({reason})")
        return ex

    def receipt(
        self,
        case: str,
        fixture: str,
        *,
        reference: Optional[str] = None,
        moment: Optional[str] = None,
        previous_case: Optional[str] = None,
        note: str = "",
    ) -> Exchange:
        """Build a receipt from a fixture with fresh identifiers and send it with a new operation id."""
        reference = reference or str(uuid.uuid4())
        self.references[case] = reference
        previous = self.references[previous_case] if previous_case else None
        moment_text = moment or iso_utc(utc_now())
        try:
            body = fill_identifiers(load_fixture(fixture), self.creds, reference, moment_text, previous)
        except SkipReceipt as exc:
            return self._skip(case, str(exc))
        return self._send(
            case, RECEIPT_PATH, encode_body(body), operation_id=str(uuid.uuid4()), note=note
        )

    # Steps

    def step_echo(self) -> bool:
        """Step 1: echo. Returns False when the echo fails (the run stops)."""
        ex = self._send(
            "echo", ECHO_PATH, encode_body({"Message": "Hello fiskaltrust!"}), note="connectivity and auth"
        )
        return self.dry_run or ex.status is not None and 200 <= ex.status < 300

    def step_receipts(self, include_yearly: bool) -> None:
        """Step 2: send the request fixtures in fixed order."""
        for case, fixture, previous in RECEIPT_SEQUENCE:
            self.receipt(case, fixture, previous_case=previous)
        if include_yearly:
            self.receipt("yearly", "yearly", note="queue 2")

    def step_replay(self) -> None:
        """Step 3: replay the sale with the same operation id, once identical and once changed."""
        sale = self.by_case.get("sale")
        if sale is None or sale.body_bytes is None:
            self._skip("replay-200", "no sale sent")
            return
        self._send(
            "replay-200",
            RECEIPT_PATH,
            sale.body_bytes,
            operation_id=sale.operation_id,
            note="same x-operation-id, identical body, expect 2xx",
        )
        changed = json.loads(sale.body_bytes.decode("utf-8"))
        changed["cbChargeItems"][0]["Description"] = "Kugelschreiber rot"
        self._send(
            "conflict-409",
            RECEIPT_PATH,
            encode_body(changed),
            operation_id=sale.operation_id,
            note="same x-operation-id, changed body, expect 409 (unconfirmed)",
        )

    def step_lookup(self) -> None:
        """Step 4: lookup flag 0x8000 for a known and an unknown cbReceiptReference."""
        self.receipt(
            "lookup-found",
            "lookup-found",
            reference=self.references.get("sale"),
            note="lookup flag 0x8000, existing sale",
        )
        self.receipt("lookup-not-found", "lookup-not-found", note="lookup flag 0x8000, unknown reference")

    def step_late_signing(self) -> None:
        """Step 5: late flag 0x0001 with a moment 10 minutes in the past."""
        past = iso_utc(utc_now() - timedelta(minutes=10))
        self.receipt("late-sale", "late-sale", moment=past, note="late flag 0x0001, moment 10 min ago")

    def step_journals(self) -> None:
        """Step 6: the status journal and the DEP-7 export for today (UTC day start to now)."""
        status_body = {
            "ftJournalType": JOURNAL_STATUS_TYPE,
            "ftCashBoxID": self.creds.cashbox_id,
            "ftQueueID": self.creds.queue_1,
        }
        self._send("journal-status", JOURNAL_PATH, encode_body(status_body), note="status journal")
        now = utc_now()
        day_start = now.replace(hour=0, minute=0, second=0, microsecond=0)
        dep7_body = dict(status_body)
        dep7_body["ftJournalType"] = JOURNAL_DEP7_TYPE
        dep7_body["From"] = iso_utc(day_start)
        dep7_body["To"] = iso_utc(now)
        ex = self._send("journal-dep7", JOURNAL_PATH, encode_body(dep7_body), note="DEP-7 export, today")
        if ex.status is not None and ex.status >= 500:
            # The sandbox answered 500 on the first run: try a wider range and the other queue to see what it accepts.
            wide = dict(dep7_body)
            wide["From"] = iso_utc(now - timedelta(days=7))
            self._send("journal-dep7-7days", JOURNAL_PATH, encode_body(wide), note="DEP-7 export, last 7 days")
            if self.creds.queue_2:
                other = dict(dep7_body)
                other["ftQueueID"] = self.creds.queue_2
                other["From"] = iso_utc(now - timedelta(days=7))
                self._send("journal-dep7-queue2", JOURNAL_PATH, encode_body(other), note="DEP-7 export, queue 2, last 7 days")

    def step_device_failure(self) -> None:
        """Step 7: device failure cannot be forced from the client side."""
        self.exchanges.append(Exchange(case="device-failure", kind="manual", note="not testable"))
        for line in MANUAL_DEVICE_FAILURE_TEXT:
            self._emit(line)

    def step_stop(self) -> None:
        """Last step: the stop receipt ends the queue for good."""
        self.receipt("stop", "stop", note="ends the queue, run last")

    # Run and save

    def run(self, include_yearly: bool, include_stop: bool) -> int:
        """Run all steps and return the process exit code."""
        self._emit(f"S1 capture, base URL {self.base_url}, dry run: {self.dry_run}")
        if not self.step_echo():
            self._finish()
            self._emit("echo failed: stopping. Check the base URL, token and POS system id.")
            return 1
        self.step_receipts(include_yearly)
        self.step_replay()
        self.step_lookup()
        self.step_late_signing()
        self.step_journals()
        self.step_device_failure()
        if include_stop:
            self.step_stop()
        self._finish()
        return 0

    def _save_exchange(self, folder: Path, ex: Exchange) -> None:
        """Save the request as sent and the response, both redacted."""
        if ex.kind != "sent":
            return
        body = json.loads(ex.body_bytes.decode("utf-8")) if ex.body_bytes else None
        request_doc = {"method": "POST", "path": ex.path, "headers": ex.headers, "body": body}
        self._write(folder / f"{ex.case}.request.json", json.dumps(request_doc, ensure_ascii=False, indent=2))
        self._write(folder / f"{ex.case}.response.json", format_response(ex.response_text, ex.error))

    def _finish(self) -> None:
        """Save files and the summary. Nothing is written in dry-run mode."""
        if self.dry_run:
            planned = sum(1 for ex in self.exchanges if ex.kind == "sent")
            self._emit(f"dry run: {planned} requests planned, nothing sent, nothing written")
            return
        folder = self.out_dir / RECORDED_DIRNAME
        folder.mkdir(parents=True, exist_ok=True)
        for ex in self.exchanges:
            self._save_exchange(folder, ex)
        summary = {
            "base_url": self.base_url,
            "finished_utc": iso_utc(utc_now()),
            "entries": [summarise(ex) for ex in self.exchanges],
        }
        self._write(folder / SUMMARY_NAME, json.dumps(summary, ensure_ascii=False, indent=2))
        self._emit(f"saved {len(self.exchanges)} entries to {folder}")


def parse_args(argv: Optional[List[str]]) -> argparse.Namespace:
    """Parse command-line options."""
    parser = argparse.ArgumentParser(description="Spike S1: fiskaltrust CloudCashBox sandbox capture.")
    parser.add_argument("--dry-run", action="store_true", help="print the planned requests, send nothing")
    parser.add_argument("--include-yearly", action="store_true", help="also send the yearly receipt (queue 2)")
    parser.add_argument("--include-stop", action="store_true", help="also send the stop receipt (ends the queue)")
    parser.add_argument("--base-url", default=DEFAULT_BASE_URL, help="PosSystem API v2 base URL")
    parser.add_argument("--out", type=Path, default=FIXTURE_DIR, help="folder that receives recorded/")
    return parser.parse_args(argv)


def main(argv: Optional[List[str]] = None) -> int:
    """Entry point."""
    args = parse_args(argv)
    try:
        creds = load_credentials(os.environ)
    except ConfigError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 2
    capture = Capture(
        creds=creds,
        base_url=args.base_url,
        out_dir=args.out,
        dry_run=args.dry_run,
        include_yearly=args.include_yearly,
        include_stop=args.include_stop,
    )
    return capture.run(args.include_yearly, args.include_stop)


if __name__ == "__main__":
    sys.exit(main())
