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

1. Development turns on `BackOffice:EnableDevTools` (demo login, demo company, provisioning UI).
   Keep the dev DB connection string out of git:
   `dotnet user-secrets set "BackOffice:DevTenant:ConnectionString" "XpoProvider=MySql;..." --project MarketPos.BackOffice`
2. Open `/office` → «Demo вход» (dev tools) or sign in through the cabinet.
3. LocalAgent: Office → Local Agent → «Создать токен», put `Server:HubUrl` / `Server:Token`
   into the agent's `appsettings.json`, run `dotnet run --project MarketPos.LocalAgent`.

## Auth

- Cabinet (`License.Api` `/cabinet`) POSTs the owner JWT to `/office/auth/handoff`; the web app
  validates it and keeps it in an encrypted cookie (`marketpos.auth`). Old `?token=` links still work
  and are redirected without the token.
- Every page except `/` and `/Error` requires that cookie.
- Company list: `GET /api/backoffice/tenants` (Bearer). Connection string via `…/connection-for-owner` (server-side only).
- `OwnerAuth:JwtSigningKey` must match License.Api. Outside Development the app refuses to start
  with empty / placeholder `OwnerAuth:JwtSigningKey`, `AgentAuth:SigningKey`, `BackOffice:AdminApiKey`.

## LocalAgent (SignalR)

The till's agent connects **outbound** to `/office/hubs/agent` with an agent JWT (`AgentAuth:SigningKey`,
claims: license, device). The server calls it with client results: print, terminal charge/cancel, fiscal.
Agents are tracked in memory — one web instance only (add a backplane before scaling out).
Rotating `AgentAuth:SigningKey` revokes all agent tokens.

## Returns (POS → «Возврат»)

A return is a LogicPOS credit note (type `NC`, Oid `fa924162-…`, created if missing): `DocumentParent` = the sale,
each line has a `fin_documentfinancedetailreference` to it, stock goes back to the sale's warehouse.
Still returnable = sold − non-annulled credit notes per article (same rule as the desktop).
Card sales are refunded on the terminal after the credit note is saved; if the refund fails, the credit note
is annulled (status `A`) and the stock taken out again. Then the OFD return (OperationType 3) and the receipt.

## Shifts (POS → «Смена»)

Shifts are LogicPOS work sessions, so the desktop sees them: a `Day` period (shared by all tills) and one `Terminal`
period per till in `pos_worksessionperiod`. A till is a `pos_configurationplaceterminal` row created per LocalAgent
device (`HardwareId` `WEB-…`), or one shared «Веб-касса (браузер)» without an agent.

- Sales and returns need an open shift of the till and are booked in the same transaction as the document:
  `FINANCE_DOCUMENT` (+ `CASHDRAWER_IN` / `CASHDRAWER_OUT` for cash), like the desktop does.
- A shift longer than 24 hours blocks sales until it is closed (OFD rule).
- Cash in / out → `CASHDRAWER_IN` / `CASHDRAWER_OUT` without a document, sent to the OFD as `MoneyOperation`.
  A withdrawal or a cash refund larger than the cash in the drawer is refused.
- X report: on screen and printed, any time. Close: the cashier enters counted cash; a difference is booked as cash
  in / out (as the desktop does), then `CASHDRAWER_CLOSE`, totals per payment method in `pos_worksessionperiodtotal`,
  the OFD Z report, and the printed Z report.
- The Day period is closed with the last web shift only if the web opened it; a day opened by the desktop is left to it.
- Opening cash is not sent to the OFD (do a «Внесение» if the OFD must see it).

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
