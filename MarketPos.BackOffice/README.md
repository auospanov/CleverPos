# MarketPos.Web (BackOffice + POS)

Blazor Server on **XPO**. One POS MySQL database per company; stores = `fin_warehouse`.

| Path | App |
|------|-----|
| `/office` | BackOffice (articles, stock, documents, …) |
| `/pos` | Web cash register (cart, cash / card / both, stock deduct) |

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

## Selling: quantity, change, held receipts

- Quantity: click it on the receipt line, or type it before the barcode: `3*4600001001`, `0,345*сыр`. Up to three
  decimals. Lowering it needs `TICKETLIST_DELETE`, like removing a line.
- Weighed goods: an article with the unit Kg, G, Lt, Mt, M2, M3 (`cfg_configurationunitmeasure.Acronym`) or
  `UseWeighingBalance` asks for the quantity when added. The unit is saved on the document line, printed, and sent to
  the OFD as its classifier code (kg = 166); other units go as pieces (796). Scales are not read: no weight barcodes yet.
- Cash: «Нал» asks for the sum received (empty = exact) and shows the change; both are saved in `TotalDelivery` /
  `TotalChange`, printed and sent to the OFD. The shift's cash grows by the receipt total only.
- Mixed: «Нал + карта» takes the sum by card or the cash (the other one is counted), charges the card part, then saves.
  If the terminal declines, nothing is saved. The document's `PaymentMethod` is cash; the split is in the shift
  movements, one `FINANCE_DOCUMENT` per method, so reports and the drawer are right on the desktop too. One card only.
- «Отложить» keeps up to 30 receipts in this browser's local storage, per company. They survive a reload and a server
  restart, are visible to every cashier of this till but not to other tills, and are lost if the browser data is
  cleared. Prices are read again on opening; stock is not reserved.

## Returns (POS → «Возврат»)

A return is a LogicPOS credit note (type `NC`, Oid `fa924162-…`, created if missing): `DocumentParent` = the sale,
each line has a `fin_documentfinancedetailreference` to it, stock goes back to the sale's warehouse.
Still returnable = sold − non-annulled credit notes per article (same rule as the desktop).
Card sales are refunded on the terminal after the credit note is saved; if the refund fails, the credit note
is annulled (status `A`) and the stock taken out again. A mixed sale is returned to the card first, up to what it paid,
and the rest in cash; the cashier hands out the cash only after the card refund went through. Then the OFD return (OperationType 3) and the receipt.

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

## Cashiers (PIN login)

After choosing the company the POS asks for a cashier: an active LogicPOS user (`sys_userdetail`) with a PIN.
The PIN is checked the way the desktop stores it (`salt*SHA512`, also plain text and the old `System.Byte[]` salt);
an empty PIN never logs in on the web. `PasswordReset` makes the cashier set a new PIN (4–12 digits) first.
Five wrong PINs lock that user for 5 minutes.

- The cashier is written like the desktop does: `CreatedBy`, `CreatedWhere`, `DocumentCreatorUser` /
  `DocumentStatusUser` on documents, `UserDetail` on work session movements. Printed on the receipt, the cash slip
  and the Z report («Открыл» / «Закрыл»).
- Rights come from the user's LogicPOS profile (`sys_userpermissionprofile`, `Granted`):
  `WORKSESSION_ALL` — shift open / cash in-out / close; `FINANCE_DOCUMENT_CANCEL_DOCUMENT` — returns;
  `TICKETLIST_DELETE` — removing or decreasing receipt lines; `TICKETLIST_CHANGE_PRICE` — discounts above the
  cashier's limit. Selling needs no special right.
  Without the right, a user who has it confirms that one operation with their PIN; the cashier is still recorded
  as the author. The server checks the rights again, not only the UI.
- «Блок» locks the POS; it also locks itself after `BackOffice:CashierIdleLockMinutes` (default 15, 0 = never)
  without activity. Another cashier logging in starts with an empty receipt.
- Dev tools «Demo: войти + товары» creates «Демо кассир» with PIN `1111` and all POS rights, only if the database
  has no user with a PIN.

## Discounts (POS → «%» on a line, «Скидка на чек»)

Percent or a sum in tenge, on a line and / or the whole receipt; the receipt discount is applied after the line ones.

- Up to `BackOffice:CashierDiscountLimitPercent` (default 10) of a line, all discounts together, the cashier decides.
  Above it the cashier needs `TICKETLIST_CHANGE_PRICE` or a supervisor PIN; the approver's code goes to `Notes`.
  0 = every discount needs approval. The limit is one for all companies of the server.
- The receipt discount is spread over the lines to the tiyn. Returns, the OFD (`Discount` of each position) and reports
  therefore use what was really paid for each article. Nothing can become free: a line keeps at least 0.01.
- Saved like on the desktop: `Price` and `TotalGross` before the discount, `TotalDiscount`, `Discount` (percent; the
  line's own on the line, the receipt's on the document).
- Printed under each line and before the total; the X / Z report shows «Дано скидок».

## OFD queue and receipt copies (POS → «Чеки»)

Every web sale and return carries its OFD status as the last `ОФД …` segment of `fin_documentfinancemaster.Notes`
(the web never alters the LogicPOS schema). It is written in the same transaction as the document:
«ожидает» → number, registration number, time and QR link; «удержан» = return with a card part whose refund is not confirmed.

- Not sent (no agent, no answer, OFD error) → the receipt stays in the queue. `FiscalRetryWorker` resends every minute
  and when an agent connects; after a failed attempt the pause grows from 1 minute to about an hour.
- No second receipt: the document number is Webkassa's `ExternalCheckNumber`, a repeat returns the first receipt.
  For the same reason a resend uses only the agent of the first attempt. A new agent token is a new device, so
  receipts already tried through the old one stay waiting for it.
- A return is sent after its sale, with the sale's receipt as `ReturnBasisDetails`.
- «Не в ОФД: N» in the POS header; closing a shift first resends that till's receipts and warns about the rest.
- Not queued: cash in / out and the Z report itself; documents made before the queue have no status and are not sent.
- After a restart the server resends a company's receipts once its POS has been opened (it has no connection before).

## Tests

```powershell
dotnet test MarketPos.Tests
```

- Sales, returns, shifts, cashiers, discounts, mixed payment, held receipts and the OFD queue. Name the project: plain
  `dotnet test` takes the whole desktop solution.
- No MySQL, agent or Webkassa needed: every test gets its own SQLite copy in the temp folder and a fake agent, and removes it afterwards.
- Not covered: the Razor pages, LocalAgent (printing, terminal, Webkassa protocol) and MySQL itself.
- New test: derive from `PosTest` (`Support/PosTest.cs`): a shop with two articles, two cashiers and two tills.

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
