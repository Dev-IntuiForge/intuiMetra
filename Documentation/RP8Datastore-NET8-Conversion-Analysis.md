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
| D12 | Advice documents and sub-locations | **POs, TOs and MOs are advice documents and don't affect stock.** *(Orders now appear in the stock audit with qty 0: reversed in part by D78.)* Movement Notes move stock between sub-locations, which isn't a common feature and isn't needed for reporting now. | POs, TOs and MOs (and SOs) go to the order tables only. Movement Notes, MOs and SubLocs are **out of scope** for v1. |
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
| D31 | Slip verification | **Verification dates may be missing**, because resolving transfers can be automatic or not done at all. | Verification is **not** used for stock timing. *Changed by D84: `TRANSFER_IN` waits for the receipt.* Both `TRANSFER_OUT` and `TRANSFER_IN` take the slip's `stock_date`. `VERIF_DATE` and `VERIFIED` are kept on `transfer_document` for information only. |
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
| D58 | Dynamic date ranges | **The FlexQuery360 `:AUTODATE_RANGE_DASHBOARD` technique carries over. Ranges are full calendar days, not end-of-day cutoffs. The source SQL has no fixed window (the 30-month limit was a workaround for raw Oracle/MySQL): dashboard parameters always set the range, and DevExpress re-runs the SQL when the user changes them. 80/20: the common short ranges must be fast; long ranges ("X years starting Y years ago") are a designer's choice for a dashboard whose audience accepts the wait.** | **Changed 2026-12-26 (IntuiMetra M59, app design note §5.12): the functions are now in schema `report`, no macro is expanded (the SQL calls them with the dashboard's parameters), and an unknown name is an error instead of no filter. As first written:** `metra.period_bounds()` / `period_start()` / `period_end()` accept the 29 FlexQuery360 `DateRange` values unchanged (case-insensitive), with X, Y, week start (Monday/Sunday) and the custom dates. Fixes against the Oracle version: "Last Year" day and week ranges go back **364 days** (same weekdays); month, quarter and year ranges go back one calendar year without the `ADD_MONTHS` month-end quirk. "Undefined Date Range" and unknown values = no date filter. Dashboard pre-processing expands macros before DevExpress runs the SQL, in the existing `column :MACRO` form: `:AUTODATE_RANGE_DASHBOARD` → `BETWEEN metra.period_start(...) AND metra.period_end(...)`; `sm.business_date :AUTODATE_RANGE_STOCKAUDIT` adds `AND sm.stock_date >= metra.period_start(...)` (data arrives on or after its business date, so no rows are lost and earlier partitions are skipped). Verified on PG18 2026-11-10: all 29 values; the stock-audit form skipped 33 of 37 monthly partitions for "Last Month", the plain form scanned all 37. |
| D59 | Time of day | **A time field is needed: the local time matching `business_date`.** | Every document header and `stock_movement` carry `business_time time(0)`, a stored column generated from `occurred_local`, so it always matches the local date-time the business date comes from (for Prism sales, the invoice post time, D57). Dashboards group or filter by hour without casting, and it exports to Excel as a plain time. |
| D60 | Money: the 2 dp rule | **Retail Pro 8 reports round every line value to 2 dp (half up, never down) and sum those for the invoice; RP8 is the master of masters, and converted data had to match its totals. All three agents apply the same rule. Every money field is kept twice: 2 dp and unrounded. Lines carry nett price and tax-inclusive price (`_wt`); tax is found by rounded subtraction, which is how RP8 always matches. Headers stay in their own table and keep the source's subtotals beside the agent's sum of the lines, for reconciliation (e.g. an SAP feed where differences were not tolerated).** | **Lines** (sales, receipts, transfers, adjustments, orders, price changes, `stock_movement`): `line_<field>` = 2 dp (`core.money2_t`, numeric(19,2)), `doc_line_<field>` = unrounded (`core.money_raw_t`). The `line_` prefix keeps line names distinct from header names. **Quantity** follows the same idea: `line_qty` is signed so it can be summed (sales: sold +, returned −), while `doc_line_qty` is the quantity as the document shows it (a return line is usually positive). `stock_movement` keeps `qty` as the stock delta (+ adds stock) and also carries `doc_line_qty`. `line_qty` on a sales line is the **sale quantity, not the inventory delta**; the agent derives the delta from `line_qty`, never from `doc_line_qty`. Effect on stock for a quantity of 1: sale −1 (sales `line_qty` × −1), return +1 (sales `line_qty` × −1), adjustment −1 (its signed change), voucher received +1, transfer out −1, transfer in +1. Rounding is **half away from zero**, so returns round like sales; .NET agents must use `MidpointRounding.AwayFromZero` (the default is banker's). **Tax:** sales tax: `price` given, `tax = round(price × rate)`, `price_wt = price + tax`; VAT/GST: `price_wt` given, `tax = round(price_wt × rate ÷ (1 + rate))`, `price = price_wt − tax`; a discount comes off the regime's base first. A check constraint enforces `line_ext_price + line_ext_tax = line_ext_price_wt` (cost equivalent on receipt lines). **Headers** (sales, receipts, orders; transfers at cost): `subtotal` / `subtotal_wt` from the source, or a copy of the line totals where the source has none; `line_subtotal` / `line_subtotal_wt` = sum of the 2 dp lines; generated `subtotal_diff` / `subtotal_wt_diff`. Header-level amounts sit outside the subtotal: `header_discount` / `_wt` (not spread, or left after spreading, e.g. items at their maximum discount), `total_discount` / `_wt` (Prism supplies it; otherwise the agent adds line and header discounts), `fee` / `_wt`, `shipping` / `_wt` (the agent resolves whether the product's setting includes tax), `freight` / `_wt` on receipts, `total_tax`, `rounding` (cash rounding), `total` / `total_wt`. Verified on PG18 2026-11-10: −0.125 stores as −0.13; VAT, sales-tax and discounted lines pass the check; a line with a 1-cent mismatch is rejected; `subtotal_diff` shows a source/line disagreement. |
| D61 | Custom fields | **Every table gets unused fields so non-Retail Pro systems have breathing space, specifically for custom SQL. The SQL stays standard so one set of dashboards works for all; captions come from pre-processing the dashboard XML, which never overwrites a caption the user already chose. Not every field needs a caption, which keeps the overhead down.** | `custom_text1`–`5` (varchar(100)), `custom_num1`–`5` (numeric(19,4)) and `custom_date1`–`3` on the dimensions (location, employee, vendor, customer, product, product_variant), every document header and line, `stock_movement` and both snapshots (partitions inherit them). Small lookups are left out. `extra jsonb` stays for anything else. Agents copy line values into `stock_movement` so summaries need no join. `metra.custom_field_label` (table, column, optional source product, caption, description for the AI agent) is optional: a field with no row and no dashboard caption shows its column name. No `AS` aliases in shared SQL. Verified on PG18 2026-11-10. |
| D62 | Cloud tier and data separation | **If this database supplies a cloud database, use one Postgres server with a named database per customer. Keeping owners and source products to their own data within a customer is mostly a matter of design: fields can be excluded in the SQL or on a dashboard, and custom views (including the dashboard) have granular ownership. RP8 has no subsidiary, but companies running several RP8 mains effectively had what became RP9/Prism subsidiaries, so the RP8 agent on each main is given a subsidiary number and name.** | **Between customers:** a named database per customer (e.g. `intuiforge_<customer>`) on a shared Postgres server, same schema in each; more servers as numbers grow. No `tenant_id` (D2 stands). Gives full separation, per-customer backup, restore, region and deletion. **Within a customer:** dashboard ownership (D53) plus standard SQL design are the main control; row-scoping values such as the user's home location are set by the server, never by the browser. **Row-level security is opt-in per customer**, for customers whose users may run their own or AI-generated SQL: a scope table (user/group → locations, brands, source products) and Postgres policies on `location_id`, `brand_id`, `source_system_id`; the app connects with a role that cannot bypass them and sets the current IntuiMetra user per request. **RP8 subsidiary:** one RP8 agent per main; its setup holds the subsidiary number and name, which become the source company and feed the D51–D52 hierarchy mapping, so RP8 data looks like RP9/Prism data. **Exception to D42:** the cloud copy is a new tier fed one-way from the customer's top tier (using `change_seq`); its replication design is still to do. |

### Round 8 (2026-12-13): proposals and decisions

**Decisions (Jeff, 2026-12-13, answering R8.6).** Where a decision differs from the proposal text in R8.1–R8.5 below, the decision wins. The proposal text is kept as the record of what was considered.

| # | Question | Decision | Consequence for this design |
|---|---|---|---|
| D63 | IntuiPOS replication (R8.6 Q1a) | **Like HermesServer, an IntuiPOS server knows it is a store server because Postgres is present. It receives requests from its clients and processes them. Each request carries one transaction (document) at a time, and the client confirms receipt for that specific document UID. The receiving IntuiPOS server does the work. All replication works this way; the store server is in turn a client of the POA.** | One mechanism at every level: lane → store server, and store server → POA (store server as client). The client sends one document per request (header, lines, tenders, its movements, signed and chained, item 10). The receiving IntuiPOS server verifies it, writes it to Postgres, stamps its own `stock_date` (D13) and applies it to the stock audit (marking dirty days, item 7), then replies "committed" for that document UID. The client purges that document only after that confirmation (item 4). Re-sending is safe: an already-committed UID is confirmed again, not written twice. For IntuiPOS this replaces the batch-through-the-Loader idea in R8.1 item 3; the Loader stays for product agents. Master data coming down uses the same request mechanism, with the client asking its server for changes since its last confirmed point (`change_seq` as the cursor). The IntuiPay Location replication spec is revised to match. |
| D64 | Lane schema (Q1b) | **VistaDB 6 is T-SQL, so its datatypes won't match Postgres. Otherwise the offline schema matches Postgres.** | The same table and column names and the same structure on the lane as in `core`. Only the types are mapped (e.g. `numeric` → `decimal`, `timestamp` → `datetime2`, `jsonb` → `nvarchar(max)`, `boolean` → `bit`, domains expanded). Generating both DDLs from one definition (R8.1 item 9) remains the way to keep them aligned. |
| D65 | Returns against a purged receipt (Q1c) | **The lane looks the receipt up by a request to the store server.** | The receipt lookup is a store-server request like on-hand quantities (item 8). Offline, it falls back to a return without receipt. |
| D66 | Customers on the lane (Q1d) | **Full customer records aren't needed, but an offline table lets the lane look a customer up. It holds whatever is needed to transact with the customer: e.g. the customer number for a club card, and store credit.** | The lane catalogue gets a **customer lookup table**: customer id, customer number, club/loyalty card number(s), name, phone/email for search, customer type / price level, tax exemption, and balances needed at the till (store credit), as at the last refresh. The full customer record stays on the store server. Balances that can be spent are settled through IntuiPay (D73). |
| D67 | "Franchise" (Q2) | **Use Brand: it can be a franchise or a store chain.** | `brand` covers both. The proposed `operator` (franchisee) and `ownership_type` keys are dropped; if a retailer needs them, they are optional site classifications (D70). |
| D68 | Hierarchy levels (Q3; refines D47) | **Corporation, Subsidiary, Country, Brand, Site, Client name. A site can sit in a Region/Sector, and can have other classifications that can be looked up and added to analytics.** | Fixed levels, each its own key on the site and copied as-at onto the stock audit and snapshots: `corporation_id`, `subsidiary_id` (replaces `organization`), `country_id`, `brand_id`, `region_id` and `sector_id` (region levels 1–2, renamed from SubRegion to match RP9 `REGION` / `RGN_SECTOR`), `site_id`, and `workstation_id` (the client name). State/province, site type and the other R8.2 candidates (subtype, channel, district, selling area, open/close/comp dates) become **optional site classifications** (D70): looked up, joined in analytics, not copied onto the audit. |
| D69 | Site, not location (Q4) | **Use "site": the physical address of a store within a brand.** | `core.location` becomes `core.site`, and `location_id` / `location_uid` / `location_code` become `site_id` / `site_uid` / `site_code` throughout (documents, audit, snapshots, metra owners, `src_*` maps). A site is one physical store within one brand; source stores map onto it through `core.site_identifier` (R8.3, renamed), which closes O25. The IntuiPay term LocationUID maps to `site_uid`. |
| D70 | Optional site classifications (Q5) | **Additional fields for more classifications of a site, all optional.** | Optional classification fields on `core.site` (site type, subtype, channel, district, state/province, selling area, open / close / comp dates), plus the generic classification tables (R8.4) for retailer-specific groupings. All are joined in analytics, not copied onto the audit. The three copied `location_group` slots are not adopted. |
| D71 | Custom field captions (Q6) | **For now, a custom field's caption is used in the SQL to name the field for a specific client.** | `metra.custom_field_label` stays where it is (not moved to `core`, no pick lists yet). Dashboard pre-processing writes the caption into that client's SQL as the column alias (`custom_text1 AS "Club tier"`). The stored, shared SQL stays standard; the alias exists only in the client's expanded copy. This refines D61's "no `AS` aliases in shared SQL". Source extension tables and extending the custom columns are not adopted for now. |
| D72 | Lane backup and pricing (Q7, Q8) | **The lane outbox backup is standard. The subscription is per month, per device. About two hours to restore a store server is a good aspirational target.** | Every lane gets the Comet outbox template (item 11); lane disk images remain optional. Restore time is a target, not a guarantee. The Comet unknowns (CLI/API restore, remote run-now, bare-metal restore to different hardware, Booster price) are to be clarified with Comet, who have already contacted Jeff. |
| D73 | Spendable balances offline (Q10) | **IntuiPay is used, and IntuiPOS records the result as it always does. IntuiPay is being built around working offline.** | Gift cards, store credit and similar balances are tendered through IntuiPay. IntuiPOS records the tender result on the document like any other tender, and IntuiPay owns the offline rules. This closes the balance part of O23 for IntuiPOS. |

The section 8 open items (O8, O14, O16, O22–O25, O30, O32–O34) are left for now; some need research.

Brief from Jeff: refine the combined IntuiPOS + IntuiMetra schema, so that IntuiPOS needs no agent to feed IntuiMetra because it is the same schema. Keep the stock audit at the core. Make room for user-customised fields so that other sources can fit their data. Check the location hierarchy against common PoS classifications: corporation / organisation / country / franchise (retail chain) / store, plus region / subregion / store type / store subtype and store identifiers. Every store links to the stock audit and knows its position in the hierarchy. Jeff's later note: *the agent approach for loading the database could also serve for replication in IntuiPOS.*

Most of the brief is already in v0: one shared schema (D16, D37), `source_system_id` on every row (D45), independent hierarchy levels copied as-at onto the audit and snapshots (D47), and custom fields (D61). Round 8 covers the gaps. R8.6 has been answered (D63–D73 above); the DDL is not yet updated for them.

#### R8.1 IntuiPOS: offline-first lanes on the same schema (revised 2026-12-13)

**Jeff (2026-12-13):**
- *IntuiPOS is designed to operate offline at all times. The schema is on the local client, so it can be replicated to the next Postgres database in the hierarchy. Transactional data is held separately, in different (offline) databases.*
- *The offline database is VistaDB 6, to keep it light. Once replication is confirmed, the local data is purged, so the database never grows too large and the PoS stays fast.*

These two notes replace the first version of R8.1, in which the Location Server Loader built movements from documents sent up by the lane.

**Gap that remains.** v0 still has no routine that turns an IntuiPOS document into `stock_movement` rows. With offline lanes, that routine has to run **on the lane**.

**Proposal.**

1. **Every lane holds the schema locally in VistaDB 6, in two databases:**
   - **Catalogue DB** (Global + Location categories, D40). **Only what the lane needs to keep selling while offline** (Jeff, 2026-12-13): the inventory catalogue (styles, variants, scan codes), the pricing catalogue (prices, price levels), tax, tenders, the lookups those use, this location and its workstations, and employees for sign-in. It holds **no quantities**. Customers, IntuiMetra definitions and other locations are left out unless a selling screen needs them offline (customers: *to confirm, R8.6 Q1d*). It is read-only on the lane, refreshed from above with `change_seq` (as in the IntuiPay spec), and **not** purged.
   - **Transaction DB** (Client category): this lane's documents, lines, taxes, discounts, tenders **and their `stock_movement` rows**. It is append-only once a document is posted; a void or reversal is a new document (O16). Its rows refer to master rows by id. A foreign key can't cross the two databases, so the lane checks references when it posts, and the Postgres tiers enforce them on arrival (with placeholders, 5.1).
2. **The lane posts completely and offline.** The IntuiPOS movement rules (the IntuiPOS counterpart of each agent's rules, D14) run on the lane at posting time. They write the document and its movements, with the hierarchy keys copied from the local catalogue DB as they are at that moment (D24/D47).
3. **Replication up = the transaction rows themselves.** The lane and Postgres share one schema, so the "canonical batch" for IntuiPOS is simply the transaction rows not yet confirmed. Jeff's earlier note holds: the agent/batch mechanism and IntuiPOS replication are one path. The Location Server Loader ingests a lane batch exactly as it ingests a product agent's batch, and passes it on to the POA in the same form. ULID keys (D17) and per-workstation document numbering mean lanes never collide.
4. **Purge once replication is confirmed.** When the Location Server acknowledges a batch as committed, the lane deletes those documents and movements from its transaction DB. The transaction DB is an **outbox**, not a history: it holds only what hasn't been confirmed yet, so it stays small and posting stays fast. A row is never purged before the tier above has committed it. Purging is triggered by the acknowledgement, never by age.
5. **`stock_date` is the one value each tier sets for itself.** Every Postgres tier stamps its own arrival date (D13/D41) when it ingests a movement; the lane's movement is otherwise kept as it was, not re-derived. This narrows D42 for IntuiPOS only: IntuiPOS movements **do** replicate (re-stamped at each tier); source-product movements still never do.
6. **On hand: one source of truth for IntuiPOS, and two named figures for every source** (Jeff, 2026-12-13).
   - **The stock audit is the truth for IntuiPOS.** No process (lane, Loader, admin screen) ever sets on hand directly. Every stock change is a movement, and on hand follows from the movements. A physical count posts a `COUNT_ADJUSTMENT` movement for the difference.
   - **On hand is calculated, not maintained as a running total.** Audit on hand = the last daily snapshot's `audit_on_hand_qty` + `SUM(qty)` of movements with a later `stock_date`. Only today's movements are summed, so a single item, a stock-enquiry grid or a whole-store valuation stays fast. Past snapshots never need rewriting because late data always takes the day it arrives (D13). No row is updated on every sale, so lanes don't contend for row locks on popular items. It is provided as `core.audit_on_hand(location, variant)`, plus a set-returning form and the view `core.v_on_hand` for grids. If the snapshot job misses a day, the sum simply starts from the last good snapshot: slower, still correct. `core.rebuild_stock_audit_snapshots(from_date)` recomputes snapshots from the audit after a correction.

     **Benchmark (PG 18.6 on the dev PC, port 5433, default settings: 128 MB shared_buffers, 2 parallel workers; 2026-12-13).** Synthetic data: 30 stores × 30,000 variants; 19.7M movements over 36 months (18,000 a day, skewed to popular items) in 37 monthly partitions, 13 GB including a 400-byte filler standing in for the wide audit row; the indexes from 5.3, `(variant_id, location_id, stock_date) INCLUDE (qty)` and `(location_id, stock_date) INCLUDE (variant_id, qty)`; a daily snapshot of 900k rows (354 MB a day). Times are warm runs, median of 3:

     | Query | Full history (sum of all movements) | Last snapshot + today's movements |
     |---|---|---|
     | One item, one store (busiest item, 3,864 movements) | 5 ms | 0.5 ms |
     | One item, one store (typical item, 17 movements) | 2 ms | 0.5 ms |
     | Busiest item, all 30 stores | 785 ms | 1.2 ms |
     | 50-item grid, one store (the 50 busiest items) | 460 ms | 1 ms |
     | Whole store, 30,000 variants | 2.9 s | 42 ms |
     | Whole chain, 900k store × variant | 9–10 s | 1.2 s |
     | Daily job: build the next day's snapshot from the previous one + the day's movements | — | 7.9 s (900k rows) |

     The two methods gave identical results for all 900k store × variant pairs. **Conclusion:** summing full history is fast enough for a single item only, and degrades with history and breadth. Snapshot + today stays at about a millisecond for lookups and grids, and is 50–70× faster for store-wide figures. It does not depend on how much history is kept.

     **Snapshot age (second run, same data shape, 2026-12-13): last snapshot + every movement after it**, warm median of 3:

     | Last snapshot | Movements summed | One item, one store | Busiest item, all stores | 50-item grid | Whole store | Whole chain |
     |---|---|---|---|---|---|---|
     | 1 day old | 18k | 0.5 ms | 0.8 ms | 0.9 ms | 150 ms | 1.1 s |
     | 7 days old | 126k | 0.3 ms | 1.0 ms | 0.9 ms | 190 ms | 1.2 s |
     | 30 days old | 540k | 0.5 ms | 2.9 ms | 2.4 ms | 150 ms | 1.6 s |
     | 90 days old | 1.62M | 0.6 ms | 11 ms | 3.7 ms | 330 ms | 3.3 s |

     All four ages matched full history exactly. (The whole-store times are higher than in the first run because this run's snapshot partition held four days of snapshots.) **Conclusion:** lookups and grids stay in single-digit milliseconds even from a 90-day-old snapshot. Only chain-wide figures grow noticeably, and slowly. A missed daily job, or even a lapse of weeks, degrades performance gracefully, and reconciliation (item 7) restores the daily chain.
   - **Retail Pro products (RP8/RP9/Prism) keep their own figure, clearly named.** Their database is the stock master, so `stock_position.source_on_hand_qty` (renamed from `on_hand_qty`) holds on hand **as the product reports it**; it is NULL for IntuiPOS. The audit-derived figure is available beside it for every source.
   - **Opening balance (confirmed by Jeff, 2026-12-13).** On an agent's first load of a location × variant, it posts one `OPENING_BALANCE` movement (new `movement_type`) equal to the product's on hand. Audit on hand then starts equal to the product's figure and stays rebuildable from transactions alone. The movement sits under a system `stock_balance_document` (one per agent first load per location), so it has a document like every other movement.
   - **Manual audit-compliant on-hand build (confirmed by Jeff, 2026-12-13).** An admin option rebuilds audit on hand without ever overwriting a figure: every change is a posted movement with a document. The scope is a location (or all), optional category / vendor / variant filters, an as-at `stock_date` and a reason. There are two modes:
     - **Re-baseline to the product:** posts a `BALANCE_ADJUSTMENT` movement (new `movement_type`) for `source_on_hand_qty − audit_on_hand_qty` per location × variant where they differ. Audit on hand then equals the product's figure from that date. Used after a fix-up, a missed period, or when the drift check (`on_hand_diff`) is accepted as correct on the product side. For IntuiPOS, which has no product figure, the target comes from a count instead (below).
     - **Set from a count / entered quantities:** the admin supplies the quantities (a physical count, or an imported list). This posts `COUNT_ADJUSTMENT` movements for the difference. It is the same rule as an ordinary count, so it is the IntuiPOS path as well.

     Both modes write a `stock_balance_document` (header: mode, scope, reason, who, when; lines: variant, before, target, difference), preview the differences before posting, and run in one transaction. Daily snapshots from the as-at date onwards are recomputed with `core.rebuild_stock_audit_snapshots(from_date)`; past snapshots keep their original `source_on_hand_qty`. The original movements are never edited or deleted, so the audit shows both what happened and how it was corrected.
   - **Which figure dashboards use.** `on_hand_qty` = `COALESCE(source_on_hand_qty, audit_on_hand_qty)` (a generated column in the snapshots, and a column in `v_on_hand`): the product's figure where the product has one, otherwise the audit's. Analysts can still choose either figure explicitly. `on_hand_diff` = source − audit is the drift check (5.3), per item, store and day.
   - **Daily snapshot for trends** (already required by D7, D9 and D21: 13 months daily, monthly kept permanently) carries both figures: `source_on_hand_qty` (the product's figure at the cutoff; NULL for IntuiPOS), `audit_on_hand_qty` (the previous snapshot's figure + that day's movements by `stock_date`), and generated `on_hand_qty` and `on_hand_diff`. Value columns (`ext_cost`, `ext_retail`) use `on_hand_qty`. The monthly consolidation's opening, closing and average quantities use `on_hand_qty`, and it adds `closing_audit_on_hand_qty` and `closing_source_on_hand_qty`.
7. **Daily routines: each source snapshots with its own quantity** (Jeff, 2026-12-13). **Agent-loaded products** (RP8/RP9/Prism): the agent's end-of-day run writes the daily snapshot with **the product's quantity** (`source_on_hand_qty`), and that is the figure used (`on_hand_qty`). **IntuiPOS has its own daily routines** at each Postgres tier, run whether or not any product agent is installed: the end-of-day snapshot from audit on hand, the monthly consolidation, retention and the rebuild check. Lanes keep no history, so they take no snapshots.
   - **Weekly reconciliation at every tier (confirmed by Jeff, 2026-12-13).** Every server in the hierarchy (Location Server, each POA/Main tier) runs the same reconciliation, by the same rules, against its own data, so each tier holds reality as it sees it. Starting from the last snapshot already verified, it recalculates each day's `audit_on_hand_qty` as the previous day plus that day's movements. From the first day that differs, it rebuilds forward and logs each correction in `sync.snapshot_run` (day, rows changed, net difference). It catches documents re-sent after an edit in the product, missed or failed runs, and manual corrections. The interval is weekly by default and configurable per tier. **It can also be run on demand** (confirmed by Jeff, 2026-12-13), from an admin screen or the API, with a from-date and an optional location scope, because it affects reporting. **Proposed: dirty days.** Whenever the Loader writes or rebuilds movements whose `stock_date` is on or before the tier's latest snapshot date, it marks those location × days dirty (`sync.snapshot_dirty`). After the load it reconciles just those days. Reporting is then corrected within minutes, and the weekly pass is a safety net. **The rule (Jeff, 2026-12-13): `stock_date` is the date the transaction arrived in, and so affected stock in, *that tier's* stock database, never the document's created date.** For agent sources, that database is the product's own at that tier (e.g. RP9 `CMS_POST_DATE`; the first-seen fallback where the product records no arrival); for IntuiPOS, it is that tier's Postgres. When past days change: late polling **between tiers** does not back-date (an IntuiPOS batch, or data arriving more than 24 hours late, takes the day it arrives at that tier, D13/D41), so it changes today's figure, not history. Past days do change when an agent polls **after** the cutoff a document whose product arrival time (`source_received_local`, e.g. RP9 `CMS_POST_DATE`) falls before it, when the product edits a document that is then re-sent, and after manual corrections. Each day rebuilt costs (benchmark: ~8 s per 900k-row day). Before a month's consolidation is built, the whole month is reconciled, so the permanent monthly figures come only from reconciled days. **`source_on_hand_qty` is never recalculated**: it is the product's figure as captured at the cutoff, kept so that an RP8/RP9/Prism auditor can compare it with the audit figure day by day.
   - **Snapshots don't flow up the hierarchy (confirmed by Jeff, 2026-12-13).** `stock_date` is set by each tier (D13/D41), so each tier builds, reconciles and keeps its own snapshots, and they never replicate. Corrections travel as **documents** (balance adjustments, counts), which replicate like any IntuiPOS document; each tier's own reconciliation then applies them. A copy of Location snapshots at the POA (to see stock as the store saw it at its cutoff) stays an opt-in extra, not designed.
8. **What the lane knows while offline.**
   - **Stock: nothing.** Quantities are never held on the lane. When a screen needs them (item lookup, stock enquiry, negative-stock warning), it reads them **live** from the store database (the Location Server's `stock_position`). Offline, quantities simply aren't shown, and selling carries on from the catalogue.
     **Scope and fallback (Jeff, 2026-12-13).** A lane normally asks only its own store server, which mostly holds its own store's transactions (plus whatever the product polls down to it, D55), so an all-stores view isn't the normal case. If the store server is down, the lane may ask the next server up instead (the POA/Main tier, from a fallback list held in the catalogue). **Slight delays are acceptable** on that path. The figure the fallback returns is that tier's own: it includes only what has arrived there (D13). So the lane shows which server answered and its as-at time, e.g. "On hand 12 (from Head Office, 10:42)". Posting is unaffected: **the outbox only ever delivers to its own store server, and waits for it** (confirmed by Jeff, 2026-12-13). Item 10 covers keeping the cache safe while it waits. The lane still writes `stock_movement` rows when it posts, but only as part of the outbox batch. It never sums them into a position.
   - **Past sales:** history lives upstream, because purged documents are gone from the lane. A return against a receipt looks the sale up at the Location Server when online. Offline, it is treated as a return without receipt (governed by reason codes and limits), or uses whatever the receipt barcode carries. *To confirm (R8.6 Q1c).*
   - **Balances that must not be spent twice** (gift cards, store credit, customer accounts, deposits) are the hard case for "offline at all times". Options: online-only redemption, an offline limit per card per day, or a balance reserved per lane. They belong to O23 and need a decision before IntuiPOS goes live, not before the schema is settled.
9. **One schema definition, two outputs.** VistaDB 6 has no Postgres domains, partitions, generated columns or `jsonb`. The lane schema is therefore a **translated subset** of `core`: the master and transaction tables only, with the same table and column names and types mapped across (`jsonb` → text, generated columns computed by the posting code, no partitions). Both the Postgres DDL and the VistaDB 6 DDL should be generated from one definition, so they can't drift.
10. **The lane's offline cache must not be compromised** (Jeff, 2026-12-13: the outbox waits for the store server, so unsent sales may sit on the lane for hours or days). Proposed protections, by threat:

    | Threat | Protection |
    |---|---|
    | **Loss**: crash, power cut, corrupt file | The document, its lines, tenders and movements are written in one VistaDB transaction, committed to disk before the sale completes (no write-behind caching). Each posted document is also appended to a **journal file** (one signed record per document) kept separately from the VistaDB files. If the outbox DB is damaged, it is rebuilt from the journal. The journal is trimmed only for documents the store server has acknowledged. |
    | **Tampering**: unsent sales altered or deleted on the lane | **Hash chain per workstation.** Each posted document carries the workstation's contiguous sequence number and `chain_hash` = hash(previous `chain_hash` + the document's canonical content), signed with a per-workstation key issued when the lane is enrolled and protected by Windows DPAPI (D15: nothing hard-coded). The store server verifies the chain on arrival. A gap (a deleted document), a broken hash (an altered one) or a bad signature is rejected for that batch, raised as an alert, and logged. Voids and refunds are new documents in the chain, never edits. |
    | **Tampered catalogue**: prices or tax changed locally | Catalogue batches coming down from the store server are signed, and the lane verifies them before applying. The lane periodically compares a checksum of its catalogue with the store server's, and re-pulls on a mismatch. |
    | **Disclosure**: the DB file copied off the PC | VistaDB 6 database encryption, with the key from DPAPI (machine scope, IntuiPOS service account), plus file ACLs limited to that account. Payment card data is never stored on the lane (IntuiPay keeps card handling separate). Gift card numbers may be stored. |
    | **Purge too early** | Purging (item 4) needs the store server's acknowledgement, which names the last sequence number and `chain_hash` it verified **and committed**. The lane purges only up to that point. |
    | **Long outage**: unnoticed, or the disk filling up | The lane reports outbox age and size to IFAgent / the monitor. Alerts fire at configurable thresholds (e.g. oldest unsent sale > 4 h, > 24 h). A disk-space guard warns well before the outbox could fill the disk. **Selling is never blocked** by an outage; only the alerts escalate. |
    | **Lane hardware dies with unsent sales** | **Comet backup of the lane's transaction cache** (item 11, lane template). Each lane runs a local IntuiPOS server process (like HermesServer) that owns all database access; the POS UI never opens VistaDB itself. The outbox and journal folder is backed up by Comet every 15 minutes or so. A dead lane's unsent sales are restored from that backup and delivered to the store server like a normal outbox. The documents verify against the original lane's chain and signature, and anything the store already has is ignored (ULID + sequence number, idempotent ingest). |

    **Dropped: backup to the next IntuiPOS server (Jeff, 2026-12-13).** An earlier proposal copied the outbox through the admin port to the next IntuiPOS server while the lane was offline, filed by store and client. With Comet covering about 99% of situations, it isn't needed. It also added no cover Comet lacks: whenever the next server was reachable, the internet was up and Comet could run as well; when the internet is down, neither works.

    At startup the lane checks its databases (VistaDB integrity check) and the outbox's own hash chain before it opens for trade. If either check fails, it rebuilds from the journal and alerts.

    **Limit (Jeff, 2026-12-13).** If the internet or company VPN is down, Comet can't back up the lane, so its own journal is the only copy of unsent sales until the connection returns. **That makes restoring the store server urgent** (item 11). This is accepted: the aim is to cover most situations, not every one.
11. **Store server recovery: quick restore on a new PC** (Jeff, 2026-12-13). Lanes keep selling while the store server is down, but their unsent sales are at risk, quantities aren't available, and reporting stops. So rebuilding a store server must be quick and need no specialist. Proposal: **rebuild and re-seed** as the main path, with a disk image as an option.
    - **Urgency is visible.** Lanes detect that the store server is unreachable and report it through IFAgent. The IFAgent watchdog (it already restarts HermesServer and LicenceServer) also covers the IntuiPOS server and Postgres. Alerts go to the monitor/portal, escalating with outage length and the oldest unsent sale on any lane.
    - **Lanes find the store server by a stable name**, never the PC name: a DNS alias, or a store-server address held in the catalogue. A replacement PC takes over that name, and no lane needs reconfiguring.
    - **One installer, "Restore store server" mode.** The normal installer, given the store's unique identifier and an enrolment code, installs everything a store server runs: Postgres with the `intuiforge` database, the IntuiPOS server, HermesServer/IntuiPay, LicenceServer and IFAgent. It also issues new certificates (`IF\SSL`) and re-activates licences. Licences need a deactivate/reactivate flow for the dead PC's Installation ID (see the SOLO notes: each PC has its own). An offline installer package kept at the store (a "store server kit" on USB) covers the case where the internet is down too.
    - **The data comes back from above, not from a backup of the PC.** Almost everything on a store server is replicated:
      - Global data (catalogue, prices, definitions) is pulled down from the POA as on first install.
      - Location data (the store, its workstations, sequences, settings) is owned by the POA once one is attached (D40), so it is pulled down as well.
      - The store's IntuiPOS documents and movements were replicated up, so they are pulled **back down**: this location's rows only. *Schema consequence:* a replicated movement must also carry the store's own `stock_date` (`location_stock_date`) beside the POA's, so the store's history is restored exactly as the store saw it (D13: each tier's date is its own).
      - Snapshots aren't restored at all. Reconciliation (item 7) rebuilds them from the restored movements.
      - Agent-loaded sources at the store (a Prism or RP store database) are re-read by the agent from the product's own database, which has its own recovery.
      - Last, the lanes' outboxes (and any lane outbox restored from Comet) deliver everything that never reached the old server. The per-workstation hash chains continue unchanged.
    - **Without a POA** (a single store, or a store whose IntuiPOS has no tier above): nothing above holds the data, so the store server needs a **scheduled off-machine backup**. That is the built-in Comet backup below, and the restore mode loads its dump instead of re-seeding from a POA.
    - **Disk image (optional).** A full image of the store server (Windows backup or a third-party imaging tool) is a faster restore onto identical hardware. It is a choice per site, not the design's main path, because it ties recovery to similar hardware and to how recent the image is.
    - **Comet backup built into IntuiPOS (proposed, Jeff 2026-12-13).** IntuiForge already resells Comet (Comet-hosted cloud, integrated with IntuiPortal for alerts and per-device billing). Make it part of every IntuiPOS store server, not an add-on:
      - **Installed and enrolled by the IntuiPOS installer.** The installer silently installs the Comet Backup client and registers the device with IntuiForge's Comet account, using the same store identifier and enrolment code as the rest of the install. IntuiPortal then creates the Comet user/device, the protected items and the schedule from an **IntuiPOS store-server template** through the Comet admin API. Nobody configures backup by hand.
      - **What it protects (the template):**
        1. **The `intuiforge` database:** `pg_dump`, run as a Comet program-output item (streamed straight into the backup) or as a pre-backup command writing to a staging folder. Nightly, plus after each end-of-day job.
        2. **Files and folders:** IntuiPOS / HermesServer configuration, and certificates and keys (Comet encrypts client-side).
        3. **Optional disk image** of the store server, for sites that choose the bare-metal path.
      - **Two storage vaults: local and cloud.** Comet in the cloud needs the internet, so it doesn't help while the WAN/VPN is down. A **local vault** on a NAS or another PC in the store keeps the latest copies reachable during an internet outage, and the **cloud vault** covers loss of the whole site.
      - **Restore is one step.** The installer's "Restore store server" mode asks IntuiPortal for the store's Comet device and restores the latest database dump (local vault first, cloud otherwise). It then catches up the gap from the POA (replicated data since the dump) and drains the lane outboxes. Stores **without a POA** recover the same way, from the dump plus the outboxes.
      - **Health is part of IntuiPOS.** Backup status already reaches IntuiPortal through the Comet adapter (poll first, webhooks later). The IntuiPOS admin screen and IFAgent also show the last good backup. A warning appears when it's older than a threshold (e.g. 26 hours). Trading is never blocked.
      - **Lanes too (PC-based, Jeff 2026-12-13).** Quick restoration also benefits lanes, and lane backup is the cover for unsent sales on a dead lane (it replaces the dropped admin-port backup, item 10). Proposed lane template:
        1. **Disk image** of the lane, weekly and after IntuiPOS upgrades (optional per customer; Booster charge). A dead lane is restored onto a replacement PC from the recovery media, then re-enrolled. That is quicker than a fresh install plus configuration of the peripherals (printer, drawer, scanner, pinpad drivers).
        2. **The transaction cache folder** (outbox + journal) every 15 minutes or so, to the cloud vault, plus the store's local vault where there is one. It uses a Windows VSS snapshot, or a pre-backup command that briefly holds posting. **Proposed as standard on every lane** (files only, no Booster), because it is now the only off-lane copy of unsent sales. With the internet down it doesn't run (accepted). Unsent sales then wait in the outbox and journal, and at most the last ~15 minutes are at risk if the lane dies.
      - **Cost.** Comet charges only devices that have protected items, and Disk Image adds a "Booster" charge per device. Store servers are always included in the IntuiPOS store-server subscription. The lane outbox backup makes every lane a Comet device; lane imaging adds the Booster. *To confirm: lane outbox backup standard in the IntuiPOS lane price?*

      **Checked against Comet's documentation (2026-12-13):**

      | Need | Comet docs | Notes |
      |---|---|---|
      | Silent install and registration | **Yes** | `install.exe /S /TOKEN=<token>`, with a single-use token from the admin API (`AdminCreateInstallToken`); or `/S /CONFIGURE=user:password /SERVER=…`; or `/S /LOBBY` (registered later from the console). The IntuiPOS installer can use the token form. |
      | Provisioning through the admin API on Comet-hosted | **Partly** | The API covers the hosted console. Users are created with `AdminAddUser` / `AdminAddUserFromProfile`; protected items and schedules are set through the user profile (`AdminGetUserProfile` / `AdminSetUserProfile`). A remote "run backup now" API method is **not yet confirmed** (it exists as a console action). |
      | Backing up Postgres | **Yes** | A native **PostgreSQL protected item** (`pg_dump`, logical, per database) and **Program Output** items (any command's stdout, `pg_dump` named as an example). Pre/post-backup commands also exist. Limits: no point-in-time recovery; databases are dumped one at a time; `pg_dump` must be on the device; a restore drops and recreates the backed-up objects. None of these blocks this design: one `intuiforge` database, and the gap after the dump is filled from the POA and the outboxes. |
      | Local and cloud vaults on one device | **Yes** | Several storage vaults per user: local disk, SFTP, S3-compatible and the cloud templates. Deduplication works per vault. A NAS is reachable as SFTP, S3-compatible (e.g. MinIO) or a local/network path; the docs mention a network share but don't list SMB as its own vault type. |
      | Restore without the GUI | **Partly** | "Remotely restore" from the console for online devices; restoring onto a new PC is supported (same user, "Show items from other devices"). The **command-line restore syntax isn't documented** in the pages checked; `backup-tool` is the CLI the GUI wraps. |
      | Disk image and bare-metal restore | **Yes, with caveats** | Windows Disk Image item; bare-metal restore from a recovery environment. Current Windows generally boots on dissimilar hardware. Windows activation, the Comet device registration and our SOLO licence activation need re-doing; BitLocker volumes come back unprotected. Booster charge. |
      | Deduplication of a daily dump | **Yes (by design)** | Data-dependent (content-defined) chunking copes with inserts. The docs give no specific database-dump figures. |
      | Behaviour while offline | **Not documented** | It isn't stated whether scheduled jobs queue when a vault is unreachable, or whether a local-vault job runs while the device can't reach the Comet server. |

      **Accepted residual risk (Jeff, 2026-12-13).** Assume Comet backups don't run while the internet is down. That is accepted: the store can still restore with minimal loss (the last good backup, then the POA catch-up and the lane outboxes and journals). The design aims to **cover most situations, not every one**. The case it does not cover is a lane's disk failing while the internet is down, with unsent sales on it. Those sales are lost unless the lane's own journal can be recovered from the disk.

      **Before building, settle by lab test or by asking Comet:** (1) ~~local-vault backup with the internet down~~ (assumed not to work, accepted above); (2) the CLI or API restore path for a scripted "Restore store server"; (3) whether the API has a remote "run backup now"; (4) a bare-metal restore of a lane image onto a different PC model, including peripherals and licence re-activation; (5) the Booster price per lane.
    - **Target.** A replacement store server trading normally (quantities live, outboxes drained) within about two hours of a spare PC being available. *To confirm.* A pre-staged spare PC per region or per larger store shortens this further.
    - **Lane replacement** is the easy case: install, enrol, pull the catalogue. Only unsent sales matter, and those are in the old lane's journal or its Comet backup.

#### R8.2 Hierarchy: check against common retail/PoS classifications

| Common classification | v0 | Proposal |
|---|---|---|
| Corporation / group / holding company | `corporation` | Keep |
| Organisation / legal entity / licence holder | `organization` | Keep. Tax/company registration numbers go in `location_identifier` (R8.3) or organisation custom fields |
| Brand / banner / retail chain ("franchise" as a chain name) | `brand` | Keep. Caption it **Brand / Chain** in the UI |
| **Ownership model**: corporate-owned, franchised, licensed, concession / shop-in-shop, consignment, wholesale partner | — | **New lookup `ownership_type`**, key on location |
| **Franchisee / operator**: the business that runs one or more franchised stores | — | **New table `operator`** (code, name, contact, custom fields), key on location. 0 = UNASSIGNED / company-operated |
| Country, State / Province | `country`, `state_province` | Keep. City stays text on location |
| Region / SubRegion | `region` levels 1–2 | Keep, and add **level 3 = District / Area** (area-manager level), `district_id` |
| Store type / **store subtype** | `site_type` (flat) | `site_type` gets levels 1–2 with `parent_id` (as `region` has); new `site_subtype_id` |
| **Channel**: store, online, marketplace, wholesale, mobile/pop-up | — | **New lookup `channel`**. Default on location; also on `sales_document` and `stock_movement`, because click & collect or ship-from-store sells on one channel from another site |
| Store grade / cluster (A/B/C, climate, demographic, assortment cluster) | — | Retailer-specific, so it goes in user-defined classifications (R8.4), not fixed columns |
| Selling area / size band | — | `selling_area_m2 numeric` on location (sales per m²); size band is a classification |
| Open / close / refit dates (like-for-like / comp-store reporting) | — | `open_date`, `close_date`, `comp_from_date` (override, e.g. after a refit) on location. The comp flag is worked out in SQL against the reporting period |
| Workstation / Client / lane | `workstation` | Keep |
| Warehouse / DC | `site_type` WAREHOUSE | Keep |

**On the stock audit and both snapshots** (as-at copies, D24/D47) add `ownership_type_id`, `operator_id`, `district_id`, `site_subtype_id` and `channel_id`. That is five more `int` columns (about 20 bytes a row), in exchange for dashboards that need no join. `src_*.level_map.target_level` gains `OWNERSHIP_TYPE`, `OPERATOR`, `DISTRICT`, `SITE_SUBTYPE` and `CHANNEL`, so agents map Retail Pro levels onto them (D51–D52).

#### R8.3 Store identifiers: one physical store, many identifiers

**Gap.** Each source creates its own `location` row (natural key per source). A store that moved from RP9 to Prism, or that runs IntuiPOS beside Retail Pro, therefore appears as two or three locations. O25 (linking a source store to an IntuiPay `LocationUID`) is still open, and a store has only one `location_code`.

**Proposal.**
- **`core.location` = one row per physical site** (the master record), owned by IntuiForge, not by any one source.
- **New `core.location_identifier`**: `location_id`, `identifier_type_id`, `source_system_id` (nullable), `source_company`, `value` (text, D17), `valid_from`, `valid_to`, `is_primary`. Unique on (type, source system, source company, value, valid_from).
- **New lookup `location_identifier_type`**: `SOURCE_STORE_NO`, `SOURCE_STORE_CODE`, `SOURCE_STORE_SID`, `INTUIPAY_LOCATION_UID`, `GLN`, `ERP_CODE`, `SHOPIFY_LOCATION_ID`, `LANDLORD_UNIT`, `TAX_REG`, `PAYMENT_MERCHANT_ID`, `OTHER`.
- **The loader resolves a source store through `location_identifier`** (source system + subsidiary + store key). If there is no match, it creates a placeholder location plus its identifier. An admin can later **merge** a placeholder into an existing site: the identifier moves over and `location_id` is rewritten on that source's rows. This closes O25.
- `location_no` / `location_code` stay on location as the **display** number and code. The natural key of `location` itself becomes IntuiForge-owned (`location_uid`).

#### R8.4 User-defined classifications (other sources and retailer-specific groupings)

Custom columns (D61) hold values. They can't hold a hierarchy someone maintains, or a pick list. Proposal: a generic classification set, so a retailer or a source can add its own groupings without schema changes:

- `core.classification_set`: code, name, `applies_to` (`LOCATION`, `PRODUCT`, `CUSTOMER`, `VENDOR`, `EMPLOYEE`), `max_level`, `source_system_id` (NULL = retailer-defined).
- `core.classification_member`: set, code, name, level, `parent_id`.
- `core.entity_classification`: set, entity id, member id, `valid_from`, `valid_to`.

**Trade-off (needs a decision).** The fixed levels (R8.2) are copied onto the audit, so history is exact and summaries need no join. Classifications are **joined**. Location and product tables are small, so the join is cheap. With `valid_from`/`valid_to`, a report can join on `business_date` to get the as-at member, at the cost of a slightly more complex join. Option: add **three copied slots**, `location_group1_id`–`3_id` on location, the audit and the snapshots, each bound by configuration to one location classification set. The retailer's three most important groupings (e.g. cluster, mall group, climate zone) then get the same no-join, as-at treatment as the fixed levels.

#### R8.5 Custom fields: refinements to D61

1. **Move the captions to `core`.** `metra.custom_field_label` becomes `core.custom_field_def`, because IntuiPOS screens need the same captions as dashboards. Add `data_type` checks, `is_required`, and an optional `classification_set_id` that turns a `custom_text` field into a pick list. Dashboard XML pre-processing works as D61 describes.
2. **Extend the custom columns** to the tables D61 missed: `workstation`, `sales_tender`, `operator`, `brand` and `organization` (text 1–3 only on the small hierarchy tables).
3. **Source extension tables are the sanctioned pattern** for a source with many fields of its own: `src_<product>.<table>_ext`, 1:1 with the core row by `id` (D35: a product schema may refer to `core`, never the other way round). Custom SQL joins it where needed. `extra jsonb` stays for small or rare fields.
4. **Promotion rule:** when the same custom field turns up for two or more sources, it becomes a real column in `core`. This is the existing "anything that only fits one product goes to `extra`" rule, run in reverse.

#### R8.6 Questions for Jeff (answered 2026-12-13: D63–D73)

1. **R8.1:** (a) Do lanes post movements themselves and replicate the transaction rows up through the Loader, re-stamping `stock_date` at each tier, with `change_seq` kept for master data coming down? If so, IntuiPay's Location replication spec needs a matching revision. (b) Should one schema definition generate both the Postgres and the VistaDB 6 DDL? (c) Offline returns against a receipt that has already been purged from the lane: look it up upstream when online, and otherwise treat it as a return without receipt? (d) Does the lane catalogue carry customers for offline selling, or are customers looked up live like quantities? (e) *Answered 2026-12-13:* keep the products' own on hand as `source_on_hand_qty`, with the audit figure beside it, and both in the daily snapshot. Also confirmed: agent-loaded products use the product's quantity (`on_hand_qty` = `source_on_hand_qty`), and IntuiPOS runs its own daily routines from the audit (item 7). Also confirmed: an `OPENING_BALANCE` movement on first load, and a manual, audit-compliant on-hand build (re-baseline to the product, or set from a count), both posted as movements with a `stock_balance_document`.
2. **"Franchise":** is it the chain/banner (= Brand), the franchisee operator (R8.2 `operator`), or both? Do you want `ownership_type` as well?
3. **R8.2 additions:** accept, drop or rename District (region level 3), store subtype, channel, selling area, and open/close/comp dates.
4. **R8.3:** should one `location` row stand for each physical site, with sources mapped through `location_identifier` and admin merge? This changes the natural key of `location`.
5. **R8.4:** user-defined classifications joined (as-at through valid dates), plus the three copied `location_group` slots: yes / no / a different number of slots?
6. **R8.5:** move the captions to `core` with pick lists, add the source extension table pattern and extend the custom columns. Agree?

---

### Round 9 (2026-12-13): stock movement review, global products, tax areas, AI-ready SQL

**Decisions (Jeff, 2026-12-13, reviewing `core.stock_movement` and the sample data).** These are applied to the v0 DDL and the sample data.

| # | Question | Decision | Consequence for this design |
|---|---|---|---|
| D74 | Which keys are ULIDs (refines D25) | **Meaningful unique identifiers are ULIDs. Integer ids are fine where they are structural, but not for anything that must be identified across inventory boundaries (e.g. across Retail Pro subsidiaries).** | Integer: types the schema defines (source system, movement/document type, document status, cost method, order type) and the organisation hierarchy and classification sets, which have one owner. ULID: styles, variants, vendors, customers, employees, categories, sites, documents, and **tax codes, tax areas and tax rates** (tax was int). Unassigned rows of ULID tables use the fixed id `00000000000000000000000000`. Queries filter on codes (`'SALE'`), never on ids. |
| D75 | Global products, brand inventories (refines D18, D26) | **Basic product details are global. Each brand has its own inventory, which uses the global product table and holds only what differs. A blank column inherits the global value: the UI shows the global value, an edit overrides it, and clearing the edit brings the global value back. A regional brand variant is a brand with a parent brand: it inherits the parent brand's inventory, adds its own extra items and may override any detail. Inventory-level classifications are allowed. Prism follows the RP9 set-up; RP8 has no subsidiary.** | `core.product` becomes `core.style`; `style` and `product_variant` are global, keyed by `(source_system_id, source_key)`, with the Item / Style SID shared across RP9 and Prism subsidiaries. New `core.brand_item` (brand × variant): nullable overrides (cost, vendor, category l1–l3, tax code, local UPC, in range, active) plus the per-inventory source key (RP9/Prism `INVN_SBS` row; each RP8 main's item, matched to a global item on a configured key such as UPC or SKU). `brand.parent_brand_id`; `classification_set.brand_id`. View `core.v_brand_inventory` resolves each column: the brand's row, then the parent brand's row, then the global product. Text overrides carry translations and local names (Jeff: a blank falls back to global, so a brand can show e.g. a translated description or a local name): `brand_item.description` and `core.brand_style` (style descriptions 1–4, long description, language code). The agent maps each subsidiary to a brand (D52); a brand that spans subsidiaries in different countries becomes a parent brand plus a regional variant per country. |
| D76 | Tax (Retail Pro principle) | **Tax levels are used to calculate tax for specific locations.** | The item carries a **tax code** (`brand_item.tax_code_id`, else the global variant's). Each site carries a **tax area** (`site.tax_area_id`). `core.tax_rate` gives the rate per tax area × tax code × **tax level** (several levels, e.g. GST + PST) × valid-from date. `core.site_tax_rate()` resolves the total rate for a site, code and date. Movements and document lines store the code and the rate actually applied, so later rate changes never rewrite history. |
| D77 | Stock movement columns (refines D24, D26) | **ALU is SKU (generic, not Retail Pro specific). Size and attribute are joined from the variant, with a view summarising by style. The style UID is stored. Vendor and dept/class/subclass at the time are stored. Every movement has an employee; a cashier belongs only on a sale.** | `alu` → `sku` (movement, variant; `product_variant_code` type `SKU`). `product_id` → `style_id`. `size`, `attribute` and `qty_abs` dropped; `v_stock_movement_style` joins size, attribute and style details. Vendor and category l1–l3 (id + code) stay copied as at the time, taken from the resolved brand inventory row. `employee_id` NOT NULL (Unassigned employee when the source has none). New copied `doc_class`, and `CHECK (cashier_id IS NULL OR doc_class = 'SALES')`. New `tax_rate` column. |
| D78 | Orders in the stock audit (**reverses D12**) | **Purchase, transfer and sales orders appear in the stock audit with no stock movement (qty 0), so orders show chronologically and fulfilment is trackable. Sales orders have an order type (Retail Pro: customer, special, layaway, register, company register). Same rules as other documents: details not about the movement stay in the order tables.** | New movement columns `order_qty` (signed change to the order line's outstanding quantity), `order_type_id`, `order_document_id`, `order_line_id`. Order documents post rows with `qty = 0`; a receipt, sale or transfer that fulfils an order line carries its stock `qty` **and** a negative `order_qty` against that line in the same row. Outstanding on any line as at any date = `sum(order_qty)`. New movement types ORDER_PLACED, ORDER_CHANGED, ORDER_CANCELLED, ORDER_CLOSED; new lookup `core.order_type`; `order_document.order_type_id`. `document_type.affects_stock` still means "changes on hand". View `v_order_outstanding`. |
| D79 | Rounding and signs (restates D60) | **Summaries are always based on the right number of decimal places, as Retail Pro does: line values rounded, then summed.** | Reports sum `line_*` (rounded to the currency's decimals, half away from zero; `currency.decimals`, 2 for NZD/AUD). `doc_line_*` is for reconciliation only and must not be summed for reports. Tax by rounded subtraction. Ratios (GM %, average price, sell-through) from rounded sums. Movement money is signed with the stock change (a sale is negative), so it sums with qty; `v_sales_line` and other reporting views show sales and units as positive. |
| D80 | Structure for AI-written SQL | **An AI agent may generate SQL for DevExpress dashboard data sources; executing the SQL is the dashboard's domain.** | (1) `COMMENT ON` the key tables and columns (sign rule, stock_date rule, `doc_line_*` reconciliation only), so the rules are in the catalog the agent reads. (2) Reporting views as the stable contract: `v_sales_line`, `v_stock_movement_style`, `v_on_hand`, `v_order_outstanding`, `v_document_header` (replaces the polymorphic `document_id` join), `v_brand_inventory`. (3) `metra.metric`: vetted measure definitions (SQL expression, grain, description) the agent reuses. (4) `metra.data_source` descriptions double as worked examples. (5) `core.calendar_day` for period joins instead of date arithmetic. (6) Custom field captions (`metra.custom_field_label`) read before custom columns. (7) Standard parameter names stay O33. |
| D81 | Where line rounding happens (refines D60, D79) | **The Retail Pro agents follow the Retail Pro rules; no rounding decision sits in the database itself. It could be an option that IntuiMetra applies to line summaries as well, so the RP data agents need not pre-process that part.** | `source_system.round_lines_in_db` (default on) and `money_decimals` (2). A BEFORE INSERT/UPDATE trigger on every core table with `doc_line_*` columns fills each NULL `line_<x>` from `doc_line_<x>` rounded half away from zero, and sets `line_ext_tax` by rounded subtraction. A value the agent supplies is kept, so an agent may still round itself; on UPDATE a changed `doc_line_<x>` re-rounds `line_<x>` unless the statement also set it. Agents can therefore send only the unrounded document values. |
| D82 | Which agent is built first (Jeff, 2026-12-13) | **The RP9 agent is built first, then RP8.** | RP8 came first only because the legacy RP8 Datastore was the foundation for the approach, which doesn't define the build. Two RP9 clients are interested in dashboards now, and two RP8 clients may be. Prism follows RP9 closely: its schema is nearly the same (D10). |
| D83 | Store allocations on PO and TO items; order types (Jeff, 2026-12-21; restores a level D12 dropped) | **A PO or TO is a header, its inventory items, and store allocations under every item, even for a single store: the item's order qty equals the sum of its allocations. Drop ship and marked for are PO types on the header,** as in Retail Pro (`PO_TYPE` 0 Drop Ship, 1 Marked For, 2 Multi-Sub Drop Ship, 3 Multi-Sub Marked For; TO `TO_TYPE` 0 Single, 1 Multi-Sub). Retail Pro's single/multi is subsidiaries; multi-store is read from the allocations. Field mapping for RP8, RP9 and Prism: §"Retail Pro PO and TO fields" under the order documents section. Marked-for allocations are carried into a transfer order, and from the TO into picking/packing slips the warehouse uses to prepare shipments. | The RP8 datastore work and RP9 have this level (`PO_QTY`: per item per store `ORD_QTY`, `RCVD_QTY`; `TORD_QTY`: `ORD_QTY`, `SENT_QTY`), but the schema draft followed D12's summary and left it out. Built (2026-12-21, schema draft and dev database): `core.order_line_allocation` (`line_id` → `order_document_line`, `dest_site_id`, `ordered_qty`, `fulfilled_qty` = received for a PO or sent for a TO, `cancelled_qty`, generated `outstanding_qty`, `from_allocation_id` from a TO allocation to the PO allocation it came from, plus `source_system_id`; `document_id` and `site_id` copied from the line by trigger; unique (`line_id`, `dest_site_id`)); the PO/TO types added to `core.order_type` and mapped from the source; ship-to, bill-to and marked-for stores on `order_document` as Retail Pro holds them. Data scope (M50, seen from either end): an order is seen by its location, counterpart, ship-to and marked-for locations and by every store with an allocation on it; a line by its own locations or when its order is seen; an allocation by the raising location or its own store only. A store on a multi-store PO therefore sees the PO and its lines (line quantities include the other stores) but only its own allocation; `core.order_store_count` gives the store count whatever the scope, so `multi_store` stays right. `report.order_rows` has ALLOCATION rows (`alloc_*` measures, the store's identifiers) and the type, store and approval columns. Allocations that don't sum to the item qty are a Data Health finding, not a load failure. Picking/packing slips: advice documents linked to their TO (an order type to add), no stock effect; the transfer slip is the shipment (not built yet). |
| D84 | When a transfer reaches the receiving location (confirmed by Jeff, 2026-12-22; changes D31) | **The receiving side moves when the source records the receipt, not when the slip is made.** RP9 leaves an unreceived slip out of the receiving store's on hand, so posting both sides at once would overstate it. | `transfer_document.in_stock_date` = the arrival date of the slip's receiving voucher, never before the slip's `stock_date`, then fixed; NULL = in transit. `transfer_document_line.received_qty` = what arrived. `TRANSFER_OUT` keeps the slip's `stock_date`. Verification dates stay information only (D31). |
| D85 | Receiving side of a transfer, per product (Jeff, 2026-12-22) | **RP8 has outslips and inslips. RP9 and Prism use a voucher as the inslip.** The voucher's slip flag (`SLIP_FLAG` 1) is what should mark it, but Retail Pro's RP8 to Prism importer is known to leave the flag null. Such a voucher has the slip's source store, a slip number and a blank vendor code. **So a voucher with no vendor code is a received transfer too;** one with a vendor code is a normal receipt. | Every agent treats a voucher as a received transfer if the slip flag is set **or** the vendor code is blank, and **sets `receipt_document.slip_flag` in PostgreSQL either way (Jeff)**. Where it had to correct the flag, `extra.slip_flag_corrected` is true, so a later export can put it right in Retail Pro (`source_key` is the voucher SID). Agents never write to Retail Pro. One transfer = one `transfer_document`: the outslip gives `TRANSFER_OUT`, the inslip or vendorless voucher gives `in_stock_date`, `received_qty` and `TRANSFER_IN`. The voucher is kept as a flagged `receipt_document` with `transfer_document_id`, moves no stock of its own, and isn't in `report.receipt_rows`. With no linked slip, the voucher itself makes the `TRANSFER_IN`. **Any query straight on `core.receipt_document` for vendor receipts must filter on `NOT slip_flag`.** **RP8 agent:** pair the inslip with its outslip (`fidSlipType`, `fidOutSlipNum`). **Prism agent:** where the link to the slip is missing, match on source store and slip number; the voucher fields that hold them are to be confirmed on imported data. **RP9 agent:** built; a received transfer with no linked slip raises a warning. |
| D86 | ASNs (Jeff, 2026-12-22) | **An ASN is a voucher that turns into a regular voucher when the store receives it, so in Retail Pro it is transient. PostgreSQL keeps it and links the voucher to it.** An ASN never moves stock; the regular voucher does. | ASN = `order_document` of type `ASN`. The voucher has `asn_no` and `asn_document_id`. On receipt the ASN is FULFILLED, with what arrived and what didn't per line; one that leaves the source without being received is CANCELLED. RP9 appears to convert the same record (`VOU_CLASS` 2 to 0, same `VOU_SID`, new `VOU_NO`, old number in `ASN_NO`), so the link is by SID, then by number. An ASN received between two runs is never seen: its voucher still has `asn_no`, but there is no ASN document. Every agent reads its open ASNs in full on every run, so the loader can tell which are gone. |
| D87 | How much history is loaded (Jeff, 2026-12-22) | **A first load reads 10 years of documents by default.** RP8 is 26 years old, so a source can hold far more. | A setting on the first load: 10 whole years from 1 January by default, another number, a date, or everything. It goes by the document's own created date, not when it reached head office, so old documents imported recently are left out too. The opening balance covers what is before the start, so on hand is still right. **The start is fixed at the first load** (`sync.agent.history_from`): moving it back later would count that stock twice. Items, customers, suppliers and stores are always loaded in full. A document from before the start that changes after the first load isn't read, so it shows as an on-hand difference: negligible at 10 years, but not with a recent start. *Not decided:* whether documents already loaded are removed once they pass 10 years. |
| D88 | Partitions and indexes on the stock audit (2026-12-22; Jeff asked for the indexes to be optimised) | **`stock_movement` is partitioned by year, not month, with 10 indexes instead of 15.** Daily snapshots stay monthly. | Sales reports filter on the business date, but the partitions are by stock date, so no partition can be ruled out: each report is planned against, and locks, every partition and all its indexes. Measured with 26 years of months: a one-month sales report took about 270 ms to plan and 5,268 locks, out of about 6,400 for the whole server at the default setting. By year: 5 ms and 362 locks. Dropped: brand, region, category, movement type and source system indexes. A year that already has monthly partitions keeps them. |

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
- **Partition by year on `stock_date` (D88).** Old years become read-only, and dropping or archiving works per partition.
- **BRIN index on `stock_date`** (and on `business_date`): tiny, and ideal for an append-mostly table in date order.
- **B-tree composite indexes** for the common report slices, each leading with the slice and ending with the date:
  - `(store_id, stock_date)`
  - `(variant_id, store_id, stock_date)`: item history, drift checks
  - `(vendor_id, stock_date)`
  - `(document_id)`: drill-through to documents, and the loader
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
- **Store allocations (D83):** under every line, the qty per store (ordered, and received for a PO or sent for a TO), even for a single store. The PO/TO type (drop ship or marked for; single or multi-subsidiary) is on the header. Whether an order is multi-store is read from its allocations (more than one store), not from the type.

#### Retail Pro PO and TO fields (D83, checked 2026-12-21)

Checked against the RP9 schema (`Documentation/CMS 20261104 0758.sql`: `PO`, `PO_ITEM`, `PO_QTY`, `TORD`, `TORD_ITEM`, `TORD_QTY` and their column comments), Prism's object models and data service schema (PrismSDK `Prism.Model.PurchaseOrder`, `POQuantity`, `TransferOrder`, `TOrdQty`; RP8toPrism `RPSODS/rpsods.sql`), and RP8's field list (RP8toPrism `RProV8TableSchema/POs.txt`, `TOs.txt`).

**The type fields.** In Retail Pro, "single" and "multi" mean subsidiaries, not stores.

| Field | Values | RP8 | RP9 | Prism |
|---|---|---|---|---|
| PO type | 0 Drop Ship, 1 Marked For, 2 Multi-Sub Drop Ship, 3 Multi-Sub Marked For | `fidPOType` (enum; values to confirm from an RP8 database) | `PO.PO_TYPE` | `po.po_type` |
| TO type | 0 Single subsidiary, 1 Multi-Sub | none found (RP8 TOs have no type field) | `TORD.TO_TYPE` | `TransferOrder.ToType` |
| Multi-store | more than one store allocation on the order | per-store qty on each item | count of `PO_QTY` / `TORD_QTY` stores | count of `POQuantity` / `TOrdQty` stores; `auto_po_config.multi_store` is an auto-PO option, not a PO field |

**Header stores.**

| Meaning | RP8 | RP9 | Prism | Datastore (`order_document`) |
|---|---|---|---|---|
| Store raising the PO, or the TO's origin (transfer from) | Store/Station; TO `fidTOTransferFrom` | `PO.STORE_NO`; `TORD.STORE_NO` | `store_sid` | `site_id` |
| Ship-to (where a PO is delivered; the warehouse on a marked-for PO) | `fidPOShipTo` | `PO.SHIPTO_STORE_NO` | `shipto_store_sid` | `ship_to_site_id` (to add) |
| Bill-to | `fidPOBillTo` | `PO.BILLTO_STORE_NO` | `billto_store_sid` | `bill_to_site_id` (to add) |
| Marked-for (single-store marked-for PO) | `fidPOMarkedFor` | `PO.MARKEDFOR_STORE_NO` | `markedfor_store_sid` | `marked_for_site_id` (to add) |

RP9 stores are numbered within a subsidiary (`SBS_NO` + `STORE_NO`), Prism's by SID, RP8's by store number; the agent resolves each to one `core.site`.

**Allocations: quantity per item per store.**

| Meaning | RP8 | RP9 | Prism | Datastore |
|---|---|---|---|---|
| PO qty for a store | store on order (`fidStrOrd`), with case qty | `PO_QTY.ORD_QTY` by (`PO_SID`, `ITEM_POS`, `SBS_NO`, `STORE_NO`) | `POQuantity.ord_qty` by `po_item_sid`, `sbs_sid`, `store_sid` | `order_line_allocation.ordered_qty` |
| PO qty received for a store | store received (`fidStrRcvd`) | `PO_QTY.RCVD_QTY` | `POQuantity.rcvd_qty` | `fulfilled_qty` |
| TO qty for a store | per-store qty on the TO item; totals `fidTOItmTotalQty`, `fidTOItmTotalQtySent` | `TORD_QTY.ORD_QTY` | `TOrdQty.ord_qty` | `ordered_qty` |
| TO qty sent to a store | as above | `TORD_QTY.SENT_QTY` | `TOrdQty.sent_qty` | `fulfilled_qty` |

- **Signs on TO quantities (Prism documents this; checked on RP9 data 2026-12-22):** a positive `ORD_QTY` is the qty assigned to that store. A negative one, on the origin's row, is **the line's own ordered qty**. The two should match, but Retail Pro lets the stores be allocated more than the line (TO 00000216 line 3: 4 ordered, 7 allocated), so the difference is loaded as it is and noted. Where there is no negative row, the line qty is the sum of the allocations.
- **RP9 lines hold no quantity:** `PO_ITEM` and `TORD_ITEM` have no qty column. A PO line's qty is the sum of its `PO_QTY` rows, as RP9's on-order counter adds them.
- **Marked-for POs in RP9 (POs 6 and 7):** a single-store one holds its whole qty on the ship-to store's row, and only `MARKEDFOR_STORE_NO` says who it is for, so the agent allocates it to that store and keeps the ship-to in `extra.held_at_store`. A multistore one has a `PO_QTY` row per store and still carries a store in `MARKEDFOR_STORE_NO`, which doesn't describe the split. The type is 1 for both; the rows tell them apart.
- **Over-receipts are kept as they are** (ordered 9, received 10 gives −1 outstanding), as RP9 holds them.
- Summing raw TO quantity rows would cancel to zero, which would break TO reporting.
- **Multi-subsidiary lines:** `PO_ITEM.SRC_SBS_NO` / `TORD_ITEM.SRC_SBS_NO` records which subsidiary an item was pulled from on a multi-sub PO or TO. Kept on the line.

**Other header fields that matter for PO and TO reporting.**

| Meaning | RP9 | Prism | Datastore |
|---|---|---|---|
| Status | `PO.STATUS` | 0 Pending, 1 Completed, 2 WIP | `order_status` (mapped) |
| Approval | `APPROV_STATUS` (Approved, Rejected, Waiting for approval, On hold; **numbers to confirm**: the RP9 comment and XML definitions list the names without numbers. Every PO has 2, new ones included; counting from 0 that is Waiting for approval. The agent keeps the raw code in `extra`), `APPROVBY_ID`, `APPROV_DATE` | same | approval status, by, date (to add) |
| Pending PO; held; active; verified | `PENDING_PO`, `HELD`, `ACTIVE`, `VERIFIED` | same | flags (to add) |
| Raised from a sales order | `FROM_SO`, `SO_SID` | same | link to the SO's `order_document` (to add) |
| Reference PO | `REF_PO_SID` | same | link (to add) |
| Season | `SEASON_ID` | `season_sid` | `season_id` (to add) |
| Dates | `CREATED_DATE`, `SHIPPING_DATE`, `CANCEL_DATE`, `SENT_DATE`, `SUBMITTED_DATE` | same | `business_date`, `ship_date`, `cancel_date`; sent and submitted (to add) |
| Reason; carrier | `DOC_REASON_ID`; `CARRIER` | `po_reason_sid` | `reason_id`; carrier (to add) |
| TO source document | `TORD.REF_DOC_TYPE` + `REF_DOC_NO` (3 = PO, 7 = voucher, i.e. a receipt) | `RefDocType` + `RefDocSid`/`RefDocNo` (1 Invoice, 2 TO, 3 PO, … 7 Voucher, 13 ASN) | link to the source PO or receipt (to add) |
| TO activation | `TORD.ACTIVATE_DATE` | same | (to add) |

**For marked-for flows:** a marked-for PO is delivered to its ship-to store (the warehouse) and received there. The TO that distributes it refers back to the PO (`REF_DOC_TYPE` 3) or to the receipt voucher (7). Storing that reference lets reporting follow a store's quantity from PO allocation to TO allocation, the transfer slip and the store's receipt.

**Datastore changes (D83, built 2026-12-21 in the schema draft and the dev database):**
- `core.order_type`: PO and TO types as rows (`PO_DROP_SHIP`, `PO_MARKED_FOR`, `PO_MULTI_SUB_DROP_SHIP`, `PO_MULTI_SUB_MARKED_FOR`, `TO_SINGLE_SUB`, `TO_MULTI_SUB`) with `delivery` and `subsidiary_span` attributes, so a report can group by either; the source value maps through `src_<product>.lookup_map` as for other lookups.
- `order_document`: ship-to, bill-to and marked-for sites; approval status, by and date; pending, held, active and verified flags; season; sent and submitted dates; carrier; activation date; links to the source sales order (`sales_order_id`), reference PO (`ref_order_id`, also the PO a TO distributes) and receipt (`ref_receipt_id`, the voucher a TO distributes), plus the source's `ref_doc_type` and `ref_doc_no` for when that document isn't loaded; `reason_id`.
- `order_document_line`: `source_subsidiary_id`.
- `core.order_line_allocation`: as in D83, with the sign rule applied by the agent.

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

The draft is `Documentation\Schema\intuiforge_v0_draft.sql` (PostgreSQL 15+, database `intuiforge`), with the cluster roles in `intuiforge_v0_roles.sql`. It is installed identically at every Postgres tier (store server and POA). Tags: `[PoS v0]` for O16 items, `[Repl v0]` for replication items (O22). Updated 2026-12-13 for Round 8 (D63–D73) and Round 9 (D74–D81), and verified on PostgreSQL 18 (scratch database, smoke test of sites, identifiers, on hand, reconciliation and chain checks).

| Area | Tables | Notes |
|---|---|---|
| Schemas | `core`, `metra`, `pos` (empty), `sync`, `stage`, `src_rp8` / `src_rp9` / `src_prism` (created by `core.create_source_schema()`; call it again for `src_shopify`) | `core` refers to nothing outside itself (D35, D37) |
| Types | Domains `id_t` (ULID), `key_t`, `code_t` (text, `COLLATE "C"`), `money_t`, `qty_t`, `rate_t`, `local_ts`; `core.new_id()` | D3, D17, D25 enforced in one place |
| Lookups | `source_system` (RP8, RP9, PRISM, INTUIPOS; D45), `cost_method` (D29), `document_type`, `document_status`, `movement_type`, `tender_type`, `card_brand`, `currency` + `exchange_rate`, `tax_code`, `price_level`, `reason_code`, `unit_of_measure`, `size_scale` + `size_scale_value`, `season`, `customer_type`, `employee_role`, `fiscal_calendar` + `fiscal_calendar_day` | Int ids, `GENERATED BY DEFAULT` so replication can insert the owner's ids. **Id 0 = UNMAPPED/UNASSIGNED** everywhere, so FKs default to 0 |
| Hierarchy (D47, D67–D68) | Fixed: `corporation`, `subsidiary` (was organization), `country`, `brand` (franchise or chain; carries `corporation_id`), `region` (level 1 Region / 2 Sector / 3 District) | Each fixed level is its own key on `site` and is copied onto the audit and snapshots; all default to 0 = UNASSIGNED |
| Site classifications (D70) | Optional keys on `site`: `state_province`, district (`region` level 3), `site_type` + subtype (`site_type` level 2), `channel`; open-ended `classification_set` / `classification_member` / `entity_classification` (SITE, PRODUCT, CUSTOMER, VENDOR, EMPLOYEE; dated) | Joined in analytics, never copied onto the audit |
| Dimensions | `site` (D69, was location: physical store within a brand; `site_uid` ULID, fixed and optional hierarchy keys, open/close/comp dates, resolved cost method / end-of-day / retention, `merged_into_id`), `site_identifier` + `site_identifier_type` (any number of dated identifiers per site: source store no/code/SID, IntuiPay LocationUID, GLN, ERP, Shopify...), `customer_card` + `v_lane_customer_lookup` (D66: club card, store credit, tax exempt), `workstation` (= IntuiPay ClientID), `employee`, `vendor`, `customer`, `product_category`, `product` (style), `product_variant`, `product_variant_code`, `product_price` | Sourced-row columns, `[PoS v0]` audit columns, `[Repl v0]` `change_seq` |
| Documents | `sales_document` / `_line` / `sales_line_tax` / `sales_line_discount` / `sales_tender`; `receipt_*`; `transfer_*`; `adjustment_*`; `order_*`; `price_change_*`; `stock_balance_document` / `_line` (OPENING / REBASELINE / COUNT, R8.1 item 6); `document_sequence` | Headers: status, reversal links, `site_uid`, lane chain `workstation_seq` / `chain_hash` / `chain_signature` (R8.1 item 10), workstation, till/session, frozen `stock_date`, `change_seq`. Lines carry `source_system_id` (D45) |
| Stock (`core`) | `stock_movement` (yearly partitions on `stock_date`, D88; = arrival at this tier; `site_stock_date` = the store's date, for re-seeding; copies the fixed hierarchy keys as at the time; built per tier, not replicated), `stock_position` (`source_on_hand_qty` = the product's figure only), `stock_snapshot_daily` / `_monthly` (moved from metra: `source_on_hand_qty` never rewritten, `audit_on_hand_qty`, generated `on_hand_qty` and `on_hand_diff`), `site_snapshot_state`, `stock_snapshot_dirty`; functions `audit_on_hand()`, `audit_on_hand_set()`, `rebuild_stock_audit_snapshots()`; view `v_on_hand`; `core.ensure_month_partition()` | Audit on hand = last snapshot + later movements (benchmarked R8.1 item 5). Movement types add OPENING_BALANCE and BALANCE_ADJUSTMENT |
| IntuiMetra (`metra`) | Definitions (replicated down, D44): `app_user`, `user_group`, `user_group_member` (D54); `data_source` (SQL) and `dashboard` (DevExpress layout), each with an owner (D53); `dashboard_data_source`; `metra.can_see()`. Snapshots moved to `core` (Round 8) so IntuiPOS can use them; `custom_field_label` captions become per-client SQL aliases (D71) | Owner: none = public, else one of site / brand / user / group. ADMIN sees all |
| As-at time | `sync.last_update` view (D56) | Last successful run per active agent, for the window title / Viewer header |
| Source schemas | `src_*.lookup_map` (product code → lookup **code**), `src_*.level_map` (agent setup: product level → hierarchy level and value, D51–D52), `src_*.subsidiary_setting` (cost method etc.) | Replace the single `lookup_source_map` |
| Control (`sync`) | `agent` (tier STORE / POA), `sync_run`, `sync_watermark`, `sync_error`, `snapshot_run` (DAILY and RECONCILE_WEEKLY / ON_DEMAND / DIRTY / MONTH, with rows changed and net difference) | |
| IntuiPOS replication (D63) | `sync.document_receipt` (one row per committed incoming document; idempotent re-sends), `sync.workstation_chain` (last verified seq / hash / key per lane), `sync.replication_cursor` (change_seq cursor per upstream and stream) | One document per request; the receiver does the work and confirms the document id |
| Replication | `core.change_seq_seq` + `core.bump_change_seq()` trigger on every table with `change_seq` | Same "changes since seq N" pattern as the IntuiPay spec |

Changes from the first draft (D36): renamed `fq*` to `core`/`sync`/`stage`; snapshots moved to `metra`; per-source maps replace `lookup_source_map`; `store` + `company` became `location` + the hierarchy tables; `NATIVE` became `INTUIPOS`; `source_system_id` added to lines, tenders and snapshots; `[Repl v0]` columns added. Round 8 (2026-12-13): location → site, organization → subsidiary, subregion → sector; brand under corporation; state/province and site type no longer copied onto the audit; snapshots back in `core` with both on-hand figures; balance documents, reconciliation, replication and lane-chain tables added. Round 9 (2026-12-13): `product` → `style`, `alu` → `sku`; global style and item with brand inventories (`brand_item`, `brand_style`, `v_brand_inventory`, `brand.parent_brand_id`); tax codes, areas and rates as ULIDs with `site_tax_rate()`; movement `doc_class`, required `employee_id`, sales-only `cashier_id`, `tax_rate`, order columns (orders in the audit with qty 0); size, attribute and `qty_abs` dropped; database line rounding (`fill_line_rounding` trigger, per source); reporting views `v_sales_line`, `v_stock_movement_style`, `v_order_outstanding`, `v_document_header`; `metra.metric`, `core.calendar_day` and catalog comments.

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
