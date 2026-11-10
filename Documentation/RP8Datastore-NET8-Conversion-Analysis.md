# Retail Pro 8 Datastore → .NET 8 / Fixed PostgreSQL Schema — Analysis

**Status:** Analysis, for review. Decisions recorded 2026-11-04 (Section 0). No code has been written or changed.
**Date:** 2026-11-04
**Source analysed:** `C:\Repositories\FlexQuery Datastore\Source\Retail Pro 8 Datastore` (Delphi, ~10.4k lines of own code, excl. `RDA2_TLB`/`MSXML_TLB`)
**Also inspected:** `C:\Repositories\RP8toPrism\Source\RP8Datastore` (existing .NET 8 RP8 reader), `FlexQuery\...\Heads Up Display` dashboards (consumers of `rp8datastore`)

---

## 0. Decisions (2026-11-04)

| # | Question | Decision | Consequence for this design |
|---|---|---|---|
| D1 | Next products | **Retail Pro 9 and Retail Pro Prism** | The fixed schema must fit RP8, RP9 and Prism. It is **analytics-shaped**: one stock audit (movement ledger) for everything that affects stock, not one table per stock-affecting document type (Section 5). |
| D2 | Database model | **One database per customer, at head office.** Getting store data to head office is left to each product's own replication (RP8 Main polling, RP9 replication, Prism). | No `tenant_id`. Rows are keyed by source system + subsidiary + source key. The datastore does no store-to-head-office replication. |
| D3 | Timestamps | **Local time in the database**, plus a `timestamptz` sibling wherever the source can supply the offset | Each event has `*_local timestamp` (always filled) and `*_tz timestamptz` (nullable). `business_date date` is derived from the local time. Housekeeping columns use local `now()`. |
| D4 | Existing `rp8datastore` dashboards | **Not kept.** Greenfield: a later app will provide dashboards that work across all products. | No compatibility views. The legacy schema is retired, not mirrored. |
| D5 | RDA2 access | **COM interop against the RDA2.dll installed with the customer's RP8.** RDA2.dll is not bundled. | The RP8 agent reuses the RP8toPrism `Rda2` code and its interop assembly. The agent must run x86 on the RP8 head office machine (or one with RP8 mapped and RDA2 registered). |
| D6 | Deployment | **Head office only.** Store-level local consolidation may come later and is not designed for now. | One agent instance per source at head office. The batch contract stays serialisable so a store tier can be added later without redesign. |
| D7 | Inventory history | **A daily snapshot of inventory quantity by product, including price and cost**, to improve average pricing and KPI generation | `stock_snapshot_daily` (Section 5.3): one row per day × store × variant, with qty, cost, retail prices and the day's activity totals. |

### Round 2 (2026-11-04)

| # | Question | Decision | Consequence for this design |
|---|---|---|---|
| D8 | Document data outside the audit trail | **Every transaction document type that feeds the stock audit has its own related tables** for the data that isn't part of the audit trail | Each stock-affecting document type gets a header table and a line table (Section 5.3). `stock_movement` rows link to their document line. |
| D9 | Snapshot retention | **Daily snapshots are kept for a configurable window and deleted once they are older than it. Monthly consolidations are kept permanently.** | Daily partitions are dropped by age. `stock_snapshot_monthly` is built before a month's daily partitions are dropped, and is never pruned. |
| D10 | RP9 / Prism sources | **None of the three products has a stock audit.** The stock audit is a new optimisation for faster reporting. The RP9 agent reads the RP9 Oracle database directly. The Prism agent reads Prism's Oracle **or** MySQL database, whichever the site uses (about 99.9% of the schema is the same in both). | The agents have to **derive** the stock audit from documents themselves. One Prism agent with a database-dialect layer, not two agents. |
| D11 | Cost | **All three products keep cost as average cost if the retailer has configured it that way; otherwise it is last cost or a fixed cost.** The retailer's choice is how they want to see cost. | The datastore records the product's cost **as-is** and never recalculates it. Each subsidiary records its `cost_method`. Movements and snapshots capture the cost at the time. |
| D12 | Advice documents and sub-locations | **POs, TOs and MOs are advice documents and don't affect stock.** Movement Notes move stock between sub-locations, which isn't a common feature and isn't needed for reporting now. | POs, TOs and MOs (and SOs) go to the order tables only. Movement Notes, MOs and SubLocs are **out of scope** for v1. |
| D13 | End of day and late data | **The end-of-day time is set by the user.** Polling must be defensive: several passes per day so as much as possible is processed. **Data that arrives on a later day affects master stock on the day it is received, not the day it was made.** This is true of all three products. | Every movement carries two dates: `business_date` (when the document was made) and `stock_date` (when it reached head office stock). The snapshot and its stock activity use `stock_date`; sales reporting uses `business_date`. Past snapshots are never rewritten. |
| D14 | Agent code sharing | **Agents won't share code.** Each product's schema differs, and each agent transforms its product's data into the same canonical form. **The PG schema must also hold what report SQL used to work out.** | Only Contracts and Loader are shared. Derived values are calculated once and stored (Section 5.4). The RP8 agent copies whatever it needs from RP8toPrism's `Rda2` code. |
| D15 | Passwords | **No hard-coded passwords.** The old ones existed to make write access hard to get, as protection against piracy. That protection needs a modern replacement. | Section 4.3: separate database roles, per-install generated or integrated authentication, secrets protected by the OS, and licence enforcement in the agent. |

### Round 3 (2026-11-04)

| # | Question | Decision | Consequence for this design |
|---|---|---|---|
| D16 | Purpose of the schema | **The PG schema will also be the native schema of a planned internal PoS application.** The product sources fill a subset of it. Some lookups may need to be maintained in PG when a product doesn't have them, or when it would help to. | The schema is an **operational model that is also fast for analytics**, not only a reporting store. Native PoS rows use `source_system = 'NATIVE'`. Lookups are owned in PG, with mapping tables from each product's codes (Section 5.2). Every table has to make sense for a PoS writing to it directly. |
| D17 | Identifiers | **Every unique identifier is a string type in PG**, so it exports to Excel correctly. This includes numeric-looking codes such as **UPC**, which Excel also truncates on export. | All key, foreign-key, SID, document-number and code columns (UPC/EAN, ALU, item numbers and similar) are `varchar`, including generated primary keys (Section 5.1). Only measures stay numeric. |
| D18 | Styles | **Style SID** identifies a style in RP8, RP9 and Prism. Prism has fuller style information. | `product.source_key` = Style SID. The Prism-only style attributes are nullable columns, or `extra` until they are confirmed as common. |
| D19 | Document dates | Each product records a **document date**, a **date received from polling** (field name to be confirmed), and a **modified date**. The modified date is used for partial polling. | `stock_date` comes from the received-from-polling date (D13). Agent watermarks use the modified date. The first-seen time is only a fallback. |
| D20 | Cost columns | All three products have: cost (unchanged, last received or average, as configured), a last cost, a supplier cost, and a foreign currency cost. | Variants, movements and snapshots record `cost`, `last_cost`, `supplier_cost`, `fc_cost` and `fc_currency` as the product holds them. The cost method is recorded where the product exposes it (`company.cost_method`). |
| D21 | Snapshot window | **13 months by default**, so a full year can be compared day by day | Retention default is 13 months (D9). It can be changed. |
| D22 | Legacy Delphi datastore | **End of life and retired.** It's a different product. | No parallel running, no reconciliation with it and no password rotation. It is only a reference for RP8 field behaviour. |
| D23 | PG host environment | **Usually Windows.** No other environments are known yet. | Windows integrated authentication (SSPI) is the default for the service's write access. A per-install DPAPI-protected password is kept only as a fallback (4.3). |
| D24 | Stock audit as a reporting source | **The stock audit is multi-purpose.** With good indexes and the right columns, it gives fast summary reports and reduces the use of the relational tables. | `stock_movement` is a wide table with no joins needed. It copies in grouping keys, codes and sales/cost measures as they were at the time. It is partitioned and indexed for summary queries (5.3). Document tables keep only the detail summaries don't need. |
| D25 | Identifier rule (refines D17) | **Identifiers held as `bigint` (or larger) numbers, which Excel can truncate, are stored as strings. `smallint`/`int` identifiers are fine as integers.** | Text: SIDs (RP9 `NUMBER(19)`), UPC (RP9 `NUMBER(18)`), generated keys (ULID), alphanumeric codes, and anything with leading zeros. Integer: store numbers, subsidiary numbers, price levels, tax codes and other small codes (RP9 `NUMBER(5)`). Document numbers up to 10 digits (`NUMBER(10)`) cannot be truncated by Excel, so they can be `bigint`. Text is still allowed if a product's numbers are alphanumeric (e.g. RP9 `PO_NO`, `SO_NO`, `TO_NO` are `NVARCHAR2`). |
| D26 | Style data | **A style table is needed.** Its fields may be left unpopulated, for flexibility. Style data is **joined from the style table, not copied into transactions**. | `product` (style) is a full table with nullable columns, including Prism's fuller style fields. `stock_movement` carries only `product_id` (the style key), not style attributes. |
| D27 | Fiscal calendar | The products may have a fiscal calendar, but **assume it will not be migrated.** If a PG lookup table holds fiscal calendar fields, it is **joined by date** when needed. | A PG-owned `fiscal_calendar` table (date → fiscal year/period/week, per calendar) is joined on `business_date` / `stock_date`. **No fiscal columns are stored on the stock audit.** |
| D28 | RP9 arrival date | **RP9 `CMS_POST_DATE` is the date a document arrived at head office.** | The RP9 agent maps `CMS_POST_DATE` → `source_received_local` → `stock_date` (D13). |
| D29 | Cost method values | RP9 sets the cost method **per subsidiary** in *Local Preferences → Purchasing → General → "Use Inventory Costing Method"*. The options are **Undefined, Average, Overwrite, Leave**. | The `cost_method` lookup is seeded with `UNDEFINED`, `AVERAGE`, `OVERWRITE` (last received cost replaces cost) and `LEAVE` (cost unchanged). These are mapped from each product. `company.cost_method` is read from the product's preference. |
| D30 | Movement Notes / Orders | **Confirmed: Movement Notes move merchandise between sub-locations within a store, without changing the store's on-hand quantity.** | MN/MO stay out of scope in RP8, RP9 and Prism (D12). |
| D31 | Slip verification | **Verification dates may be missing**, because resolving transfers can be automatic or not done at all. | Verification is **not** used for stock timing. Both `TRANSFER_OUT` and `TRANSFER_IN` take the slip's `stock_date`. `VERIF_DATE` and `VERIFIED` are kept on `transfer_document` for information only. |
| D32 | RP9 `HIST_TRAIL` / `COST_TRAIL` | **Ignore them.** They belong to the monthly audit process, which has never worked reliably in practice. | No backfill from them. If a history backfill is wanted, the only option is working backwards from the current position through movements, and it is flagged as an estimate (5.3). |
| D33 | RP9 style definition | RP9's Merchandise preferences set **Style Definition = Desc1**: items with the same Description 1 form a style. Style SID generation is "System". | The RP9 agent takes the Style SID as given (D18). The style's description comes from the style-defining field, whichever field the preference names, not hard-coded to Desc1. |
| D34 | Cost/price adjustments and stock value (closes O19) | **Stock is valued with the cost field in the daily snapshot, however the retailer has that cost set up.** That is how the retailer values their stock. | Cost and price adjustments and markdowns create **no** stock movement. They are recorded in `adjustment_document` / `_line` (and markdown documents) for reference. Stock value = snapshot `on_hand_qty` × snapshot `unit_cost`. Each movement still carries its own cost at the time, for COGS and margin on that transaction. |
| D35 | Other products and schemas | **Other products may be stored in their own PG schema**, e.g. a Shopify schema. | Schema layout: `fq` (core canonical), `fq_sync` (control), `fq_stage` (loader staging), and **one schema per product** where needed (e.g. `shopify`). A product schema may reference `fq` ids; `fq` never references a product schema, which keeps it product-neutral. `source_system` is a lookup table, not an enum, so adding a product needs no change to `fq`. |
| D36 | Schema review (O16) | The v0 DDL draft is the way to review and approve the native-PoS split. Changes are easier now than later. | Draft: `Documentation\Schema\intuiforge_v0_draft.sql` (+ `intuiforge_v0_roles.sql`), updated for D37–D52. Items from the O16 v0 list are tagged `[PoS v0]` in the DDL; replication items (O22) are tagged `[Repl v0]`. |
| D37 | Names | Analytics product = **IntuiMetra**; future PoS = **IntuiPOS**; company = **IntuiForge**. | Proposed (not yet applied): database `intuiforge`; schemas `core`, `metra`, `pos`, `intuipay`, `sync`, `stage`, and `src_rp8` / `src_rp9` / `src_prism` / `src_shopify` for external sources (mappings, extras, optional raw landing data). `core` refers to nothing outside itself; every other schema may refer to `core`; product schemas don't refer to each other. |
| D38 | Tier topology | **IntuiPay and IntuiPOS are standalone workstation installs (VistaDB) that replicate to Postgres, with an optional tier above: the POA (Point of Authority).** The POA changes global settings, which flow down to the store-level Postgres and the workstation VistaDB. | The same tiers as the IntuiPay Location Server spec (`project-hermes\Design\IntuiPay-Location-Replication-Spec-rev2.md`): **Client** (VistaDB) → **Location Server** (Postgres, exactly one per location) → **POA** (Postgres, optional). Replication is service-to-service with a single writer per record, not Postgres-native. The `intuiforge` database exists at both Postgres tiers with the same schema. |
| D39 | Where the analytics agent runs | **The IntuiMetra agent runs at the POA**, the stock control master: the equivalent of the RP8/RP9 Main. | *Extended by D42:* the agent runs at the POA, and optionally at Locations too. Source-product data (RP8/RP9/Prism) never replicates between tiers. "Head office" (D2/D6) means the POA, or the Location Server when there is no POA. |
| D40 | Ownership categories in `core` (proposed) | Apply the IntuiPay spec's three categories to `core`. | **Global** (edited at the POA, flows down): lookups, categories, styles/variants/prices, vendors, tax, tenders, company. **Location** (edited at the Location Server until a POA attaches, then at the POA; flows down): store, workstation, document sequences, location settings. **Client** (created on the lane, flows up): native IntuiPOS documents, lines, tenders, movements and IntuiPay payments. **Source** (agent-loaded at the top tier, never replicated): everything with `source_system` RP8/RP9/PRISM/…. As in the IntuiPay spec, Location- and Client-category rows carry `location_uid`; global rows don't. Rows created at a lane get ULID keys there, so tiers never collide (D17). |
| D41 | Native stock date | Follows D13: stock counts on the day data reaches the stock control master. | For IntuiPOS documents, `stock_date` = the date the document arrives at the tier doing the reporting. That is the POA for enterprise figures, and the Location Server (effectively the same day) for local figures. At the POA this mirrors RP9 `CMS_POST_DATE`. |
| D42 | IntuiMetra data is not replicated | **IntuiMetra's data is already held in the supported product, so IntuiMetra does not replicate it. The one exception is IntuiPOS**, whose data has no other home. | Each tier's agent reads **its own** local source product: the store's Retail Pro / Prism at a Location, the Main / POA install at the POA. It loads that tier's `core` + `metra`. Transformed source data, snapshots and aggregates never move between tiers. IntuiPOS documents replicate up as Client-category data (D40), so the POA sees them without an agent. The **Source** category in D40 therefore means "loaded locally at any tier with an agent, never replicated". |
| D43 | Location-level IntuiMetra | **The analysis agent can run at Location level as well as at the POA.** IntuiMetra at a Location gives the store manager local, managerial analysis. The POA serves **enterprise-wide** reporting and, where required, **location-only** reporting. | Agent deployment is per tier: POA (enterprise) and optionally each Location (local). The same fixed `core` / `metra` schema at both tiers means **the same dashboard SQL runs at either tier**. At a Location it sees that store's data; at the POA it sees all stores, filterable to one. Snapshots, retention and end-of-day cutoff run per tier. |
| D44 | Dashboards, SQL sources and roles are defined at the POA | **Dashboard definitions and the SQL sources behind them replicate POA → Location**, so dashboards are created, and roles defined, at the POA. | IntuiMetra **definitions** are Global category (D40): dashboards, data-source SQL, roles, and the role → dashboard assignments. They are edited at the POA and flow down. Without a POA, the Location Server owns them, the same handover rule as IntuiPay's Location data. IntuiMetra **data** (D42) is never replicated. So `metra` holds two kinds of table: **definitions** (replicated down) and **data** (local only). |
| D45 | Product as a master field | **The source product is a master field on every data table, so data can be filtered in or out by product.** | Every data table carries `source_system_id NOT NULL`: dimensions, document headers **and** lines/taxes/discounts/tenders, `stock_movement`, `stock_position`, the daily and monthly snapshots, and `metra` data tables. Lines and snapshots currently inherit it through their header or variant, so the column is added to them directly. A report can then include or exclude RP8 / RP9 / Prism / IntuiPOS / Shopify with one predicate and no join, which covers mixed sites (e.g. a store moving from RP9 to Prism, or running IntuiPOS beside Retail Pro). Indexes on the large tables lead with, or include, `source_system_id` where filtering by product is common. The `NATIVE` code becomes **`INTUIPOS`**, so filters read by product name. Lookups and `metra` definitions are product-neutral and don't carry it. Confirmed: "product" here means the source system, not merchandise. |
| D46 | Generic organisation hierarchy | Retail Pro 9 / Prism classify a site as Organisation (the licence holder) / Subsidiary / Store. **IntuiPOS needs Organisation / Brand / Location Type / Location / Client (workstation).** Use that as the generic hierarchy. Every product fills some or all of it, and it gives DevExpress easy summary dashboards at each tier. | Five levels, the same for every product: **`organization` → `brand` → `location_type` → `location` → `workstation`**. Proposed product mapping:<br>• **RP8:** Organisation = the licence holder; Brand = SubId; Location Type = unassigned; Location = store; Workstation = WS number.<br>• **RP9:** Organisation = the licence holder; Brand = Subsidiary (`SBS_NO`); Location Type = `STORE_TYPE_ID` / `STORE_CLASS_ID`; Location = `STORE`; Workstation = `WORKSTATION` / station.<br>• **Prism:** Organisation = tenant / licence holder; Brand = subsidiary; Location Type = store type; Location = store; Workstation = workstation.<br>• **IntuiPOS / IntuiPay:** all five levels natively. The Workstation code is the IntuiPay `ClientID`; Location carries `LocationUID`.<br>• **Shopify:** Organisation = merchant; Brand = shop; Location Type = online / warehouse; Location = Shopify location.<br>**A level a product doesn't have gets an "Unassigned" member**, so every row has a complete path and DevExpress grouping never meets a gap. Effects on the schema: `core.store` becomes `core.location`, `core.company` becomes `core.brand`, and `core.organization` and `core.location_type` are new. Settings Retail Pro holds per subsidiary (cost method, base currency) move to `brand`. End-of-day cutoff and retention move to `location`, with a brand default. The stock audit and snapshots copy `organization_id`, `brand_id`, `location_type_id`, `location_id` and `workstation_id` as at the time (D24), so tier summaries need no joins. The natural key keeps `source_company` (the product's own subsidiary key) unchanged. *Superseded by D47.* |
| D47 | Hierarchy levels (supersedes D46) | A subsidiary can be a country or a franchise chain; country/region belong above it; there is also a corporate entity. Mapping is defined in the analytic agent setup. Levels: **Corporation, Organization, Brand, Country, Region, SubRegion, State/Province, Site Type, Site, Client.** This gives IntuiPOS corporate scope. | **Each level is its own key on the location, not one strict tree.** Ownership levels (Corporation → Organization → Brand) nest. Geography (Country, State/Province) comes from the address. Region/SubRegion are user-defined management areas maintained in PG, and may cross state lines. Site Type is a classification. DevExpress can then drill in any order (e.g. Corporation → Brand → Country → Site, or Country → Brand → Site). The location carries all the keys, and the stock audit and snapshots copy them as at the time (D24). Every level has an "Unassigned" member. **Subsidiary mapping lives in the agent setup** (`src_*`): each product subsidiary maps onto whichever levels it represents (Brand, Country, Organization…), with per-subsidiary settings such as cost method kept on that mapping. **Client/workstation** belongs to documents and the stock audit, not to every location. Naming: one term across products, **Location** (it matches the IntuiPay `LocationUID`) or Site; to confirm. |
| D48 | POA scope is independent of the hierarchy | **A POA is not tied to any one hierarchy level.** It may itself feed a higher tier: e.g. a country POA, a region POA or a brand POA. | Keep two things separate: **the hierarchy** (D47: how data is classified) and **the tier chain** (where data lives and flows). Each POA has a **scope**: a filter over hierarchy keys (e.g. Brand = X; or Country = NZ; or Region = North). It has a **parent tier**, which is optional. POAs can therefore be **stacked**: Location → region POA → country POA → corporate POA. Dashboards and definitions at a POA default to its scope. Definitions keep a single owner: the POA that created them, flowing down within its scope. A higher POA may own definitions for all of its descendants. |
| D49 | A POA is a product master | **A POA is, by necessity, a centralised replicating Retail Pro Prism. The RP8/RP9 equivalent is a MAIN.** A Main can replicate to a corporate level, but it is still a Retail Pro 9 install with its own database. | **Every master tier has its own product database**, already holding everything replicated up to it by the product itself: a Prism POA, or an RP8/RP9 Main, including a corporate Main/POA. In this design, "POA" means the master tier, whichever product it is. **The tier chain (D48) follows the product's own replication topology**; IntuiForge doesn't define it. So an IntuiMetra agent can run at **every** tier (Location, region/country Main or POA, corporate Main or POA) and read its **local** product database. **D42 therefore holds everywhere:** IntuiMetra data is never replicated, because the product has already replicated its source data to each tier. Only IntuiPOS data (which has no product beneath it) uses IntuiForge replication. |
| D50 | IntuiPay / IntuiPOS organisation depth | **IntuiPay and IntuiPOS were designed around limited organisational levels.** They would need to expand only if they reach enterprise-level organisations, which is likely years away, if it happens at all. | IntuiPay and IntuiPOS keep their current model (single POA; Company/Subsidiary → Location → Client). The `core` schema still carries the **full D47 hierarchy** from v0. IntuiPay/IntuiPOS fill only their levels, and the rest default to "Unassigned". Enterprise expansion later becomes a matter of filling in data and adding replication, not a breaking schema change. Stacked IntuiForge tiers (O32) are **deferred**. |
| D51 | Agent setup fills only the gaps | **An analytic agent only needs to define the fields that Retail Pro doesn't, to give correct organisational summaries.** | Each hierarchy level is filled in this order. **First, from the product** wherever it has the level: subsidiary, store, the store address (country, state), store type/class, and regions (RP9 has `REGION`, `RGN_SECTOR`, `RGN_LOCATION`; Prism equivalents to confirm). **Second, from the agent setup**, only for levels the product lacks or doesn't fill (typically Corporation, Organization, Brand, and Site Type or Region where unused). **Otherwise, "Unassigned".** The agent setup also says which level a product subsidiary represents (D47). Setup values are kept in the `src_*` mapping. They are IntuiMetra **definitions**, so they are entered at the POA and flow down (D44), and every tier summarises the same way. |
| D52 | Mapping Retail Pro's own levels | **The agent also maps Retail Pro's existing hierarchy where necessary.** If a subsidiary is a country, the Country field defaults to a settings value; if it's a brand, the Brand field does. **Some levels may end up with duplicate values as a result; a dashboard designer will know this.** | In the agent setup, each Retail Pro level (subsidiary, region/sector, store type/class…) is assigned a **target level**. A setting gives the value to use: by default the RP name or code, which can be overridden (e.g. subsidiary "001" → Country "New Zealand"). One RP level may feed several generic levels (subsidiary → Brand **and** Country). **Levels are independent (D47), so the same value may appear at more than one level** (e.g. Brand = "NZ Stores", Country = "NZ"). This is accepted, not normalised away: there is no cross-level uniqueness check, and dashboard designers choose the levels they group by. |

### Round 7 (2026-11-10)

| # | Question | Decision | Consequence for this design |
|---|---|---|---|
| D53 | Dashboard visibility (O26) | **Keep the FlexQuery360 owner model for maximum flexibility.** No owner = public. An owner can be a **location, a brand, a user or a user group**. This is more granular than a scope flag. Dashboard and SQL parameters need more work to standardise, but SQL can also be filtered by SQL that the AI agent creates dynamically. | `metra.dashboard` and `metra.data_source` carry `owner_type` (`LOCATION` / `BRAND` / `USER` / `GROUP`, NULL = public) plus one typed owner key; a check constraint allows exactly one owner key, or none for public. The `ENTERPRISE`/`LOCATION`/`BOTH` scope proposal is dropped. `metra.can_see(user, owner…)` decides visibility: public, the user's own, the user's groups, the user's home location, or the user's brand (explicit, else the home location's brand); ADMIN sees everything. The standard parameter contract is O33. |
| D54 | Users and administration (O27) | **IntuiMetra maintains its own users.** A user can be a location rather than a person, e.g. `Albany` and `Albany_Manager`. Albany belongs to a **Store** user group, so it sees only dashboards owned by that group. **If a POA exists the POA admin controls the network; otherwise the Location admin. A store is more likely to use the Viewer web app than the main app, and the POA should always have control.** | `metra.app_user` (login, display name, access level, optional home location and brand), `metra.user_group`, `metra.user_group_member`. IntuiMetra users are **not** `core.employee`. Users, groups and memberships are definitions (D44): edited at the POA and replicated down; edited at the Location Server only while it has no POA, and the POA takes over when it attaches (same as the D40 Location category). Supersedes the `role` / `role_dashboard` tables of D44: groups plus ownership replace them. |
| D55 | Location-level data (O28) | **Some RP9 companies deliberately poll other stores' sales down to a store so it can see them. The data is typically store-related, so the Location (store) sees everything in its local database unless a filter is applied.** | No forced "this store only" filter at a Location. Location reports show whatever the local product database holds; a dashboard or data source filters to the home location only when its designer adds that filter (e.g. by the user's `location_id`). Differences from the POA are expected, and D56 shows when each tier last updated. |
| D56 | "As at" time (O29) | **The UI displays it, not the dashboard.** It is easier to read and displays outside a dashboard, e.g. the window title `IntuiMetra V1.0.1.23 (Last Update: 20261110 13:25)`. | The main app and the Viewer read `sync.last_update` (latest `SUCCEEDED` `sync_run` per active agent at that tier) and show it in the window title / header. With more than one source at a tier, the UI shows the oldest. Dashboards need no as-at field. |
| D57 | Prism sale date | **Prism `CREATED_DATETIME` is not the invoice date.** A sale can be started, put on hold and completed hours later; the invoice post date is when it actually happened. Of the stock-affecting documents, only this one differs, and the agent smooths it out. | For Prism `document` rows (sales and returns), the agent maps `invc_post_date` → `occurred_local` / `posted_local`, and `business_date` is derived from it. `created_datetime` (when the sale was started or held) is kept in `extra` for reference only. Vouchers, slips and adjustments keep `created_datetime` as before. Dashboards and macros always filter on `business_date`, so no dashboard needs to know about the difference. |
| D58 | Dynamic date ranges | **The FlexQuery360 `:AUTODATE_RANGE_DASHBOARD` technique carries over. Ranges are full calendar days, not end-of-day cutoffs. The source SQL has no fixed window (the 30-month limit was a workaround for raw Oracle/MySQL): dashboard parameters always set the range, and DevExpress re-runs the SQL when the user changes them. 80/20: the common short ranges must be fast; long ranges ("X years starting Y years ago") are a designer's choice for a dashboard whose audience accepts the wait.** | `metra.period_bounds()` / `period_start()` / `period_end()` accept the 29 FlexQuery360 `DateRange` values unchanged (case-insensitive), with X, Y, week start (Monday/Sunday) and the custom dates. Fixes against the Oracle version: "Last Year" day and week ranges go back **364 days** (same weekdays); month, quarter and year ranges go back one calendar year without the `ADD_MONTHS` month-end quirk. "Undefined Date Range" and unknown values = no date filter. Dashboard pre-processing expands macros before DevExpress runs the SQL, in the existing `column :MACRO` form: `:AUTODATE_RANGE_DASHBOARD` → `BETWEEN metra.period_start(...) AND metra.period_end(...)`; `sm.business_date :AUTODATE_RANGE_STOCKAUDIT` adds `AND sm.stock_date >= metra.period_start(...)` (data arrives on or after its business date, so no rows are lost and earlier partitions are skipped). Verified on PG18 2026-11-10: all 29 values; the stock-audit form skipped 33 of 37 monthly partitions for "Last Month", the plain form scanned all 37. |
| D59 | Time of day | **A time field is needed: the local time matching `business_date`.** | Every document header and `stock_movement` carry `business_time time(0)`, a stored column generated from `occurred_local`, so it always matches the local date-time the business date comes from (for Prism sales, the invoice post time, D57). Dashboards group or filter by hour without casting, and it exports to Excel as a plain time. |
| D60 | Money: the 2 dp rule | **Retail Pro 8 reports round every line value to 2 dp (half up, never down) and sum those for the invoice; RP8 is the master of masters, and converted data had to match its totals. All three agents apply the same rule. Every money field is kept twice: 2 dp and unrounded. Lines carry nett price and tax-inclusive price (`_wt`); tax is found by rounded subtraction, which is how RP8 always matches. Headers stay in their own table and keep the source's subtotals beside the agent's sum of the lines, for reconciliation (e.g. an SAP feed where differences were not tolerated).** | **Lines** (sales, receipts, transfers, adjustments, orders, price changes, `stock_movement`): `line_<field>` = 2 dp (`core.money2_t`, numeric(19,2)), `doc_line_<field>` = unrounded (`core.money_raw_t`). The `line_` prefix keeps line names distinct from header names. **Quantity** follows the same idea: `line_qty` is signed so it can be summed (sales: sold +, returned −), while `doc_line_qty` is the quantity as the document shows it (a return line is usually positive). `stock_movement` keeps `qty` as the stock delta (+ adds stock) and also carries `doc_line_qty`. `line_qty` on a sales line is the **sale quantity, not the inventory delta**; the agent derives the delta from `line_qty`, never from `doc_line_qty`. Effect on stock for a quantity of 1: sale −1 (sales `line_qty` × −1), return +1 (sales `line_qty` × −1), adjustment −1 (its signed change), voucher received +1, transfer out −1, transfer in +1. Rounding is **half away from zero**, so returns round like sales; .NET agents must use `MidpointRounding.AwayFromZero` (the default is banker's). **Tax:** sales tax: `price` given, `tax = round(price × rate)`, `price_wt = price + tax`; VAT/GST: `price_wt` given, `tax = round(price_wt × rate ÷ (1 + rate))`, `price = price_wt − tax`; a discount comes off the regime's base first. A check constraint enforces `line_ext_price + line_ext_tax = line_ext_price_wt` (cost equivalent on receipt lines). **Headers** (sales, receipts, orders; transfers at cost): `subtotal` / `subtotal_wt` from the source, or a copy of the line totals where the source has none; `line_subtotal` / `line_subtotal_wt` = sum of the 2 dp lines; generated `subtotal_diff` / `subtotal_wt_diff`. Header-level amounts sit outside the subtotal: `header_discount` / `_wt` (not spread, or left after spreading, e.g. items at their maximum discount), `total_discount` / `_wt` (Prism supplies it; otherwise the agent adds line and header discounts), `fee` / `_wt`, `shipping` / `_wt` (the agent resolves whether the product's setting includes tax), `freight` / `_wt` on receipts, `total_tax`, `rounding` (cash rounding), `total` / `total_wt`. Verified on PG18 2026-11-10: −0.125 stores as −0.13; VAT, sales-tax and discounted lines pass the check; a line with a 1-cent mismatch is rejected; `subtotal_diff` shows a source/line disagreement. |
| D61 | Custom fields | **Every table gets unused fields so non-Retail Pro systems have breathing space, specifically for custom SQL. The SQL stays standard so one set of dashboards works for all; captions come from pre-processing the dashboard XML, which never overwrites a caption the user already chose. Not every field needs a caption, which keeps the overhead down.** | `custom_text1`–`5` (varchar(100)), `custom_num1`–`5` (numeric(19,4)) and `custom_date1`–`3` on the dimensions (location, employee, vendor, customer, product, product_variant), every document header and line, `stock_movement` and both snapshots (partitions inherit them). Small lookups are left out. `extra jsonb` stays for anything else. Agents copy line values into `stock_movement` so summaries need no join. `metra.custom_field_label` (table, column, optional source product, caption, description for the AI agent) is optional: a field with no row and no dashboard caption shows its column name. No `AS` aliases in shared SQL. Verified on PG18 2026-11-10. |
| D62 | Cloud tier and data separation | **If this database supplies a cloud database, use one Postgres server with a named database per customer. Keeping owners and source products to their own data within a customer is mostly a matter of design: fields can be excluded in the SQL or on a dashboard, and custom views (including the dashboard) have granular ownership. RP8 has no subsidiary, but companies running several RP8 mains effectively had what became RP9/Prism subsidiaries, so the RP8 agent on each main is given a subsidiary number and name.** | **Between customers:** a named database per customer (e.g. `intuiforge_<customer>`) on a shared Postgres server, same schema in each; more servers as numbers grow. No `tenant_id` (D2 stands). Gives full separation, per-customer backup, restore, region and deletion. **Within a customer:** dashboard ownership (D53) plus standard SQL design are the main control; row-scoping values such as the user's home location are set by the server, never by the browser. **Row-level security is opt-in per customer**, for customers whose users may run their own or AI-generated SQL: a scope table (user/group → locations, brands, source products) and Postgres policies on `location_id`, `brand_id`, `source_system_id`; the app connects with a role that cannot bypass them and sets the current IntuiMetra user per request. **RP8 subsidiary:** one RP8 agent per main; its setup holds the subsidiary number and name, which become the source company and feed the D51–D52 hierarchy mapping, so RP8 data looks like RP9/Prism data. **Exception to D42:** the cloud copy is a new tier fed one-way from the customer's top tier (using `change_seq`); its replication design is still to do. |

---

## 1. Summary

1. **You need to redesign the tool, not port it.** The Delphi tool has **no fixed schema**. It creates every `RP8*` table at runtime from whatever fields RDA2 reports (`uTableBuilder.PopulateTableOutline` → `IRdaDocument.AllFieldNames`). So the PostgreSQL schema is a raw mirror of RP8, with RP8 field names, RP8 sizes and RP8 identity. A line-by-line conversion would recreate exactly what the new design is meant to replace.
2. **Most of the RP8 extraction work already exists in .NET 8.** `RP8toPrism\Source\RP8Datastore` is a .NET 8 single-file x86 build that has been live-tested against real RP8 installs. Its `Rda2` folder already covers:
   - the RDA2 COM connection;
   - field discovery and value coercion;
   - month-history files;
   - nested line items;
   - tenders (via `IRdaTender` through `CustomInterface`);
   - store and employee data from the Preferences XML.

   It also records RDA2 traps the Delphi code never wrote down. This should become the **RP8 agent's extractor**.
3. **Do not reuse RP8toPrism's sync rules.** It only inserts rows that don't exist yet and never updates them. It assumes posted documents never change, and it adds `Prism_SID` columns. Dashboards need the opposite: items, customers, quantities and SO/PO status change all the time and must be updated.
4. **Target architecture:**
   - **Product agent** (RP8 first; x86 because of RDA2) produces **canonical, versioned batches**.
   - A **product-neutral loader** (AnyCPU) upserts those batches into a **fixed PostgreSQL schema**.
   - Dashboards read the fixed schema, through views where needed.

   The canonical contract is the product. Each agent only translates into it.
5. The legacy code has several real defects (Section 6). They should not be carried over. They also explain why numbers may differ from the old datastore once the new one is running.

---

## 2. What the legacy tool actually does

### 2.1 Shape

| Area | Units | Notes |
|---|---|---|
| Host / UI | `R8DataStore.dpr`, `uFrmDatastore` (1.4k), `Dialogs\*` | VCL tray app, run once at a time via a mutex. A `TTimer` drives the runs. Uses DevExpress/BigBrain/LocOnFly for skinning and translation (`.lng` files ×10 languages). |
| Engine | `Datastore\uDatastore.pas` (3.5k) | One god-class (`TDatastore`) that also reaches into form-owned `TUniTable`s (`frmDatastore.UniTable`, `SubTable1..3`, `TableLastUpdate`). The UI and engine are tightly coupled throughout. |
| RP8 access | `RDA2_TLB`, `RetailPro\uRpro`, `uRproHelper`, `uStoreManager` | RDA2.dll COM (32-bit). Table/subtable name maps. The SID ↔ 16-char "alpha" key codec. Stores come from the Preferences XML. |
| PostgreSQL | `Database\uDatabasePG`, `uTableBuilder`, `uTable`, `uIndices`, `uTableFunctions`, `Dialogs\uFrmPGDatastoreCopy` | Uses Devart UniDAC. DDL is generated from RDA2 metadata, indexes are hard-coded, and `TUniLoader` does bulk loads. |
| Daily qty | `DeltaQty\uDsDailyQuantityProcessor`, `uDmDeltaQty` | Daily inventory snapshot into `dsInvnDailyQty`. (`RetailPro\uDeltaQtyUpdater` + `RP8DeltaQty` is a **stub** and does nothing.) |
| Config / CLI | `Settings\uSettings` (INI), `Startup\uCommandLine` | Command-line switches: `-build`, `-update [days]`, `-loc`, `-ini`, `-maint`, `-rebuildmonth MM-YYYY [area]`, `-dailyqty` |
| Logging / licensing | `Log\*`, `Licensing\*`, `udsLicenseCheck` | Writes to a `DatastoreLog` table, a file and an event log. Licensing is a single-sub or multi-sub edition (`.vlf`). |

### 2.2 Run flow (`TDatastore.Run`)

1. Connect RDA2 (`Connect(path, workstation)`).
2. **Build**:
   - Create any missing tables: 17 top-level and 11 nested, plus `Stores`, `RP8Employees`, `RP8InventoryQtys`, `RP8InventoryPriceLevels`, `RP8InvoiceTenders`, `RP8DeltaQty`, `LastUpdate`, `DatastoreLog` and `DatastoreCommon`.
   - Create the indexes.
   - In Rebuild mode, clear the selected areas for the current SubId.
3. **Update**:
   - Load the Preferences data (stores and employees).
   - Then, for each enabled area, run `UpdateTable`:
     - Tables with month history (Invoices `SA`, Memos `ME`, Former Vouchers `RC`, Slips `TR`, Mov Notes `MN`) walk year/month from (today − DaysToUpdate). A full rebuild starts from 1980.
     - Every other table reads its single file.
   - For each document:
     - write the header row;
     - write the nested line items (`DocRef` + `SubDocSeqNum`);
     - for Inventory, also write price levels and per-store quantities;
     - for Invoices, also write tenders.
4. Optional steps: the delta-qty stub, DB maintenance (vacuum/analyse), `LastRun.txt`, and a summary log.

### 2.3 Two write modes

- **Rebuild** builds pipe-delimited, quoted text rows in memory and bulk-loads them per month or per cutoff through `TUniLoader`.
- **Update** does one row at a time. For each row it runs a `TDataSet.Locate` to check for an existing row, then `Insert`/`Edit` + `Post`, all inside one long transaction per table.

### 2.4 Row identity

Every RP8 table is keyed by **`(SubId, Filename, DocSeqNum)`**, where `DocSeqNum` is the record's **ordinal position while scanning the `.Dat` file**. `RecordExists` adds the document SID/number/date to the match. Line items key on the parent's `DocSeqNum` + `SubDocSeqNum` (position within the parent).

- This breaks if RP8 purges or compacts a file: positions shift and rows get matched to the wrong record.
- Inventory's primary key is `(subid, DocSeqNum)` **with no filename**.

### 2.5 Type mapping (`TDatabasePG.GetFieldTypeString`)

| RDA2 type | PG type | Note |
|---|---|---|
| 1 string | `varchar(n)` | Size comes from RDA2, except ~20 hard-coded overrides (desc1–4=30, dcs=9, upc=18, vendorcode=6, …) |
| 2 integer | `bigint` | Any field whose name contains `sid` is forced to bigint, and a `<name>_alpha` varchar is added |
| 3 double | **`real` (float4)** | **Money and quantities lose precision.** Dashboard sums drift. |
| 4 date / 7 datetime | `timestamp` | No time zone |
| 5 bool | `boolean` | |
| 6 enum | `varchar(20)` | Stores the enum's **display text** |

Every table also gets `riqlastedit timestamptz`.

### 2.6 Consumers

The Heads Up Display dashboards (`FlexQuery\...\Collections\Inventory\Chart-Dept.xml`) query **views** in the `rp8datastore` schema (e.g. `InventoryValuation` → `dept`, `storename`, `invn_ext_cost`), not the raw tables. Per decision D4 these are **not** carried forward. They are still useful as a checklist of measures the new dashboards will need: department/store valuation at cost and at retail.

---

## 3. What to reuse, rewrite, or drop

| Legacy piece | Fate | Why |
|---|---|---|
| RDA2 COM access, history months, nested docs, tenders, Preferences XML | **Reuse from RP8toPrism** (`Rda2Connection`, `Rda2TableReader`, `TenderReader`, `Rda2FieldInfo` size overrides) | Already .NET 8 x86 and live-tested. It also records traps the Delphi code doesn't: `SetMonthYear` must be called **before** `Open`; the Preferences store list includes reserved entries (`-2`, `252`, `254`) and its `NUMBER_OF_STORES` is wrong; tenders are only reachable through `CustomInterface`. |
| SID ↔ alpha key codec (`uRproHelper`) | Port (≈20 lines) | Needed to show alpha SIDs and match against RP8 UI values. Lives in the RP8 agent only, not the canonical schema. |
| Table/area catalogue (`uRpro`, the area flags in `uSettings`) | Port as agent configuration | Which areas to extract, and the history-file prefixes as a fallback to the runtime `History != null` check. |
| `RecordExists` key choices (DocSID+DocDate, PONumber+PODate, SONum+store+date, TONumber+from+date, MN/MO number+store+date) | **Keep the business keys, drop `Filename+DocSeqNum`** | These become the agent's `source_key`. RP8toPrism found the same thing independently: PO/SO/TO numbers are only unique per store. |
| Dynamic DDL (`uTableBuilder`, `TTableOutline`) | **Drop** | Replaced by the fixed schema plus versioned migrations. |
| UniDAC/TDataSet row-by-row writes, TUniLoader text pipeline | **Drop** | Replaced by Npgsql binary `COPY` into staging, then a set-based `INSERT … ON CONFLICT DO UPDATE`. |
| Hard-coded index list (`uIndices`) | Drop | The fixed schema declares its own keys and indexes in migrations. |
| `LastUpdate` table | Replace | Use a per-(agent, tenant, entity) watermark and a run log (Section 5.4). |
| Daily qty snapshot | Redesign | Replaced by `stock_snapshot_daily`: qty plus cost and price, written for every stocked item every day (D7, Section 5.3; fixes defect 6.5). |
| VCL UI, tray, skins, LocOnFly translations, `.vlf` licensing | Drop / replace | Use a Windows Service or a scheduled console app for the agent, plus a small WinForms/DevExpress config tool if needed. Move licensing to RIQLicensing. |
| `-rebuildmonth` | Keep as a feature | "Re-extract source period X" is useful for any product. The agent re-sends the period and the loader reconciles it. |
| Hard-coded PG credentials (`uFrmDatastore.pas` ~L525/832/883/1005–1036, `Documentation\DBParameters.txt`) | **Drop** | Several superuser and app passwords are committed in source and docs. The new tool uses no hard-coded passwords (4.3). The legacy product is retired (D22). |

---

## 4. Target architecture

```
 ┌──────────────────────── per product, at head office ─────────────────────────┐
 │  RP8 Agent (x86)          RP9 Agent (x64)          Prism Agent (x64)         │
 │   RDA2 COM (installed)     RP9 Oracle (direct)      Prism Oracle | MySQL      │
 │   → transform to canonical  → transform to canonical  → transform to canonical│
 └──────────────┬──────────────────────┬─────────────────────────┬──────────────┘
                │ canonical batches (contract vN)
                ▼
        FlexQuery.Datastore.Loader (AnyCPU)
          validate → COPY to staging → upsert → derive → snapshot / consolidate
                ▼
        PostgreSQL `fq` schema (fixed, migrated)  →  future cross-product dashboards
```

### 4.1 Projects

| Project | Target | Purpose |
|---|---|---|
| `FlexQuery.Datastore.Contracts` | net8.0, AnyCPU | Canonical records (dimensions, documents, movements, positions), `Batch` envelope, contract version, `ISourceAgent`. **Shared by all agents.** |
| `FlexQuery.Datastore.Loader` | net8.0, AnyCPU | Npgsql binary COPY → staging → upsert. Handles cross-product derivations (Section 5.4), the daily snapshot and monthly consolidation, retention, watermarks, the run log and schema migrations (DbUp or EF migrations bundle). **Shared.** |
| `FlexQuery.Datastore.Agent.RP8` | net8.0-windows, **x86** | Reads RP8 through COM interop against the installed RDA2.dll (D5). Code copied from RP8toPrism `Rda2` as needed. Converts RP8 data to canonical. |
| `FlexQuery.Datastore.Agent.RP9` | net8.0, x64 | Reads the RP9 Oracle database directly (D10). Converts RP9 data to canonical, including deriving stock movements from documents. |
| `FlexQuery.Datastore.Agent.Prism` | net8.0, x64 | Reads the Prism database directly. A small dialect layer handles Oracle vs MySQL (connection, SQL syntax, the ~0.1% schema differences). Converts Prism data to canonical, including deriving stock movements. |
| `FlexQuery.Datastore.Host` | net8.0-windows | Windows service: schedule (defensive polling, end-of-day cutoff), config, logging (Serilog), licence check. Hosts one agent plus the loader. The RP8 host is built x86. |

**No shared agent code (D14).** Each product's schema is different, so each agent is independent and only shares the contract. The agent's job is to **homogenise** its data: by the time a batch reaches the loader, a sale, receipt or transfer looks the same whichever product it came from.

**Process boundary.** Head office only (D6). Each host is one process with one agent and the loader library. The contract stays serialisable (NDJSON or Protobuf batches), so a store tier or central ingest endpoint can be added later without redesigning the agents. Nothing is built for that now.

**Data flow (D2).** Each product's own replication brings store data to head office. The agent reads the consolidated head office data, and the loader writes it to the customer's single head office database.

### 4.2 Contract rules

- Every record carries `source_system` (`RP8`, `RP9`, `PRISM`), `source_company` (the subsidiary), `source_key` (stable natural key, as text), `source_modified_local` (plus an optional `source_modified_tz`), and an optional `extra` JSON object for fields that are specific to one product.
- Batches are **idempotent**: replaying a batch produces the same database state.
- Documents travel **as a unit**: header, lines, tenders and the stock movements derived from them, all together. The loader replaces the full line and movement set for each document in the batch, which handles lines deleted in the source.
- **Deletes and voids must be explicit.** For an entity, the agent either sends tombstones or declares a "full snapshot" for a scope (e.g. all RP8 customers for SubId 0). The loader then soft-deletes keys it didn't receive (`is_deleted`, `last_seen_run_id`).
- When a product has a head-office received or posted time for a document, the agent sends it as `source_received_local`. The loader uses it to set `stock_date` (D13, Section 5.3).

### 4.3 Database access and protection (D15)

The legacy approach of hard-coded passwords tried to stop customers (and anyone else) writing to or copying the datastore. A password compiled into the program protects nothing: anyone who has the binary has the password, and once it leaks it can't be changed without a new release. A modern approach needs four parts:

1. **Separate roles with least privilege.**
   - `fq_owner` owns the schema and runs migrations. Only the installer and upgrades use it.
   - `fq_loader` can insert, update and delete in `fq`, but cannot run DDL. Only the datastore service uses it.
   - `fq_reader` can read `fq` (or reporting views) and nothing else. Dashboards, customer report writers and consultants get this role.

   Nobody but the service needs write access, so there is nothing to hide from report users.
2. **No password in the code.**
   - **Default (D23):** Windows integrated authentication (SSPI). Head office PostgreSQL is usually on Windows. The datastore service runs as a dedicated Windows service account, and `pg_hba.conf` (`sspi`) plus a `pg_ident` map tie that account to `fq_loader`. There is no password at all. The installer runs the migrations as the installing administrator, also mapped through SSPI, so it acts as `fq_owner`.
   - **Fallback:** for a site where SSPI isn't possible, the installer generates a long random password per install for `fq_loader` and `fq_owner`. It is stored encrypted with **DPAPI, machine scope**, so only that machine can read it. It is never written in plain text in config files or docs, and it is easy to rotate.
3. **Network restriction.** `pg_hba.conf` only allows `fq_loader` and `fq_owner` to log in from the datastore host. `fq_reader` can connect from the network the dashboards use. TLS is required off-box.
4. **Anti-piracy moves to the licence, not the database.** What's valuable is the agents and the canonical model, not the database file. The host checks an RIQLicensing licence (product, customer, sources, number of subsidiaries) before any agent runs. Unlicensed copies extract nothing. The schema is versioned and owned by `fq_owner`, so it can't be repointed or altered without the installer.

The future native PoS (D16) will need its own write role (`fq_pos`). The loader must never touch rows the PoS owns, and the reverse also holds (5.1).

---

## 5. Fixed schema — first cut

This is a first cut for review, not final. It must fit **RP8, RP9 and Prism** (D1). It is also the **native schema of a planned internal PoS** (D16). The three products fill a subset of it, and the PoS will eventually use all of it. It is not a copy of any product's documents:

- **Everything that changes stock goes into one stock audit table** (`stock_movement`). None of the three products has one (D10); the agents build it from documents. A native PoS would post to it directly when a document is posted.
- **Each stock-affecting document type has its own header and line tables** for the data that isn't part of the audit trail (D8): sales, receipts, transfers, adjustments.
- **Advice documents** (POs, SOs, TOs, pending receipts, ASNs) never move stock (D12). They have their own order tables.
- **Values that report SQL used to work out are calculated once and stored** (D14, Section 5.4).

- **Lookups are owned in PG** (D16) and mapped from each product's codes (5.2).

The check that this is product-neutral is the RP9 and Prism mapping pass (Section 7, step 1). If a product cannot fill a column, the column must be nullable or have a sensible default. A missing column must not force the agent to invent data. The test for the native PoS is different: could a PoS run on these tables without extra tables that duplicate them?

### 5.1 Conventions

- **One database per customer, at head office (D2).** One schema, `fq`. No `tenant_id`.
- **Identifiers that Excel could truncate are strings (D17, D25).** Primary keys, foreign keys, SIDs, UPCs and alphanumeric codes are `varchar` with `COLLATE "C"`. The C collation gives fast byte-wise comparison and avoids locale surprises in joins. **Small identifiers that fit in `smallint`/`int`** (store number, subsidiary number, price level, tax code, reason codes) stay integers, and so do document numbers of up to 10 digits. Measures (money, quantities, rates) are numeric.
  - **Generated primary keys** (`id varchar(26)`) are **ULIDs**: time-ordered, so B-tree inserts stay sequential; generated in the loader or PoS without a database round trip; and alphanumeric. Being alphanumeric matters: a text column of digits only (e.g. an 18–19 digit RP9/Prism SID) is still turned into a number, and loses precision, if a user opens a CSV directly in Excel. Exports must quote or force text for those columns. ULIDs mostly avoid the problem.
  - **Long numeric-looking codes are strings too:** UPC/EAN/GTIN (RP9 holds UPC as `NUMBER(18)`), SIDs, card numbers, and any code that has leading zeros, such as phone numbers and postcodes. As numbers, leading zeros would be lost, and Excel shortens values over 15 digits or shows them in scientific notation on export. **The test: could the value need `bigint` or more, or does it have leading zeros? If so, use text. If it fits `smallint`/`int`, keep the integer.** The agents convert these values to text **before** loading. UPCs that come from the source as numbers are padded back to their standard length (12/13/14 digits) by check-digit rules, so a UPC whose leading zero the source dropped is restored.
  - **Source identifiers are stored exactly as the source gives them, as text.** RP8 SIDs are stored as their decimal string, and the 16-character alpha form goes in a sibling column where it is useful.
- **Natural key** on every sourced table: `(source_system, source_company, source_key)`, unique, all `varchar`.
  - `source_system`: `RP8`, `RP9`, `PRISM`, or **`NATIVE`** for rows the future PoS creates.
  - `source_company`: the subsidiary: the RP8 SubId, the RP9 SBS number, or the Prism subsidiary SID.
- **Ownership by `source_system`.** The loader only inserts, updates or replaces rows for the source system of the batch it is loading. It never touches `NATIVE` rows. The PoS never edits sourced rows; it can only refer to them.
- **Operational columns, for the PoS (D16):**
  - `status` on documents (`DRAFT`, `POSTED`, `VOIDED`; sourced documents arrive as `POSTED` or `VOIDED`);
  - `row_version` for optimistic concurrency;
  - `created_by` and `modified_by` (an employee or system id).

  These are present from v0 so the PoS doesn't force a disruptive migration later.
- Foreign keys use the generated `id`. The loader resolves them from natural keys. If a fact arrives before its dimension row, the loader creates a placeholder dimension row flagged `is_placeholder`, and the real row fills it in later.
- **Money: `numeric(19,4)`. Quantities: `numeric(18,4)`.** Never `real` or `double`.
- **Time (D3):** every event has:
  - `occurred_local timestamp`: local time, always filled. Dashboards use this.
  - `occurred_tz timestamptz`: nullable, filled only when the source gives a real offset. RP8 doesn't; RP9 and Prism may.
  - `business_date date`: the date the document was made.
  - `stock_date date` (movements only): the date the document affected head office stock (D13).
- Housekeeping columns on every table: `source_modified_local`, `first_loaded_local`, `loaded_local` (default `localtimestamp`), `last_run_id`, `is_deleted`, `row_hash`. The loader skips updates where the hash hasn't changed.
- **Signed quantities in the stock audit, from the store's point of view:** positive adds stock, negative removes it.

### 5.2 Dimensions

| Table | Content | RP8 source |
|---|---|---|
| `company` | Subsidiary. Includes `cost_method` (`UNDEFINED` / `AVERAGE` / `OVERWRITE` / `LEAVE`, D29) where the product exposes it (D11, D20), base currency, the end-of-day cutoff time, and the snapshot retention window (default 13 months, D21). | SubId / Pref XML `SBS_NO` |
| `store` | Store code/name/number, active flag | Pref XML `STORES_AND_REGIONS/STORE`, filtered to real stores |
| `employee` | Clerks / associates | Pref XML `CLERK` |
| `vendor` | Vendor code/name | Vendor |
| `product_category` | Hierarchy with `level` (1..n) and `parent_id`. RP8's DCS becomes 3 levels; RP9 and Prism map their own. | Dept |
| `product` | **The style table** (D18, D26), keyed by **Style SID** in all three products. It is a full table of mostly **nullable** columns, so each product fills what it has: style code, description(s), long description, category, vendor, season, brand/trademark, size scale, gender/age, materials and care, images/media refs, dimensions/weights, web/e-commerce flags, UDFs. Prism fills most of it. RP8 and RP9 fill little: RP9 `INVN_STYLE` holds only `STYLE_CODE` and an image, and the rest is taken from the style's items. Reports **join** to it; it is never copied into transactions. | Inventory Style SID |
| `product_variant` | Sellable SKU: UPC/ALU, attribute, size, description, vendor, category, active. Costs as the product holds them (D20): `cost` (per the company's cost method), `last_cost`, `supplier_cost`, `fc_cost` + `fc_currency_id`. | Inventory (`ItemSID`), `fidInvnCost`, `fidVndrListCst`, last/FC cost fields (confirm field IDs) |
| `price_level` / `product_price` | Price per variant × price level (× store, if the source has store-level prices). Includes a tax-inclusive price if supplied. | `fidInvnPrc`, `fidInvnPWT` |
| `customer` | Customer and basic segmentation fields | Customers |
| `tender_type` | Normalised tender (cash, card, gift card, store credit, …) | `IRdaTenderItem.TenderType`, via the mapping table |

#### Lookups maintained in PG (D16)

Lookups are **owned by the `fq` schema**, not copied from any one product. They come with seeded standard values. All lookups share **one** mapping table, `fq.lookup_source_map (lookup_table, source_system, source_company, source_code) → lookup id`, which lets every product's codes resolve to the same values. Because it serves every lookup, it can't have a foreign key to the lookup; the loader validates it. Lookup ids are integers (D25). Agents and the contract always refer to lookups by their stable `code`. The native PoS uses the ids directly.

| Lookup | Why it's owned in PG |
|---|---|
| `movement_type`, `document_type`, `document_status`, `order_type` | Defined by the canonical model; no product holds them. |
| `tender_type`, `card_brand` | Products use different codes. Dashboards need one set. |
| `currency` (+ `exchange_rate` by date, optional) | For foreign currency cost (D20) and future multi-currency PoS |
| `tax_code` / `tax_rate` | Needed by the PoS. Products disagree on structure. |
| `price_level` | Numbered in RP8. Named and structured in RP9/Prism. |
| `reason_code` (return, adjustment, discount, void) | Often free text or product-specific. Analytics needs a controlled list. |
| `cost_method` | D11 / D20 |
| `unit_of_measure`, `size_scale` / `size`, `color` / `attribute` | PoS item maintenance. Products only partly hold these. |
| `region` / `store_group`, `customer_type`, `employee_role` | Grouping for dashboards. Usually missing or inconsistent in the sources. |
| `fiscal_calendar` (one row per calendar per date: fiscal year, period, week, day of week, period start/end, 53-week flag) | Product calendars are not migrated (D27). The calendar is maintained in PG, can be assigned per company, and is joined on date. A default plain calendar-month calendar is seeded. |

**Unmapped codes don't stop a load.** If a source code has no mapping, the loader:
- creates a mapping to an `UNMAPPED` value, keeping the source text;
- loads the row;
- records the code in `sync_error` as maintenance needed.

Once the code is mapped (by SQL now, or a future maintenance screen), a re-map job updates the affected rows. Lookups that would help but that the products don't hold at all (e.g. regions, store groups) are kept by hand in PG. Agents never overwrite them.

### 5.3 Facts

#### The stock audit: `stock_movement`

One row per variant × store × stock effect. **The audit does more than one job (D24).** It is the stock trail. It is also the main source for summary reporting, so it carries every grouping key and measure a summary report usually needs. Most sales, stock-flow, margin, vendor and category summaries then run **on this one table, with no joins** to documents or dimensions. The document tables (D8) keep only what summaries rarely need: free text, addresses, notes, references, terms, freight breakdowns and similar.

Grouping attributes are **copied in as they were at the time of the movement**: the item's category when it was sold, not its category today. That gives correct history, and it is the reason to copy them rather than join.

| Column group | Columns |
|---|---|
| What | `movement_type` (`SALE`, `RETURN`, `RECEIPT`, `VENDOR_RETURN`, `TRANSFER_OUT`, `TRANSFER_IN`, `ADJUSTMENT`, `COUNT_ADJUSTMENT`, `OTHER`), `document_type`, `document_no`, `document_id`, `document_line_id`, `line_no`, `reason_code_id`, `status` (posted/voided) |
| When | `stock_date`, `business_date`, `occurred_local`, `occurred_tz`. Fiscal periods come from joining `fiscal_calendar` on the date (D27); they are not stored here. |
| Where | `company_id`, `store_id`, `store_code`, `region_id`; `counterpart_store_id` (the other side of a transfer, which writes **two rows**) |
| Product (as at the time) | `variant_id`, `product_id` (the style **key only**; style attributes are joined from `product`, D26), `upc`/`alu`, `category_l1_id` … `category_l3_id` (+ codes), `vendor_id`, `vendor_code`, `size`, `attribute` |
| Who | `customer_id`, `employee_id`, `cashier_id`, `vendor_id` (for receipts), `workstation` |
| Quantity | `qty` (signed, + adds stock), `qty_abs`, `doc_line_qty` (as on the document, D60) |
| Cost (D20) | `line_cost`, `line_ext_cost` (the cost per the company's method at the time), `line_ext_last_cost`, `line_ext_supplier_cost`, `line_ext_fc_cost` + `fc_currency_id`. Each has a `doc_line_` unrounded twin (D60) |
| Retail and sales values | `line_orig_price` / `_wt` (before discount), `line_ext_orig_price` / `_wt`, `line_ext_discount` / `_wt`, `line_ext_price` (nett) / `line_ext_price_wt` (tax inclusive), `line_ext_tax`, `line_ext_margin` (nett − ext cost), `price_level_id`, `tax_code_id`, `markdown_flag`. Each money field has a `doc_line_` unrounded twin (D60) |
| Housekeeping | per 5.1 |

Codes (`store_code`, `vendor_code`, category codes) are stored next to the ids **on purpose**. A flat export of the audit to Excel is then readable on its own (D17).

**Indexes and storage for summary speed.**
- **Partition by month on `stock_date`.** Old months become read-only, and dropping or archiving works per partition.
- **BRIN index on `stock_date`** (and on `business_date`): tiny, and ideal for an append-mostly table in date order.
- **B-tree composite indexes** for the common report slices, each leading with the slice and ending with the date:
  - `(store_id, stock_date)`
  - `(variant_id, store_id, stock_date)`: item history, drift checks
  - `(category_l1_id, store_id, stock_date)`
  - `(vendor_id, stock_date)`
  - `(movement_type, stock_date)`
  - `(document_type, document_id)`: drill-through to documents
  - `(customer_id, business_date)`: partial index where `customer_id is not null`
- **`INCLUDE (qty, line_ext_cost, line_ext_price)`** on the busiest slice indexes, so simple totals can be answered from the index alone.
- **Optional summary layer:** daily materialised roll-ups by store × category × movement type, refreshed after each load. They are only worth adding when a dashboard query measurably needs them, because the snapshots (below) already cover stock positions.

**Cost of this choice.** The audit is wide, and the copied attributes take space. That is acceptable for the reporting speed and simplicity it buys. The rule is: copy anything used for grouping or summing, and leave descriptive text in the documents and dimensions.

**`stock_date` rule (D13).** The date is taken from the product's own head office received/posted time if it has one (`source_received_local`). Otherwise it is the date of the agent run that first loaded the document (`first_loaded_local`), compared against the company's end-of-day cutoff. Defensive polling keeps the two close. Once set, `stock_date` **never changes**, so past snapshots stay consistent with the audit trail. This matches how all three products work: late-arriving data changes master stock on the day it is received. **`stock_date` is stored on the document header** and written on first load only. When a document is re-sent, its lines and movements are rebuilt but keep the header's `stock_date`, so a late edit never moves stock to another day.

#### Document tables (D8)

Each stock-affecting document type has its own header and line tables. Every line links to its movement row(s) through `document_line_id`.

| Type | Header | Lines | Non-audit content (examples) |
|---|---|---|---|
| Sales | `sales_document` | `sales_document_line`, plus `sales_tender` | Sale/return/mixed; customer, employee, cashier, workstation; gross, discount, tax, net, item count; line discounts, price level, tax code, non-stock lines (fees, gift cards); tenders with normalised type, amount and card brand |
| Receipts | `receipt_document` | `receipt_document_line` | Vendor, vendor invoice number, PO reference, freight/fees, terms, receipt vs return |
| Transfers | `transfer_document` | `transfer_document_line` | Out store, in store, TO reference, reason, shipped/received status |
| Adjustments | `adjustment_document` | `adjustment_document_line` | Reason, adjustment kind (qty/cost/count), reference, employee |

A sales line with no stock effect (a fee, a non-inventory item) has a line but no movement row. A transfer line has two movement rows. New stock-affecting types (e.g. physical counts in RP9/Prism) are added the same way: a header and line table pair, plus a `movement_type`.

#### Advice documents: `order_document` and `order_document_line` (D12)

POs, SOs, TOs, pending receipts and ASNs never move stock, so they write **no** movement rows.
- **Header:** `order_type` (`PO`, `SALES_ORDER`, `TRANSFER_ORDER`, `PENDING_RECEIPT`, `ASN`), number, store, counterparty (vendor, customer or store), dates, status.
- **Lines:** variant, ordered qty, received/fulfilled qty, outstanding qty, cost/price.

SO deposits are recorded as `sales_tender` rows that point at the order. When stock actually moves, the receipt, slip or sale appears in the stock audit and its own document tables.

#### Stock position and snapshots

**`stock_position`.** The current position per variant × store as the product reports it: on hand, on order, min, max, and the product's current cost and prices.

**`stock_snapshot_daily` (D7, D9).** One row per `snapshot_date` × store × variant, taken at the company's user-defined end-of-day cutoff.

| Column group | Columns |
|---|---|
| Key | `snapshot_date`, `store_id`, `variant_id` (+ `company_id`) |
| Quantity | `on_hand_qty`, `on_order_qty`, `in_transit_qty` (where the source has it) |
| Cost (D20) | `unit_cost` (the product's cost at the cutoff, per the company's `cost_method`), `ext_cost`, `last_cost`, `supplier_cost`, `fc_cost` + `fc_currency_id` |
| Price | `retail_price` (base price level), `retail_price_incl_tax`, `ext_retail`, optional `price_level_prices jsonb` |
| Day activity (movements with `stock_date` = snapshot date) | `sold_qty`, `sold_net`, `sold_cost`, `returned_qty`, `received_qty`, `received_cost`, `transfer_in_qty`, `transfer_out_qty`, `adjusted_qty` |

- **Snapshot time.** At the cutoff, the host runs a final defensive poll. The loader then writes the position as at that moment, plus the day's activity by `stock_date`. Anything that arrives after the cutoff counts towards the next day. Past snapshots are never rewritten.
- **Which rows are written.** A row is written for every variant × store with on hand ≠ 0, on order ≠ 0, or any movement that day. A missing row means zero.
- **Retention (D9).** Daily partitions (one per month) older than the company's window are dropped. The monthly consolidation for a month is built, and checked, **before** its daily partition can be dropped. The window must therefore be at least one full month.

**`stock_snapshot_monthly`: kept permanently.** One row per month × store × variant:
- opening and closing on-hand qty, cost and retail;
- **average** on-hand qty, cost and retail across the month's days, which is the basis for turn and GMROI;
- the month's activity totals;
- days in stock and stock-out days;
- weighted average unit cost and selling price.

What the two snapshot tables enable: average inventory at cost and retail, weighted average selling price and cost, turn, GMROI, weeks of cover, sell-through %, stock-out days, and margin/markdown trends at the price that applied at the time.

**Backfill.** History before the first run can be rebuilt approximately by working backwards from the current position through `stock_movement`, using today's cost and price. This is optional and flagged as an estimate.

**Drift check.** Opening position + the day's movements is compared with closing position for each store and variant. It is a cheap first dashboard and the main data-quality check for every agent's movement derivation.

#### Control tables

`agent`, `sync_run`, `sync_watermark`, `sync_error`, `schema_version`, `snapshot_run`. These replace `LastUpdate`, `DatastoreLog` and `DatastoreCommon`.

### 5.4 Values calculated once and stored (D14)

Report SQL used to work these out against each product. They are now calculated once at load, so every dashboard gets the same answer for every product.

| Value | Calculated by |
|---|---|
| Stock movements derived from documents (type, sign, both sides of a transfer, skipping non-stock lines) | **Agent.** It depends on each product's document rules. |
| Normalised document types, sale/return flags, tender types | Agent |
| Line extended values: gross, discount, net excl/incl tax, tax, ext cost, margin | Agent sends the product's values. The loader checks them and fills in any that are missing using one formula for all products. |
| Cost at the time of each movement (D11) | Agent (the product's cost on the document) |
| `stock_date` | Loader (rule in 5.3) |
| Order outstanding qty and status | Agent, recalculated each time the document is re-sent |
| Daily activity rollups, daily snapshot, monthly consolidation, averages, stock-out days | Loader |
| Document totals (item count, net, tax, tender sum) and the tender-vs-net balance check | Loader |

### 5.5 RP8 → fixed schema mapping

| RP8 area | Target |
|---|---|
| Invoices (`SA*`) + items + tenders | `sales_document` / `sales_document_line` / `sales_tender`, plus `stock_movement` `SALE`/`RETURN` for inventory lines |
| Former Vouchers (`RC*`) + items | `receipt_document` / `_line`, plus `stock_movement` `RECEIPT` or `VENDOR_RETURN` |
| Slips (`TR*`) | `transfer_document` / `_line`, plus `stock_movement` `TRANSFER_OUT` + `TRANSFER_IN` |
| Memos (`ME*`) | `adjustment_document` / `_line`, plus `stock_movement` `ADJUSTMENT` |
| POs, SOs (+ deposits), TOs | `order_document` / `_line` (+ deposits → `sales_tender`) |
| Pending Vouchers, ASN Vouchers | `order_document` `PENDING_RECEIPT` / `ASN` |
| Inventory | `product`, `product_variant`, `product_price`, `stock_position`, and the snapshot input (qty `GetSubDouble(fidQty, store)`, cost `fidInvnCost`, prices `fidInvnPrc`/`fidInvnPWT`) |
| Dept, Vendor, Customers, Pref XML | Dimensions |
| Movement Notes, Movement Orders, SubLoc defs/qtys | **Out of scope for v1** (sub-locations; D12) |

### 5.6 RP8 natural keys

| Entity | `source_key` |
|---|---|
| Customer | `CustSID` |
| Product (style) | Style SID (D18) |
| Product variant | `ItemSID` |
| Category | DCS code |
| Vendor | `VendorCode` |
| Sales / Receipt / Adjustment / Slip | `DocSID` (check whether `DocDate` is also needed, as the legacy code included it) |
| PO | `PONumber|StoreStation|PODate` |
| SO | `SONum|TargetStore|OrderedDate` |
| TO | `TONumber|TransferFrom|TODate` |
| Lines | parent key + line position. (Position is acceptable here because the whole line set is replaced each time.) |

The existing DVS duplicate-SID check should be a prerequisite before the first extraction, as RP8toPrism already requires.

### 5.7 Polling and change detection (RP8 agent)

- **Defensive polling (D13).** The host polls several times during the day, at a configurable interval, and always once just before each company's end-of-day cutoff. It then triggers the snapshot. Polling is cheap when nothing has changed, because of the watermarks below.
- **Documents:** keep a watermark of the highest `DocLastEdit` seen for each table. Then:
  - only open month files from the watermark's month onward, plus a configurable safety overlap (late replication can drop documents into earlier months);
  - only send documents with `DocLastEdit` greater than or equal to (watermark − overlap);
  - advance the watermark **only after the loader commits** (RP8toPrism fixed a real bug of exactly this kind).
- **Master data** with no reliable edit date (Dept, Vendor, Customer): do a full scan and send it as a full snapshot. The loader's `row_hash` turns unchanged rows into no-ops. These can run less often than documents.
- Drop the legacy counting pass that reads the whole table once before processing it. Use `DirectAccess.RecordCount` for progress instead.

### 5.8 v0 DDL draft (D36)

The draft is `Documentation\Schema\intuiforge_v0_draft.sql` (PostgreSQL 15+, database `intuiforge`), with the cluster roles in `intuiforge_v0_roles.sql`. It is installed identically at every Postgres tier (Location Server and POA). Tags: `[PoS v0]` for O16 items, `[Repl v0]` for replication items (O22).

| Area | Tables | Notes |
|---|---|---|
| Schemas | `core`, `metra`, `pos` (empty), `sync`, `stage`, `src_rp8` / `src_rp9` / `src_prism` (created by `core.create_source_schema()`; call it again for `src_shopify`) | `core` refers to nothing outside itself (D35, D37) |
| Types | Domains `id_t` (ULID), `key_t`, `code_t` (text, `COLLATE "C"`), `money_t`, `qty_t`, `rate_t`, `local_ts`; `core.new_id()` | D3, D17, D25 enforced in one place |
| Lookups | `source_system` (RP8, RP9, PRISM, INTUIPOS; D45), `cost_method` (D29), `document_type`, `document_status`, `movement_type`, `tender_type`, `card_brand`, `currency` + `exchange_rate`, `tax_code`, `price_level`, `reason_code`, `unit_of_measure`, `size_scale` + `size_scale_value`, `season`, `customer_type`, `employee_role`, `fiscal_calendar` + `fiscal_calendar_day` | Int ids, `GENERATED BY DEFAULT` so replication can insert the owner's ids. **Id 0 = UNMAPPED/UNASSIGNED** everywhere, so FKs default to 0 |
| Hierarchy (D47) | `corporation` → `organization` → `brand`; `country`, `state_province`; `region` (level 1 Region / 2 SubRegion); `site_type` | Each level is its own key on `location`; all default to 0 = UNASSIGNED |
| Dimensions | `location` (was store + company; carries `location_uid`, every hierarchy key, and the resolved cost method / end-of-day / retention), `workstation` (= IntuiPay ClientID), `employee`, `vendor`, `customer`, `product_category`, `product` (style), `product_variant`, `product_variant_code`, `product_price` | Sourced-row columns, `[PoS v0]` audit columns, `[Repl v0]` `change_seq` |
| Documents | `sales_document` / `_line` / `sales_line_tax` / `sales_line_discount` / `sales_tender`; `receipt_*`; `transfer_*`; `adjustment_*`; `order_*`; `price_change_*`; `document_sequence` | Headers: status, reversal links, `location_uid`, workstation, till/session, frozen `stock_date`, `change_seq`. Lines carry `source_system_id` (D45) |
| Stock (`core`) | `stock_movement` (monthly partitions on `stock_date`; copies all hierarchy keys as at the time; built per tier, not replicated), `stock_position`; `core.ensure_month_partition()` | Indexes per 5.3, plus brand, region and product (`source_system_id`) |
| IntuiMetra (`metra`) | Definitions (replicated down, D44): `app_user`, `user_group`, `user_group_member` (D54); `data_source` (SQL) and `dashboard` (DevExpress layout), each with an owner (D53); `dashboard_data_source`; `metra.can_see()`. Data (local, D42): `stock_snapshot_daily` (monthly partitions), `stock_snapshot_monthly` | Owner: none = public, else one of location / brand / user / group. ADMIN sees all |
| As-at time | `sync.last_update` view (D56) | Last successful run per active agent, for the window title / Viewer header |
| Source schemas | `src_*.lookup_map` (product code → lookup **code**), `src_*.level_map` (agent setup: product level → hierarchy level and value, D51–D52), `src_*.subsidiary_setting` (cost method etc.) | Replace the single `lookup_source_map` |
| Control (`sync`) | `agent` (with tier), `sync_run`, `sync_watermark`, `sync_error`, `snapshot_run` | |
| Replication | `core.change_seq_seq` + `core.bump_change_seq()` trigger on every table with `change_seq` | Same "changes since seq N" pattern as the IntuiPay spec |

Changes from the first draft (D36): renamed `fq*` to `core`/`sync`/`stage`; snapshots moved to `metra`; per-source maps replace `lookup_source_map`; `store` + `company` became `location` + the hierarchy tables; `NATIVE` became `INTUIPOS`; `source_system_id` added to lines, tenders and snapshots; `[Repl v0]` columns added.

---

## 6. Legacy defects (do not port)

| # | Where | Defect | Effect |
|---|---|---|---|
| 6.1 | `uDatastore.pas:2853` | `ClearTable('RP8InventoryItems, iSubId')`: the closing quote is in the wrong place, so the call gets a table name of `RP8InventoryItems, iSubId` and no SubId | `ClearAllTables` fails on items and never clears them for the sub |
| 6.2 | `uDatastore.pas:2750–2753` | `IsModified`: the `LastUpdated` read is commented out and replaced by `now − DaysToUpdate` | Change detection is just a rolling window. Edits older than the window are never picked up, and everything inside it is rewritten on every run. |
| 6.3 | `uDatastore.pas:2554` | The "Undefined" tender row writes `DocSeqNum := i + 1` (the loop counter) instead of `iDocSeqNum`. Its `SubDocSeqNum` is also `i` in update mode but `i+1` in rebuild mode. | Undefined tenders are attached to the wrong document position, and tender line numbers differ depending on which mode wrote them |
| 6.4 | `uDatastore.pas:1180` | The rebuild cutoff flush passes the old field-loop variable `i` as the *month* | Flushes log or save under the wrong month. Also, `m_iBuildMonthYear` is 0 except in BuildMonth mode. |
| 6.5 | `uDsDailyQuantityProcessor` + `uDmDeltaQty` | The snapshot only writes rows for items whose `DocLastEdit` changed. `AutoPrune` then deletes rows older than 365 days. The store query is capped at `storeno` 0–239. | The daily table is sparse, so "as at" queries need a latest-on-or-before lookup. Pruning removes the **only** row for items that haven't changed in a year, so their stock disappears from history. If RP8 doesn't update `DocLastEdit` when quantities move, the snapshot is also stale. |
| 6.6 | `uDeltaQtyUpdater` | `GenerateDeltaQtys` and `UpdateDeltaDay` are empty | `RP8DeltaQty` is created but never filled. `AlwaysRunDeltaQtyUpdate` does nothing. |
| 6.7 | `Update` | Customers (and SubLocs) are deleted and fully reloaded on every update | Expensive, and there is a window where the tables are empty while dashboards may be querying them |
| 6.8 | Identity | `Filename + DocSeqNum` (file position) is used as the key | Rows can be matched to the wrong record after RP8 purges or compacts a file |
| 6.9 | Types | `real` (float4) for all doubles; enums stored as display text | Money totals drift. Enum values depend on the RP8 UI language. |
| 6.10 | `uTableFunctions.TableExists` | `TStringList.Find` on a list that isn't sorted (`Find` requires `Sorted`) | Can wrongly report a table as missing (suspect; depends on what order UniDAC returns table names in) |
| 6.11 | `R8Datastore.dproj` | A Win64 platform and a `Release\64bit` output exist, but RDA2 is a 32-bit in-process COM server | A 64-bit build cannot load RDA2. Only x86 is valid for the agent. |
| 6.12 | Credentials | Hard-coded passwords (see Section 3) | Security exposure |

The legacy datastore is retired (D22), so these are listed only so they are not carried into the RP8 agent. Several (6.2, 6.5, 6.9) also show why the new datastore's figures would never have matched the old one's.

---

## 7. Suggested phasing

1. **Contract and schema v0, plus the three-product mapping pass.** Write the `Contracts` records and the `fq` migrations for Section 5. Then map RP8, RP9 (Oracle) and Prism (Oracle/MySQL) onto them, table by table, before freezing v0. Along with the mapping:
- write a **movement-rule spec per product**: which documents and lines move stock, with what sign, and which cost and price fields apply. None of the products has a stock audit to copy (D10).
- review the schema against the **native PoS** use cases (D16): item maintenance, a sale, a return, a receipt, a transfer, a count.
- seed the PG-owned lookups and their source mappings.

Anything that only fits one product moves to `extra`.
2. **Loader and host.** Build:
   - staging COPY and upsert by natural key;
   - replacement of a document's full line and movement set, and soft deletes for full snapshots;
   - the `stock_date` rule and the stored calculated values (5.4);
   - the end-of-day snapshot at the user-defined cutoff, the monthly consolidation, and the retention job;
   - watermarks, the run log, defensive polling in the host, and the role/credential setup (4.3);
   - the RIQLicensing check.

   Test it with synthetic batches, without any product.
3. **RP8 agent, phase A.** Copy the RP8toPrism `Rda2` code (interop against the installed RDA2.dll). Map:
   - dimensions;
   - products, variants, prices and stock positions;
   - sales (document, lines, tenders) and their `SALE`/`RETURN` movements.

   This is enough for the first snapshots and the sales and inventory KPIs.
4. **RP8 agent, phase B.** Add receipts (Former Vouchers), transfers (Slips) and adjustments (Memos), with their document tables and movements. Add the advice documents: POs, SOs, TOs, pending vouchers, ASNs. Run the drift check at a real site.
5. **RP9 agent**, then the **Prism agent** with its Oracle and MySQL dialects.

---

## 8. Open items

| # | Item |
|---|---|
| O8 | **Date fields: RP8 and Prism arrival date (D19).** RP9 is settled (D28). For Prism, the watermark is `modified_datetime`, but the **arrival** column can't be confirmed on the RIQDev single-server install: with no replication, `post_date` equals `created_datetime`. Only slips and vouchers have `cms_post_date`; `document` doesn't (Appendix D). Needs a replicated Prism (head office + store) to check whether `post_date` or another column records when a record arrived. Until then, Prism uses the first-seen fallback (5.3). RP8 (RDA2) is still to check. |
| O14 | **RP8 and Prism cost method (D20, D29).** RP9 is settled: `SBS_PREF` **PREF_ID 81 "Inventory costing method"**, value per `SBS_NO` (Appendix B.3). Prism has no preference table in `rpsods`. Two leads: `prism_license_report.invn_cost_method` (daily stats, `0` on RIQDev), and `voucher.cost_handling_code` (0–3 per voucher, which looks like the same four options chosen per document). Confirm the Prism encoding and where its setting lives (it may be outside `rpsods`). RP8 is still to check. |
| O16 | **Native PoS scope (D16).** The schema will one day be written to by a native PoS, not just loaded from products. Some PoS needs change the **shape of shared tables** (columns, keys, states). Adding those later means a breaking migration of tables that already hold years of data. Other needs are **separate tables** that can be added at any time. Recommendation:<br>**Include in v0 (changes shared tables):**<br>• the document lifecycle `DRAFT → HELD/SUSPENDED → POSTED → VOIDED/REVERSED`, plus reversal links;<br>• workstation, till/drawer and cash-up session ids on sales documents;<br>• document-number sequences per store/workstation;<br>• line-level tax detail (more than one tax per line);<br>• discount and promotion references on lines;<br>• serial/lot on lines;<br>• gift card / store credit / deposit references on tenders;<br>• `created_by` / `modified_by` and `row_version` everywhere.<br>**Defer (additive tables later):** till sessions and Z-out, the promotions engine, loyalty, user permissions, cash management, customer accounts/AR, e-commerce.<br>**Decision needed:** confirm this split, or move items between the two lists. |
| O22 | **Replication columns in `core` (D38, D40).** The IntuiPay spec replicates with `change_seq` sequences and triggers. If `core` adopts the same mechanism, every replicated table needs `location_uid` (Location/Client rows), `change_seq` and an ownership category from v0. These change the shape of shared tables, so they belong in v0 like the `[PoS v0]` items. Proposal: add them, tagged `[Repl v0]`. |
| O23 | **Records created at a lane but shared across locations.** Customers, gift cards and store credit are created at a store's POS but used everywhere, so they don't fit "Client category = edited only on that client". Options: the creating lane owns the record until its first sync, after which the POA owns it; or ownership is per field. Doesn't block IntuiMetra; needed before IntuiPOS. |
| O24 | **One Location Server database for IntuiPay and IntuiPOS.** Should IntuiPay's Location Server / POA Postgres (currently "the IntuiPay schema", built by the IntuiPay Setup app) become the `intuipay` schema in the shared `intuiforge` database? Then a location has one Postgres, one Setup app and one replication framework for both products. Recommended. |
| O25 | **Linking locations to source stores.** At the top tier, a `core.store` loaded from RP8/RP9/Prism and an IntuiPay/IntuiPOS location are the same physical store. The IntuiPay spec already uses **SubsidiaryID + POS store code** as the business key that maps to `LocationUID`. Proposal: store `location_uid` on `core.store` and match on that key. |
| O30 | **Subsidiary vs Brand (D46).** A Retail Pro subsidiary is often a legal or country entity, and the cost method is set per subsidiary (D29). A brand is a trading identity. Usually one subsidiary = one brand, but some retailers run several brands in one subsidiary, or one brand across several countries. Proposal: map subsidiary → brand 1:1 by default, with an optional per-source mapping (`src_*` schema) that assigns a subsidiary's stores to different brands. Settings that are really per subsidiary (cost method, base currency) then stay with the subsidiary as a brand attribute. Confirm. Also align the IntuiPay spec's Company → Subsidiary → Location → Client with Organisation → Brand → Location Type → Location → Workstation (Company = Organisation; Subsidiary = Brand). *Mostly answered by D47:* a subsidiary maps onto whichever levels it represents, set up in the agent. Still open: IntuiPay naming alignment. |
| O32 | **Deferred (D50).** **IntuiPay spec assumes a single POA.** Where the product stacks masters (a region POA/Main replicating to a corporate POA/Main, D48–D49), IntuiPay and IntuiPOS tiers sitting beside them need POA → POA replication and a parent link. The agreed IntuiPay spec (`project-hermes\Design\IntuiPay-Location-Replication-Spec-rev2.md` §3, §7.5) has Location → POA only. It needs a revision through the usual Claude Chat / Claude Code cycle, so all IntuiForge products share one tier model. |
| O33 | **Standard parameters and access levels (D53).** Owner-based dashboards are reused across locations and brands, so data-source parameters need one standard contract in `data_source.parameters`. Proposal: date range (`date_from` / `date_to`, or a named period resolved through `fiscal_calendar`), any hierarchy level by code (D47), location list, `source_system` list, and the current user's home location / brand as built-in values. The AI agent then adds filters as generated SQL around the data source, never by editing its stored SQL. Also confirm the three access levels in the draft: **ADMIN** (users, groups, all definitions), **DESIGNER** (create and edit dashboards and data sources they own or that are public), **VIEWER** (view only). |
| O34 | **How IntuiMetra users sign in (D54).** Location logins such as `Albany` are shared by store staff and mostly used from the Viewer web app, so Windows sign-in may not fit. Options: a password stored as a salted hash (`app_user.credential`, e.g. Argon2id) with the POA admin resetting it; Windows/AD sign-in where the retailer has a domain; or both. D15 still applies: nothing hard-coded. |

Resolved and removed: O26 (owner model, D53), O27 (own users, POA admin, D54), O28 (Location sees all local data, D55), O29 (UI shows last update, D56), O1 (D10), O2 (D11/D20), O3 (D12), O4 (D18), O5 (D13), O6 (D14), O9 (none exist, D10), O10 (D20), O11 (13 months, D21), O12 (Windows/SSPI, D23), O13 (legacy retired, D22), O15 (style table, D26), O17 (PG fiscal calendar lookup, D27), O18 (sub-locations, D30), O20 (verification not used, D31), O21 (trails ignored, D32), O19 (snapshot cost values stock, D34), O31 (every master tier has its own product DB, so no upward IntuiMetra replication is needed, D49).

---

## Appendix — Notes

- `Documentation\RP8_RDA2_Schema_Reference.md` ends with a note saying this repo "has no working tree". That is now out of date: the source is present.
- RP8 RDA2 field types and the 732-field catalogue are documented in that reference file. RP8toPrism's `Documentation\RP8Datastore-Spec.md` §5.1 records the live-tested RDA2 behaviour.

---

## Appendix B — RP9 schema findings

**Source:** `Documentation\CMS 20261104 0758.sql`. This is a dbForge DDL export of the RP9 `CMS` schema (Oracle 12c, 556 tables). It contains structure only, no data, so meanings marked *likely* need checking against real rows.

### B.1 Identifier types (D25)

| RP9 column type | Examples | PG type |
|---|---|---|
| `NUMBER(19,0)` SIDs | `ITEM_SID`, `STYLE_SID`, `INVC_SID`, `CUST_SID`, `VOU_SID`, `SLIP_SID`, `ADJ_SID` | **text** |
| `NUMBER(18,0)` codes | `INVENTORY.UPC`, `INVN_SBS.LOCAL_UPC`, line `SCAN_UPC`, `ALT_UPC` | **text** (padded to standard length, 5.1) |
| `NUMBER(10,0)` document numbers | `INVC_NO`, `VOU_NO`, `SLIP_NO`, `ADJ_NO`, `ITEM_NO`, `CUST_ID` | `bigint` (cannot be truncated by Excel) |
| `NVARCHAR2` document numbers | `PO_NO`, `SO_NO`, `TO_NO`, `MO_NO` | text |
| `NUMBER(5,0)` / small | `SBS_NO`, `STORE_NO`, `PRICE_LVL`, `TAX_CODE`, `CURRENCY_ID`, types and statuses | `smallint` / `int` |
| Codes | `DCS_CODE NVARCHAR2(9)`, `VEND_CODE NVARCHAR2(6)`, `STORE_CODE NVARCHAR2(5)`, `ALU NVARCHAR2(20)` | text |

### B.2 Document dates (D19, O8)

Every document header (`INVOICE`, `VOUCHER`, `SLIP`, `ADJUSTMENT`, `PO`, `SO`, `TORD`, `MO`, `MN`) has:

| Column | Type | Proposed use |
|---|---|---|
| `CREATED_DATE` | `DATE` | `occurred_local` |
| `POST_DATE` | `DATE` | `business_date` for posted documents (invoices, vouchers, slips, adjustments) |
| `CMS_POST_DATE` | `DATE` | **Confirmed (D28):** the date the document arrived at head office CMS. Maps to `source_received_local` → **`stock_date`** (D13). |
| `MODIFIED_DATE` | `TIMESTAMP(0) WITH TIME ZONE` | **Watermark** for partial polling. Also gives a genuine offset for `*_tz` columns. |

Status and lifecycle flags to filter on: `STATUS`, `PROC_STATUS`, `HELD` (exclude held documents), `VERIFIED` / `UNVERIFIED`, `ARCHIVED`, `APPROV_STATUS` (POs and vouchers). Masters (`INVN_SBS`, `STORE`, `VENDOR`, `CUSTOMER`, `SUBSIDIARY`) also have `MODIFIED_DATE` and `CMS_POST_DATE`. That allows incremental master-data polling for RP9, unlike RP8.

### B.3 Costs and prices (D20, O14)

| Canonical | RP9 (`INVN_SBS`, per item × subsidiary) |
|---|---|
| `cost` (per cost method) | `COST` |
| `last_cost` | `LST_RCVD_COST` (and `LST_RCVD_DATE`) |
| `supplier_cost` | `VEND_LIST_COST` (also `TRADE_DISC_PERC`) |
| `fc_cost` + `fc_currency_id` | `FC_COST` + `CURRENCY_ID` |
| *(extra)* | `PROD_COST`, `FST_PRICE`, `MARKDOWN_PRICE`, `SPIF` |
| Prices | `INVN_SBS_PRICE (ITEM_SID, SBS_NO, SEASON_ID, PRICE_LVL, PRICE, QTY_REQ)`: prices by **season** and quantity break. `PRICE_LEVEL` holds the names. |

Document lines carry their own `COST`, `ORIG_COST` and `PRICE`/`ORIG_PRICE`. Voucher lines also carry `FC_COST` + `CURRENCY_ID`. So movements can record the cost **at the time** straight from the line (D11).

**Cost method (D29).** This is set per subsidiary in *Local Preferences → Purchasing → General → "Use Inventory Costing Method"* (Undefined / Average / Overwrite / Leave). **Queried 2026-11-04:** it is `SBS_PREF` **PREF_ID 81 "Inventory costing method"** (type 3, default `1`), with a value per subsidiary in `SBS_PREF_VAL`. All subsidiaries on the dev database have `1`, which the screenshot shows as **Average**. That fits the dropdown order 0 = Undefined, 1 = Average, 2 = Overwrite, 3 = Leave; confirm 2 and 3 by changing the setting once. Related preferences: 56 "Update Inventory cost based on receiving document cost" (1), 94 "Use Trade disc for Order Cost", 23 "Use last cost in creating PO", 38 "Style Definition" (0 = Desc1), 192 "Style Sid source", 179 "Number of symbols … for Style Sid generation" (6). The same screen also has "Use Order Cost on POs and Vouchers" and "Use Trade Discount", which affect how voucher costs come about; record both on `company` for information.

### B.4 Stock position

`INVN_SBS_QTY (ITEM_SID, SBS_NO, STORE_NO)` maps directly to `stock_position`:
- `QTY` (on hand), `MIN_QTY`, `MAX_QTY`, `ONORDER_QTY`;
- `ASN_IN_TRANSIT_QTY`, `PEND_VOU_IN`;
- `TO_IN_*` / `TO_OUT_*`, `SO_ORD_QTY` / `SO_SENT_QTY`;
- cumulative `SOLD_QTY` / `RCVD_QTY`;
- `LST_OH_QTY_DATE`.

### B.5 Style and product (D18, D26)

- `INVN_STYLE (STYLE_SID, STYLE_CODE, IMAGE)` is thin.
- Descriptive style data lives on each item in `INVN_SBS`: `DESCRIPTION1..4`, `LONG_DESCRIPTION`, `DCS_CODE`, `VEND_CODE`, `SCALE_NO`, `TEXT1..10`, dimensions and weights, flags.
- The RP9 agent builds the `product` row from the style plus the attributes its items share (taken from a representative item).
- **Style definition is a preference (D33).** On the screenshot site it is *Merchandise → General → Style Definition = Desc1*. Style SID generation is "System", and "Use First n Characters for Style SID" = 6. The style description is taken from whichever field the preference names. The site also has Global UPC enabled, Local UPC disabled, and duplicate ALUs not allowed, so UPC and ALU should be unique per subsidiary there. That is worth checking, not assuming, at other sites.
- The variant is `ITEM_SID`, with `ALU`, `ATTR`, `SIZ`, and UPC from `INVENTORY`.

### B.6 Document → canonical mapping (first pass)

| RP9 | Canonical |
|---|---|
| `INVOICE` / `INVC_ITEM` / `INVC_TENDER` (+ `INVC_FEE`, `INVC_COUPON`, `INVC_LTY`, `INVC_COMMENT`) | `sales_document` / `_line` / `sales_tender`; `SALE`/`RETURN` movements from item lines (`INVC_TYPE`, `RETURNED_QTY`, `REF_INVC_SID`) |
| `VOUCHER` / `VOU_ITEM` (`VOU_TYPE`, `STATUS`, `ASN_NO`) | Posted: `receipt_document` + `RECEIPT`/`VENDOR_RETURN` movements. Pending/ASN: `order_document` (D12). |
| `SLIP` / `SLIP_ITEM` (`OUT_STORE_NO`, `IN_SBS_NO`, `IN_STORE_NO`) | `transfer_document` + `TRANSFER_OUT`/`TRANSFER_IN`, both on the slip's `stock_date` (D31). Transfers can cross subsidiaries; each side's movement belongs to its own company. |
| `ADJUSTMENT` / `ADJ_ITEM` (`ADJ_TYPE`, `CREATING_DOC_TYPE`) + `PI_ADJ` | `adjustment_document`. Quantity adjustments → `ADJUSTMENT`; physical-inventory adjustments (via `PI_ADJ`) → `COUNT_ADJUSTMENT`; cost and price adjustments → document tables only, with no movement (D34) |
| `MARKDOWN` / `MARKDOWN_ITEM` / `MARKDOWN_ADJ` | Markdown document tables; no stock movement (D34). Optional `price_change` events for markdown analysis. |
| `PO` / `PO_ITEM` / `PO_QTY`, `SO` / `SO_ITEM` / `SO_QTY` / `SO_DEPST` / `SO_TENDER`, `TORD` / `TORD_ITEM` / `TORD_QTY` | `order_document` / `_line`. SO deposits → `sales_tender` |
| `MO` / `MO_ITEM`, `MN` / `MN_ITEM` | Out of scope: sub-location movement (D30) |
| `SUBSIDIARY`, `STORE`, `EMPLOYEE`, `VENDOR`, `CUSTOMER` (+ `CUST_ADDRESS`), `DCS`, `SEASON`, `PRICE_LEVEL`, `TAX_CODE`, `CURRENCY`, `POS_TENDER`, `REGION`, `STORE_CLASS`, reason tables | Dimensions and the source-code maps for the PG lookups |
| `CALENDAR`, `PERIOD`, `CAL_PATTERN` | Not migrated (D27) |
| `HIST_TRAIL`, `COST_TRAIL` | Ignored (D32). They are part of the monthly audit process and unreliable. |
| Sub-location tables (`SUBLOCATION`, `INVN_SBS_SUBLOC*`, `ADJ_SUBLOCATION`) | Out of scope (D12) |

---

## Appendix C — Investigation connections (development)

Credentials are never stored in this document. Queries go through the read-only `fqquery` tool (XPO), which reads connection strings from user environment variables.

| Source | Connection | Notes |
|---|---|---|
| RP9 | Oracle `L15-Jeff:1521`, **SID** `RPROODS`, user `reportuser`, schema `CMS` | Connects by SID, not service name, so the XPO `Data Source` needs a full descriptor. Env var `FQ_CONN_RP9`. |
| Prism | MySQL 8.0.27 on `RIQDev:3306`, database `RPSODS` (the server also has `rproods` and `rpsoods`) | The dev login is `sysadmin`. A read-only user would be better. Env var `FQ_CONN_PRISM`. |

---

## Appendix D — Prism findings (RIQDev MySQL `rpsods`, queried 2026-11-04)

The database is a single-server dev install: 426 tables, about 2.7M rows. Only `rpsods` is visible to the dev login.

### D.1 Identifiers

- Every key is a `bigint` SID. **SIDs span the whole signed 64-bit range: 32,364 of 48,283 `document` SIDs are negative**, ranging from about −9.22e18 to +9.22e18. That strongly confirms D17/D25: text in PG, with the minus sign kept.
- `invn_sbs_item.upc` is `bigint`, so it is text plus UPC padding, as in RP9.
- `tenant_sid` appears on every table. Prism is multi-tenant internally; record it in `extra` (one database per customer, D2).

### D.2 Dates (O8)

| Table | Columns |
|---|---|
| `document` (receipts, orders; `receipt_type`, `status` 4 = finalised) | `created_datetime`, `invc_post_date` (when finalised), `post_date` (= `created_datetime` on this server), `local_date`, `modified_datetime`, `ordered_date`, `order_due_date`, `ship_date`, `cancel_date` |
| `voucher` | `created_datetime`, `post_date`, `cms_post_date` (NULL here), `arrived_date`, `local_date`, `modified_datetime` |
| `slip` | `created_datetime`, `post_date`, `cms_post_date`, `verify_date` (NULL; D31), `resolve_date`, `local_date`, `modified_datetime` |
| `adjustment` | `created_datetime`, `post_date`, `local_date`, `modified_datetime` |
| Masters (`invn_sbs_item`, `invn_style`, `invn_sbs_item_qty`, `subsidiary`) | `created_datetime`, `modified_datetime`, `post_date` |

- `modified_datetime` is the watermark.
- Prism date-times have **no time-zone offset**, so `*_tz` columns stay NULL for Prism unless a server offset is configured.
- Sales `document` rows use `invc_post_date` as the business date, not `created_datetime`: a sale can be held and completed hours later (D57).
- Whether `post_date` marks arrival at head office under replication is still to confirm (O8).

### D.3 Costs and the cost method (O14)

- `invn_sbs_item`: `cost`, `last_rcvd_cost`, `vendor_list_cost`, `fc_cost` + `currency_sid`. These match D20 one-for-one.
- Adjustments have document totals `tot_orig_ext_cost` / `tot_adj_ext_cost`. Slips have `doc_cost_total` / `doc_cost_subtotal`.
- The cost method has not been found as a preference row. Leads: `voucher.cost_handling_code` (values 0: 2127, 1: 7, 2: 597, 3: 3 vouchers, which looks like Undefined/Average/Overwrite/Leave chosen per voucher) and `prism_license_report.invn_cost_method` (0).

### D.4 Style and structure

- `invn_style` is a **real style table** (≈413k rows), as D18/D26 expected.
- `subsidiary.style_def` holds the style definition (0 for sbs 001).
- Sales and orders share one `document` table (`receipt_type`), with `document_item`, `document_item_disc` (line discounts), `document_tax_break` (tax detail), `document_disc` and `document_deposit`.
- `invn_sbs_item_qty` holds positions. `invn_sbs_price` holds prices (with `invn_sbs_price_hist`, empty here).
- `voucher`, `slip` and `adjustment` follow the RP9 shapes with SID foreign keys.
