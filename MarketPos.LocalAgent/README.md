# MarketPos.LocalAgent

Runs **on the till PC** so Blazor BackOffice (cloud/LAN) can reach printers and POS terminals on the local network/USB stack.

## Endpoints

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/health` | Liveness |
| GET | `/printers` | Windows installed printers |
| POST | `/print/text` | RAW ASCII to printer `{ printerName, text }` |
| POST | `/terminal/ping` | TCP connect to Kaspi/Halyk host `{ host, port }` |

Default URL: `http://127.0.0.1:5179`

## Run

```bash
dotnet run --project MarketPos.LocalAgent
```

Bind only to localhost by default (launchSettings). For another PC in the shop LAN, bind to the till IP and firewall carefully — prefer localhost + browser on same machine, or reverse tunnel later.
