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
| `PrintText` | RAW ASCII to printer |
| `TerminalPing` | TCP check of the **configured** terminal |
| `TerminalCharge` / `TerminalCancel` | Card payment / reversal (MVP line protocol `CHARGE|…` → `OK|rrn`) |
| `FiscalSale` / `FiscalReturn` | Webkassa check with real positions and payment type |

## Local diagnostics HTTP (loopback only)

`http://127.0.0.1:5179`: `GET /health`, `GET /printers`, `POST /print/text`, `POST /terminal/ping`.
No CORS, `AllowedHosts` = localhost. Payments and fiscal calls are **not** exposed over HTTP.

`SimulateTerminalSuccess` works only with `ASPNETCORE_ENVIRONMENT=Development`.
