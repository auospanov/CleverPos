# MarketPos.BackOffice

Blazor Server BackOffice on **XPO** (fast path). One POS MySQL database per company; stores = `fin_warehouse`.

## Run

1. Ensure company POS DB exists (same schema as thick client) and set `BackOffice:DevTenant:ConnectionString` in `appsettings.json`.
2. Optional: run `CleverPos.License.Api` and fill `licenses.PosConnectionString` for API resolve.
3. `dotnet run --project MarketPos.BackOffice`

Open `/company` → Use DevTenant → `/articles`, `/customers`, `/stock` (or `/smoke`).

## R1 screens

| Path | Service |
|------|---------|
| `/articles` · `/articles/new` · `/articles/{oid}` | `IArticleAppService` (CRUD) |
| `/customers` | `ICustomerAppService` |
| `/stock` | `IStockAppService` (filter by warehouse) |
| `/documents` · `/documents/{oid}` | `IDocumentAppService` (read-only) |
| `/users` | `IUserAppService` |
| `/settings` | `ICompanySettingsAppService` (`COMPANY_*` prefs) |
| `/reports` | `IReportAppService` (sales by day) |
| `/agent` | `LocalAgentClient` → `MarketPos.LocalAgent` |
| `/provision` | License.Api `POST .../provision` (CREATE DB + schema) |

Run Local Agent on the till: `dotnet run --project MarketPos.LocalAgent` (`http://127.0.0.1:5179`).

Provisioning needs License.Api running, a license Guid in `cleverpos.licenses`, matching `AdminApiKey`, and MySQL admin rights.

## Notes

- `LogicPOS.Data` is .NET Framework 4.8 — this host uses thin XPO entity mappings to the **same tables**.
- Do not let web auto-create schema (`SchemaAlreadyExists`).
- Connection strings for tenants live in License.Api (`PosConnectionString`); browser never receives them (admin key endpoint only).
- Customer `Name` may be SoftVendor-encrypted until decrypt is wired.
