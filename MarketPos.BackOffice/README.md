# MarketPos.Web (BackOffice + POS)

Blazor Server on **XPO**. One POS MySQL database per company; stores = `fin_warehouse`.

| Path | App |
|------|-----|
| `/office` | BackOffice (articles, stock, documents, …) |
| `/pos` | Web cash register (cart, cash/card, stock deduct) |

## Run locally

```powershell
dotnet run --project MarketPos.BackOffice
```

Open http://localhost:5270/office and http://localhost:5270/pos.

1. Set `BackOffice:DevTenant:ConnectionString` **or** sign in via cabinet token (`?token=`).
2. Optional LocalAgent on the till: `dotnet run --project MarketPos.LocalAgent` (`http://127.0.0.1:5179`).

## Auth

Cabinet (`License.Api` `/cabinet`) issues owner JWT. Links:

- `/office?token=…`
- `/pos?token=…`

Company list uses `GET /api/backoffice/tenants` (Bearer). Connection string via `…/connection-for-owner` (server-side only).

`OwnerAuth:JwtSigningKey` must match License.Api.

## Deploy

```bash
cd CleverPos.License.Api
bash deploy.sh
```

- API `:5088`, Web `:5090`
- Nginx snippet: `nginx.dominium-cabinet.conf` (`/office`, `/pos`, `/_blazor`, `/_framework`)

## LocalAgent (till PC)

Endpoints: `/health`, `/printers`, `/print/text`, `/terminal/ping`, `/terminal/charge`, `/fiscal/sale`, `/fiscal/return`.

Configure `LocalAgent` in `MarketPos.LocalAgent/appsettings.json` (printer, terminal host/port, Webkassa).
