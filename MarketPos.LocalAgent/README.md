# MarketPos.LocalAgent

Runs **on the till PC** and connects **outbound** to MarketPos.Web over SignalR
(`/office/hubs/agent`). The web app calls the agent to print receipts, charge / cancel on the
card terminal and register receipts in Webkassa. No inbound ports are needed in the shop.

## Setup

1. Office → Local Agent → «Создать токен» (company must be selected).
2. Put the shown section into `appsettings.json`:

```json
"Server": {
  "HubUrl": "https://api.dominium.kz/office/hubs/agent",
  "Token": "<agent token>"
}
```

3. Configure `LocalAgent:DefaultPrinter`, `TerminalHost` / `TerminalPort`, `Webkassa`.
4. `dotnet run --project MarketPos.LocalAgent` (or install as a Windows service).

## Server → agent methods

| Method | Purpose |
|--------|---------|
| `Health`, `Printers` | Status, installed printers |
| `PrintText` | Plain text in the printer code page (ESC/POS) |
| `PrintReceipt` | Sale / return receipt laid out by the agent: Cyrillic, cashier, OFD number, QR, cut |
| `TerminalPing` | TCP check of the **configured** terminal |
| `TerminalCharge` / `TerminalCancel` | Card payment / reversal (MVP line protocol `CHARGE|…` → `OK|rrn`) |
| `TerminalRefund` | Refund of an earlier card payment (`REFUND|amount|cur|origRrn|ref` → `OK|rrn`), never simulated |
| `FiscalSale` / `FiscalReturn` | Webkassa check with real positions and payment type |
| `FiscalMoney` | Webkassa `MoneyOperation`: cash deposit (0) / withdrawal (1) |
| `FiscalZReport` | Webkassa `ZReport`: closes the OFD shift |
| `PrintReport` | X / Z report, cash in / out slip (rows laid out by the agent) |

## Webkassa

API v4 (`/api/v4/…`), settings in `LocalAgent:Webkassa`:

| Key | Meaning |
|-----|---------|
| `Enabled` | `false`: receipts are reported as not fiscalized |
| `ApiUrl` | Test host `https://devkkm.webkassa.kz`; the production host comes with the contract |
| `ApiKey` | Integrator key from Webkassa, sent as `x-api-key`. **Required**: without it every call is refused |
| `Login`, `Password`, `CashboxUniqueNumber` | Webkassa user and cash register |

Error 14 (receipt number already registered) comes with the original receipt and counts as success.

## Local diagnostics HTTP (loopback only)

`http://127.0.0.1:5179`: `GET /health`, `GET /printers`, `POST /print/text`, `POST /print/sample?printer=…` (test receipt),
`GET /print/preview` (receipt layout as text, without a printer; `?kind=report` for a Z report), `POST /terminal/ping`.
No CORS, `AllowedHosts` = localhost. Payments and fiscal calls are **not** exposed over HTTP.

`SimulateTerminalSuccess` works only with `ASPNETCORE_ENVIRONMENT=Development`.

## Receipt printer

`LocalAgent:Printing` in `appsettings.json`:

| Key | Default | Meaning |
|-----|---------|---------|
| `Mode` | `escpos` | `escpos` for thermal printers; `text` sends plain lines without control codes |
| `CodePage` | `866` | Code page the text is encoded in (DOS Cyrillic) |
| `EscPosCodeTable` | `17` | `ESC t n` that selects the same page in the printer (PC866 on Epson; check the printer's self-test page) |
| `Width` | `32` | Characters per line: 32 for 58 mm, 48 for 80 mm |
| `Cut`, `PrintQr`, `FeedLines` | `true`, `true`, `4` | Paper cut, OFD QR code, blank lines before the cut |

Kazakh letters missing from CP866 (ә, қ, ө …) are printed as the nearest Russian letter.
If Cyrillic prints as garbage, print the self-test page, find the PC866 table number and set `EscPosCodeTable`;
use `POST /print/sample` to check.
