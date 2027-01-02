# IntuiMetra — application design note

**Status:** draft for review. First written 2026-12-13, revised 2027-01-01.
**Scope:** the IntuiMetra application layer on the `intuiforge` PostgreSQL datastore: designing dashboards, Custom Views, data agents, automation, the web viewer, security and licensing.
**Companion documents:**
- `RP8Datastore-NET8-Conversion-Analysis.md`: the datastore and its decisions D1–D82.
- `Schema/intuiforge_v0_draft.sql`: §7 is the `metra` schema; §8 is the `sync` control tables.
- IntuiPortal `docs/design/alerts.md` §13: licence seats, `<LicenceType>`, check-in.

Decisions here are numbered **M1…** so they don't clash with the datastore's D-numbers.
- **Decided** means Jeff has said so.
- **Recommended** means proposed in this note and waiting for review.

**Two kinds of "agent":**
- A **data agent** is a connector program in `Agents\{AgentName}\` that moves data in and out (§6).
- An **AI agent** is optional help for writing data sources and dashboards (§4.5).

---

## 1. Background and the problem being solved

IntuiMetra follows the **principles** of FlexQuery 360: a Windows app for designing DevExpress dashboards, plus a web viewer for using them. It is **built from the ground up** (M1, decided).
- Jeff keeps the IP of FlexQuery 360 and FQDMA, so none of their code is reused. The same applies to the legacy FlexQuery V5 integrations referred to here.
- Where their behaviour matters, it is described in words and built fresh.

FQ360 designed dashboards with the DevExpress **WinForms** dashboard designer and showed them with the **web** dashboard components. Some dashboards designed in WinForms didn't work on the web. The dashboard XML format is shared, but the WinForms designer can save things the web runtime can't resolve or won't run:

| Cause | What happens on the web |
|---|---|
| Inline connection parameters, or connection names that only exist in the WinForms app's config | The web server can't resolve the connection |
| Custom SQL queries | Blocked by default in the web dashboard for security |
| Custom functions, object/EF data sources or event handlers registered only in the WinForms process | Unknown on the server |
| WinForms custom dashboard items | No web counterpart unless a JS item is also written |
| Excel or extract data sources with local file paths | The server can't see the file |
| A different DevExpress version for designer and viewer | Subtle differences in behaviour |

Only the last cause comes from version drift. The rest come from **designing in one runtime and running in another**. The fix is one runtime.

## 2. The two products

**M32 (decided, 2026-12-19): IntuiMetra is a dashboard viewer by default; IntuiMetra Central is the customisation and automation tool.** They are separate products with separate licences (§8).

| Product | Who uses it | What it does |
|---|---|---|
| **IntuiMetra** (the server) | Viewers, from any browser on the company network or VPN | Delivers the web dashboards, **viewer only**: a Custom View selector, the dashboards, and a URL per Custom View (§5.5). It also hosts the shared backend, the designer endpoint and the data agents, and schedules and runs automation (M61) |
| **IntuiMetra Central** (WinForms, name confirmed) | Back office: usually one user; also IntuiForge and business partners building customisations | Designs dashboards and Custom Views (by opening the web designer), builds maps and steps, defines automation (§5.2), manages users, groups and permissions, imports and exports Custom View packages (§5.6), and exports data to Excel interactively |

- **M24 (decided): no separate viewer product.** IntuiMetra itself delivers the web dashboards, so the working name "MetraGo" is dropped. "IntuiMetra Server" in this note means the IntuiMetra server install.
- **M7 (decided):** IntuiMetra Server runs **on the datastore server**, beside PostgreSQL and the RIQ LicenceServer.
- **Central creates and changes; the server runs (recommended).** Without Central, the server still runs the data agent refreshes (e.g. RP9 input; otherwise there's no current data) and any automation shipped in a Custom View package (e.g. a nightly Excel export built as paid customisation). Only Central can create or edit them. A customer without Central gets changes as new package versions.
- **A "canned" install** is IntuiMetra without Central: view-only, with Custom Views supplied as packages by IntuiForge or a business partner, and paid customisation delivered the same way.

## 3. Architecture

```
 IntuiMetra Central (WinForms)                 Browsers (VPN / LAN)
 ┌──────────────────────────┐                  ┌──────────────────┐
 │ Custom Views, maps,      │                  │ Web viewer       │
 │ automation, users        │                  │ (viewer only)    │
 │ ┌──────────────────────┐ │                  └────────┬─────────┘
 │ │ WebView2: DevExpress │ │                           │ https
 │ │ web dashboard        │ │                           │
 │ │ DESIGNER             │ │                           │
 │ └──────────┬───────────┘ │                           │
 └────────────┼─────────────┘                           │
              │ https + client certificate              │
 ┌────────────▼─────────────────────────────────────────▼─────────┐
 │ IntuiMetra Server (the datastore server)                       │
 │  Designer + management API ──┐       ┌── Web viewer endpoint   │
 │                              ▼       ▼                         │
 │        Shared dashboard backend (one library)                  │
 │        storage · connection provider · functions · policy      │
 │                              │                                 │
 │        Export builder ──── Agents\{Name}\ (data agents)       │
 │                              │                                 │
 │        PostgreSQL `intuiforge`        RIQ LicenceServer        │
 └────────────────────────────────────────────────────────────────┘
```

- **M2 / M25 (decided, 2026-12-19): web only.** Dashboards are designed only with the DevExpress **web** designer, which IntuiMetra Central opens in a WebView2 control, and shown only with the web viewer. A dashboard that saves is therefore guaranteed to run in the viewer. See §3.1.
- **M3 (recommended): one shared dashboard backend.** A single library holds the dashboard configurator, Custom View storage, the connection provider, any custom functions and the data-source policy (§4.3). The designer endpoint, the web viewer and the automation engine all use it, so they behave the same way.
- **M4 (recommended): Central is a client of the server, like IFMonitor with HermesServer.**
  - It uses IntuiMetra Server's management API for Custom Views, maps, users and groups, automation jobs, run-now, run logs and licence status.
  - Designing happens in WebView2 against the server's designer endpoint.
  - The PC holds **no database credentials**, and design, viewing and automation all use the same data and the same licence check.
  - A local in-process designer for offline work is possible later if needed (O-M5).
- **M5 (recommended): ASP.NET Core with the DevExpress JS dashboard control** hosts the web viewer, with Razor Pages for sign-in and navigation. The Blazor dashboard component wraps the same JS control and backend, so it's a choice of host, not engine:

  | | ASP.NET Core + JS control | Blazor wrapper |
  |---|---|---|
  | Client features (events, extensions, custom items) | All, directly | Through JS interop; can lag the JS API |
  | Connection | Plain HTTPS requests | Blazor Server holds a live connection and server memory per user, sensitive to VPN latency and drops |
  | Many store browsers at once | Simple, scales easily | Heavier |
  | Customisation language | JavaScript / TypeScript | Mostly C# |

  A viewer-only site needs little customisation, so the deciding factors are weight and reliability over the VPN. Custom dashboard items, if any, are written once, as web items.

### 3.1 Why web only

- **One runtime:** a dashboard built in the web designer runs in the web viewer, with no question whether it works there.
- **WinForms dashboards don't help automation.** Automation runs on the server with DevExpress's non-visual `DashboardExporter`, which loads a dashboard, fills its data and exports to PDF, image or Excel with no UI. Printing is an exported PDF.
- **No database credentials on PCs.** The WinForms designer fills its data on the PC, which would undo M4.
- **Direction of travel:** DevExpress publishes what the web dashboard supports compared with WinForms, and states its intent to expand the web offering. Maintenance releases add to the web side.
- **The trade-off:** the WinForms designer is more mature, notably its data source wizard and query builder. Views reduce that gap, because data sources become simple selects over documented views. There is a lot of ground to cover before a user feels restricted.
- **Prove it in the first spike (recommended):** list the dashboard features existing FQ360 dashboards actually use (item types, formatting rules, calculated fields, parameters, drill-down, master filtering, exports), build each in the web designer on the current DevExpress version, and note any gap. Gaps are covered by JS extensions or custom web items, or watched for in DevExpress releases.
- **Upgrades:** designer and viewer always run the same DevExpress version, because there is one backend. Before each upgrade, the validator's preview exports of every published Custom View are compared before and after.

## 4. Data

### 4.1 One database, one dashboard connection

- **M6 (decided):** PostgreSQL is the schema everything is pre-processed into, so dashboards use **one connection**.
- **M6a (recommended):** the connection is named `IntuiMetra` and resolved by the shared backend's connection provider. The validator rejects any other name, and no dashboard stores connection parameters.
- **The dashboard login** is `intuimetra_reader`: it reads the `report` views and the `core` tables, and can't write or create anything (M47, §7.1a). The database enforces that for every dashboard and Explore query, including SQL written by an AI agent. Saving a view uses a second login, `intuimetra_author`.

### 4.2 Views replace FQ360's SQL macros

FQ360 assembled SQL from macro snippets that allowed for different source databases, and the macros also helped AI. Both jobs are now done better by **PostgreSQL views** (M8, decided):
- One schema, so no dialect handling.
- Data agents load data already transformed, so view SQL stays simple and fast.
- Commonly used SQL lives in views, which are easy for AI agents to find and use.

| Layer | Contents |
|---|---|
| Agent schemas and `stage` | Rows as a source holds them, loaded by data agents (e.g. `shopify` customers and orders, §6.2) |
| `core` | The canonical datastore schema (D-decisions) |
| Reporting views (`report`) | Named for what they answer (sales by site and day, on hand…). Grain and units stated. Materialized where heavy. May combine `core` and agent schemas |

**Every reporting view and column gets a `COMMENT ON`** describing meaning, units and grain, so people and AI agents read the semantic layer straight from the catalog (D80).

**Where things go (M47, decided 2026-12-20):**
- **Views written for dashboards and analysis go in `report`, not `core`.** `report` holds views only; the data stays in `core`. A view in one schema reads tables in another in the same database at no cost, and runs with its owner's rights. The `core.v_*` views are plumbing that loaders and IntuiPOS share; `report` views build on them.
- **The `report` views are the documented layer,** listed first for designers and AI agents. Dashboards can also bind to `core` tables and join them to views in the visual query builder, since the dashboard login reads both (§7.1a).
- **Helper data:**
  - a calendar (one row per date with fiscal year, period, week and 4-5-4 position) is business data shared with IntuiPOS, so it's a `core` table, filled by the loaders or a generator;
  - named relative date ranges (today, week to date, month to date, last week, same period last year) are `report` functions worked out from today's date, never stored rows that go stale (built, M59, §5.12);
  - date ranges administrators define themselves are app settings in `metra`, turned into dates by a `report` view.
- **Views saved from Explore or by an AI agent** go in `report` with the `ud_` (user defined) prefix (M48, §4.9). Views IntuiMetra ships are locked; packaged views are `ud_` and editable (M49, §5.6a, §7.1a).

### 4.3 How data sources are written

- **M10 (decided): three equal ways** to make a dashboard's SQL data source: SQL typed by hand, the DevExpress visual query builder, or an AI agent (optional). All produce a SQL data source in the dashboard XML that selects from the reporting views. **Stored source SQL is no longer needed.**
- **Schema note:** `metra.data_source.sql_text` (D53) stored SQL separately. Whether `metra.data_source` and `metra.dashboard_data_source` stay is open (O-M1).
- **Data-source policy, enforced in the shared backend:**
  - only the `IntuiMetra` connection;
  - queries over the `report` views and `core` tables. Custom SQL is allowed (spike, 2026-12-19): it runs as the read-only dashboard login, which can't write or create anything, so the database enforces the limit, and DevExpress accepts SELECT statements only. Stored procedures are refused. Anyone with designer access can therefore read any `core` table, without the per-user site limits (accepted, M47);
  - no connection details inside a dashboard, and no JSON, OLAP, Excel, object or federation sources;
  - no local file paths;
  - only registered functions;
  - only item types with a web implementation.

### 4.4 Validation pipeline

Every saved dashboard is validated the same way, whoever or whatever made it:
1. **Load** the XML through the DevExpress dashboard object model: structural errors.
2. **Check the policy** in §4.3.
3. **Fill** each data source against the database: bad columns, joins and parameters.
4. **Export a headless preview** to PNG or PDF with the non-visual exporter, for a reviewer or AI agent to look at.

Dashboards that fail aren't published to the web. The same validator produces a migration report for existing FlexQuery 360 dashboards, which are rebuilt, not ported (M1).

### 4.5 AI agents

An AI agent is **optional**, one of the three ways in M10. It can write the SQL, apply it to the current design, and add dashboard items (grids, charts, pies, cards, gauges, pivots, maps) with their bindings and layout. **The plan for building and selling it is in §5.13 (M69).**

- **SQL:** the AI agent prefers **`SelectQuery` data sources over the views**, which a person can open and edit afterwards in the visual query builder. Custom SQL (SELECT over the views) is allowed where the query builder can't express it. It reads the views, their `COMMENT ON` text and `metra.metric` (D80) to choose tables and columns.
- **Items:** the AI agent writes a short **dashboard spec** (items, bindings, layout). Our own C# code applies it through the DevExpress dashboard object model and saves the XML. Editing XML directly is the fallback, through the same server route as the designer's Edit XML (§4.7).
- **The loop inside the designer:**
  1. Save the current design.
  2. The AI agent reads the dashboard from the server.
  3. It applies its changes.
  4. The validator checks the result and fills the data.
  5. A preview image comes back, so the AI agent can see and fix its own mistakes.
  6. The result is saved as a draft and the designer reloads it.
- **Tools it works through:** list views and columns with comments; known-good templates per item type; validate; preview.
- **Limits:** it is weaker at layout taste and complex calculated-field expressions, which is why the validator, the preview and a person's review stay in the loop.
- **Runs never depend on an AI agent.** AI agents help write views, maps and dashboards when they're built. Refreshes and automated runs execute those fixed definitions, so runs are repeatable, auditable and free of per-run AI cost.

### 4.6 Dashboard items summarise for you

DevExpress dashboard items **summarise the measures by the dimensions shown**. A grid with *site* as its only dimension column and *net sales* as a measure shows one row per site, with net sales summed over every underlying row; adding *category* splits each site by category. Charts, pivots, cards and the rest work the same way, and dashboard filters narrow the rows before the summary. (Shown in the spike: 317 day × site × category rows became a six-row grid by store.)

What this means for views, data sources and AI agents:
- **Return rows at the finest grain the dashboard needs, and let the items summarise.** Don't pre-aggregate in SQL to suit one item: the same data source then serves a grid by store, a chart by day and a card for the total.
- **Only additive amounts may be pre-summed.** Units, sales, cost and margin can be summed again. Averages, percentages and ratios can't: return their parts (e.g. margin and sales) and make the ratio a calculated field over the sums, or the result is an average of averages.
- **Counts of things need the right summary type,** e.g. *Count Distinct* of receipt numbers, not a sum.
- **Set each measure's number format.** A measure with no format follows the dashboard currency, so units show as money (seen in the spike).
- A view's `COMMENT ON` should say its grain and which columns are additive, so AI agents choose the summary correctly (§4.2).
- **Calculated columns, either way:** a column calculated in the SQL reaches DevExpress as an ordinary data field, so it needs no DevExpress calculated field. DevExpress's own calculated fields are the easier route when the SQL shouldn't change, and the only one for a ratio over summed parts (above), because it must be calculated after the item summarises.
- **Pivots are the Pivot item's job, not SQL's.** The Pivot item builds rows, columns and totals from the same fine-grained rows. PostgreSQL has no `PIVOT` keyword. Its options suit only places where the columns must be fixed, such as file outputs (§6.6) or a heavy view materialized in pivoted form:
  - conditional aggregation, `sum(net) FILTER (WHERE month = 1) AS jan`: standard and fast, but every column is written out;
  - `crosstab()` from the `tablefunc` extension (shipped with PostgreSQL, not installed in `intuiforge`): the output columns are still declared in the query;
  - `GROUPING SETS`, `ROLLUP`, `CUBE`: subtotal and total rows, not columns;
  - a column per value that isn't known in advance (one per store) needs SQL generated at run time by a function, or `jsonb_object_agg()`, which gives JSON instead of columns.

### 4.6a Document views for dashboards (M51, Jeff 2026-12-21; built)

One view per document type, ready for a dashboard unchanged: DevExpress totals it by anything shown. Jeff: "a view suitable to present unchanged to a dashboard and have devexpress do its thing".

- **Header totals once per document (a FlexQuery principle).** Each document has a HEADER row (`row_kind` HEADER, `line_no` 0) with the header totals, then a LINE row per line and, for sales, a TENDER row per tender (`line_no` empty, `tender_seq`). Header totals then sum correctly in the same dataset as the lines and can be compared with them: the header has amounts no line carries (fee, rounding, header discount, tender total, subtotal difference), so the lines' sum never rebuilds the header's total.
- **Every measure on one row kind only:** `doc_*` on HEADER rows, line amounts on LINE rows, `tender_*` on TENDER rows; empty elsewhere. Nothing is counted twice (joining an invoice's 3 lines to its 2 tenders would give 6 rows). Counts are measures: `documents`, `lines`, `tenders` (1 on their own rows); the row count mixes kinds.
- **Every row carries the document's identifiers:** document number, type, status, dates; the location's corporation, company, country, brand, region, sector, channel, location type, code and name (`core.v_site_context`); the document's people, customer or vendor and currency. LINE rows add the item's (SKU, UPC, description, style, size, category levels 1–3, vendor: `core.v_variant_context`).
- **Header row rather than line 1** (recommended and taken): a document with no lines keeps its totals, and an item filter (a category) drops the header row, rightly, since header totals belong to no item; on line 1 they would stay or go depending on what line 1 happened to be.
- **The views:** `report.sales_rows` (header, lines, tenders), `report.receipt_rows`, `report.transfer_rows` (out location's identifiers plus the in location's), `report.order_rows`, `report.adjustment_rows`, `report.stock_count_rows`, `report.price_change_rows`. They're IntuiMetra's (no `ud_`), so read-only in Central (M49) and copied with Save as to change. Signs are as the source stores them (a return's quantity as its system records it).
- **Built from** `Database/gen_document_rows.mjs`, which writes `document_rows.sql` (included by `spike_setup.sql`): each view's shared columns are written once and the row kinds always line up. Each part joins the header itself, so a date or location filter reaches every table (checked in the plan) and the data scope (M50) applies to each.
- **Tested on the sample data:** each view's totals equal its tables'; by store, header subtotal = lines' net, header total with tax = lines' gross = tenders; receipts' header quantity and subtotal = lines'; stock counts' net change = lines'; a store user sees only its rows; a category filter keeps only LINE rows.
- **Sample dashboard** *Sales headers, lines and tenders* (`UD_SALES_HEADERS_LINES_AND_TENDERS`, Sales / Header and lines; XML in `Source/IntuiMetra/Samples`), on `report.sales_rows` unchanged: Brand and Location checked filters; cards for documents, lines, net sales, total with tax, tendered; a grid by location with header subtotal, lines' net, **Lines vs header** and **Tenders vs header** (delta columns: 0 when they reconcile, red with the difference when not; tested by moving one Albany header by 10.00 and back); net sales by category (LINE rows) and tendered by type (TENDER rows), each item filtered on a hidden `row_kind`. Filtering a brand moves every item together.
- **Sample dashboard** *Purchase orders by store* (`UD_PURCHASE_ORDERS_BY_STORE`, Buying / Orders; XML in `Source/IntuiMetra/Samples`; data from `Documentation/Schema/intuiforge_v0_sample_orders.sql`, D83), on `report.order_rows` unchanged: Document, Order type and Vendor filters; cards for orders, allocated, received or sent, outstanding units and outstanding cost (ALLOCATION rows); a grid per order with header, line and allocated qty and **Lines vs header** and **Allocated vs lines** delta columns; outstanding by store and order type (ALLOCATION rows, hidden `row_kind` filter) and a chart of outstanding units by store, POs and TOs stacked. `report.order_rows` gained `order_type_name` so types read as names.
- **DevExpress lessons (PostgreSQL, 25.2):** a calculated field is turned into text in the SQL it generates (`… || ''`), whatever `FieldType` says, so its numbers can't be formatted and `Decimal` fails outright (`sum(text)`); compare two measures with a grid **delta column** (actual against target), worked out after totalling, or do the arithmetic in the view's SQL. A measure with only an `Expression` fails at binding. One data item can't feed two columns ("duplicates of measures"): give a delta column its own copies. The XML editor's check (and the API's) now binds every item's data too (2026-12-21), so these are refused before saving rather than failing in the viewer.

### 4.7 Edit XML (M35, spike)

A specialist tool, not for end users: the designer's top bar has an **XML** button that opens the Custom View's saved dashboard as text, checks it and saves it, for hand fixes and for XML an AI agent writes. The server applies the designer's checks (§4.3), loads the XML through the DevExpress object model and then binds every item's data the way the viewer does (DevExpress's own exporter, with the signed-in user's data scope), so a missing column, SQL PostgreSQL refuses, a data item used twice in one item or a measure with nothing to bind is reported by item before saving. Package import checks the XML but not the data: its views exist only inside the import's transaction. **A dashboard's own SQL** (custom SQL queries) follows IntuiMetra's rule rather than DevExpress's, which only accepts text whose first line starts with SELECT: one statement, and a query (SELECT, WITH, VALUES or TABLE) after any comments. The reporting connections are read-only besides the login having no write rights. If the XML has items but no layout, the server has DevExpress build a default layout, because the web viewer only shows items placed in a layout. Saving updates the view for its users and reloads the designer.

### 4.8 Default field captions from a translation table (M37, idea 2026-12-19)

**Jeff:** a translation table for columns, so a default translation is applied as the field caption in a dashboard. Today a field dropped onto an item is captioned with its column name (`net_sales`), and every designer retypes the same captions in every Custom View. **Recommended:**
- **A table, `metra.translation` (M73, replaces `metra.column_caption`),** with one row per translation:
  - `type`: blank for general translations, `column` for column captions (Jeff);
  - `source`: the words translated. For a caption, the column as a data source returns it (a view column, an alias or a calculated field);
  - `view_name`: captions only, optional. Blank means any view; a view's own default wins;
  - `text`: the translation or caption;
  - `is_default`: **a column can have several captions, and at most one is its default (Jeff).** The database enforces this, per column and view.
  - `language`: general translations only, a code such as `es` (M76, below). Captions in other languages are still open (O-M14).
- **Which caption a field gets,** first match wins:
  1. A caption typed in the designer. It is saved in the dashboard XML (the dimension's or measure's `Name`) and always wins.
  2. The view's column in the user's language.
  3. The column, any view, in the user's language.
  4. The same two in the default language.
  5. The column name (Jeff: an undefined caption is the field name).
- **Applied when the dashboard is loaded, not stored in it.** The server's dashboard storage fills in `Name` for every binding that has none, from the table, before DevExpress sees the XML. So:
  - changing a caption in the table changes it in every Custom View at once;
  - each user sees captions in their own language;
  - printing, the viewer's own exports, and scheduled PDFs, pictures and web pages load the same way, so they get the same captions. **Scheduled Excel and CSV files don't** (M72): another program may read them.
- **The designer could show the default captions too,** so the design looks like the result. When it saves, the server would remove any `Name` that still equals the default it filled in, so default captions don't become typed captions. **Not built:** the designer shows field names for now. *Edit element* treats any caption it finds as typed, so filled-in defaults would end up saved; it has to tell the two apart first.
- **Where the captions come from:**
  - IntuiForge ships default captions, with translations, for the standard reporting views. Like IntuiPay's translations, an update adds missing rows and never changes a site's own edits.
  - People add them as they work, from the caption menu (below).
  - Central's *Translations* screen (below).
  - A Custom View package (§5.6) can carry captions for the views and custom columns it brings.
- **Translations in SQL are written in, not resolved at run time (Jeff, 2026-12-19).** When SQL is written, by a person, the query builder or an AI agent, the caption table supplies the alias, and the SQL says it plainly: `SELECT location AS store`, where *Store* is the site's translation of *Location*. There is no marker and no rewriting of the dashboard XML before it runs: FQ360 resolved its SQL macros that way, and it is not repeated here. The SQL in a dashboard is exactly what runs.
  - The benefit: data source fields, calculated columns and exported or output file headers (§6.6) carry the site's own words with no extra step.
  - SQL-calculated columns are aliased the same way, since DevExpress sees them as ordinary data fields. DevExpress calculated fields (§4.6) get their captions from the table by name.
  - An alias is fixed once written, in the language it was written in. A site that needs one dashboard in several languages relies on the load-time captions above, which don't change the SQL.
  - The caption table is the source for those aliases. Central's SQL editor offers a column's caption as its alias, and AI agents use it the same way.
- **AI agents** read the captions as well as `COMMENT ON` (§4.2), so the items they make are captioned like a person's, and alias the columns in the SQL they write from it.
- **The user's language:** from the user's setting, else the site default, else English (M77, below).
- **FlexQuery V5's captions (Jeff, 2027-01-01)** are these translations: its global captions import into this table (§5.14).
- **Related:** D80 already has `metra.custom_field_label` for custom field captions. Whether that merges into this table is open (O-M14).
- **Languages (Jeff, 2026-12-23):** Spanish comes first for IntuiMetra's own wording. German and Japanese are the other two, as in FQ360, which used DevExpress's own translations only. DevExpress supplies all three for the dashboard's server side (`DevExpress.Dashboard.Core.es`, `.de`, `.ja`) and for DevExtreme; the browser side of the dashboard gets its messages from the server's package (found with M77). Spanish is built for the viewer (M77).
- **Date and number formats (built 2026-12-23):** dashboards follow the browser's language, as Explore and Automation did; before, they were always US. Exports made by the server use the server's own Windows format. Once a user has a language setting, both should take it from there.
- **Built (2026-12-22):** the table, IntuiMetra's default captions for `sales_daily` and `on_hand`, and saving a default from the field picker (§4.10). Other languages aren't built.
- **Captions applied (M72, built 2027-01-01):**
  - **Dashboards in the viewer:** a field without a caption gets the default as the dashboard loads. Nothing is saved in it. A value not simply added up says how: *Margin (average)*. The same date shown twice says by what: *Date (year)*, *Date (month year)*. A caption for one view wins when the element's query reads that view alone.
  - **Data Sets:** columns show the layout's caption, then the default, then their name, in the grid, pivot, details and the page's Excel export. Right-click a column header, *Caption…*, to change it in the layout (M73, below). Two columns can't be given the same caption. Changes are kept when the layout is saved.
  - **Files from a Data Set** (every format) use the layout's own captions and otherwise the column names, never the defaults. So a caption typed the same as the default is still kept in the layout: it is then the file's heading too. Two columns with one heading stop the task.
  - **Files from a dashboard:** PDF, pictures and web pages are captioned as on screen. Excel and CSV are not, and neither are the columns that tell new rows apart (M67).
  - **Tested** in a copy of the database: files the same with and without defaults; captions in CSV, JSON, XML and nested details; rename, save, reopen, run again and reset in the page, details and pivot included; the viewer, with the stored dashboard unchanged.
- **The caption menu and the Translations screen (M73, built 2027-01-01; Jeff's design):**
  - **The menu** lists every caption the field has, the default marked and the one in use ticked, with a box at the bottom for a new one. A new caption is kept for the field and used here at once. It becomes the default only if *Make it the default* is ticked. *Back to the default* (or to the field name, without one) drops the caption chosen here.
  - **A chosen caption's words are copied** into the layout or dashboard. Editing or deleting the entry later doesn't change what was saved, so a file's headings stay as they were. Choosing the default is a choice too: it is then the file's heading.
  - **Data Sets:** *Caption…* in the header menu of the grid and details, and on the pivot's fields and field list. Grid and pivot share one caption per column. A date's year, quarter and month in the pivot are named after its caption.
  - **Designer:** right-click a grid, pivot or chart. The menu starts on the heading clicked and has a list of the element's other fields. One undo step. In *Add/Edit element*, the arrow beside each caption, or a right-click on it, opens the same menu. It replaces the *Set as default caption* tick.
  - **A summary other than the usual one** is listed with its wording, *Margin (average)*. A caption typed new is used exactly as typed, and can't be made the default: it would head every total.
  - **The Translations screen** is a Central window, opened from the status bar. It shows one type at a time, never all together: *Column captions* or *General*. Rows are added, edited and deleted in place. Ticking *Default* takes it from the field's other caption.
  - **General translations** hold IntuiMetra's own wording in Spanish (M76, below). The web viewer shows them (M77).
  - **Database:** `Database/translations.sql`, run after `data_sets.sql` and before the newer server starts. It moves the captions over as defaults and removes the old table. An older server can't run after it.
- **Languages for general translations (M76, 2027-01-02; shown by the viewer since M77).** Jeff: extract the wording from the code and add the Spanish, as preparation. More languages will follow.
  - **Every text in IntuiMetra's own source** is found by `Tools\Wording\wording.mjs`: pages, scripts, Central, the tray app, the server's messages, and the captions and ready-made queries that come with the database. The Spanish is in `es.json` beside it, and the tool writes `Database/translations_es.sql` from it. Never edit that file by hand.
  - **The key is the English text,** as shown: spaces collapsed, `{0}` `{1}` for values put in, and tags such as `<strong>` kept, so a sentence stays whole. The lookup, when built, must make the same key. The text asked for is the language's default row.
  - **Another language** is another file, such as `de.json`; the table, server and screen need no change for German or Japanese (any other needs its name in `translations.js`). The tool lists what is missing in each language and refuses a translation whose values or tags don't match. Run it after any change to the wording.
  - **A site's own edits are kept:** running the SQL again adds the texts a site doesn't have in that language and brings in our corrections, but only to texts nobody has edited there. A text a site has deleted comes back.
  - **DevExpress's own words stay with DevExpress.** It has its own Spanish, German and Japanese for its menus, designer and messages, found by its own names, so none of it is copied here. Both use the same codes, so one language setting can switch both. Added for Spanish with M77: its `DevExpress.AspNetCore.Dashboard.es` package, which also gives the page the dashboard's messages for the browser (so no separate message file is needed), and `dx.messages.es.js` for DevExtreme. Our Spanish uses its terms for its commonest commands (*Exportar*, *Constructor de filtro*, *Selector de campos*).
  - **Still to do:** IntuiMetra Central, the designer and the tray app in Spanish, and a Spanish speaker's check of the wording.
  - **Whole sentences only (M78, 2027-01-02; built).** The 63 sentences the code put together from pieces ("file" + "s"), and about 20 more found while doing it, are now whole sentences, each with its own Spanish. The rules for new wording:
    - One sentence for one and another for several: *1 file copied to …*, *{0} files copied to …*. Never an added "s", nor *is*/*are* or *it*/*them* put in.
    - One sentence for each kind of thing: *Give the folder a name.*, *Give the FTP site a name.* Other languages change more than the noun.
    - Names, numbers and lists can be put in; words can't. Two full sentences can follow each other.
    - Code never cuts up or searches a sentence meant for people.
    - Japanese has no plural, so both texts get the same translation. A language with more plural forms than two (none planned) would need more.
    - The wording tool still has `rewrite-in-code.json`, now empty, for any found later.
  - **One English word, two meanings (M78):** the key has the meaning in brackets, such as *To [email]* (*Para*) beside *To* (*Hasta*, for dates). The code asks for it with `imTIn('email', 'To')` in the browser and `TIn("email", "To")` on the server; without a translation the plain English shows. Used so far for *To* (email), *New* (Data Set, package item), *Set* (button), *Viewer* (access level) and *done* (a task's step). *View* is a button in Central's Manage views (*Ver*) and a noun elsewhere (*Vista*): give the button its own key with Central's step. The other words on M76's list have one meaning wherever they're used today. Some texts in the list are two sentences joined by the code, so wrapping each in the lookup changes its key; the tool then lists what's missing.
  - **The translations are ours and unreviewed.** A Spanish speaker who knows retail should read them before a client does.
  - **Tested** in a copy of the database: loading twice, a correction arriving, a site's edit kept, all 1,836 texts read back the same, adding and editing by language on the screen, a default for each language, captions unaffected.
  - **Database:** `translations.sql` again (safe to repeat), then `translations_es.sql`, with the older server stopped: it can't save translations after this.
- **The language setting, and the viewer in Spanish (M77, 2027-01-02; built).** Jeff: start with the language setting and the viewer, since most people only see that.
  - **Whose language:** the user's own (`metra.app_user.language`), else the site's (`metra.app_setting`, key `language`), else English. The public session has the site's. Only English and languages with general translations can be chosen, so a new language appears by itself once its words are loaded. `es-MX` would use its own words, then those of `es`.
  - **Where it's set:** people choose theirs in the viewer, in the window where they sign out. Administrators set anyone's in Options → Users, and the site's in Options → Sign-in and language.
  - **Words only, never money.** The request's `CurrentUICulture` follows the language and `CurrentCulture` never does: that decides the currency, and a trial with Spanish there turned dollars into euros. Numbers and dates on screen are written as the browser's language writes them; if that isn't the chosen language, as the chosen language does in the browser's country (Spanish in a US browser: $1,234.50; in a New Zealand one: 1234,50 NZD). PDFs keep the server's number format.
  - **The lookup:** `Words.T("…")` in the server and its pages, `imT("…")` or `imT\`… ${x}\`` in the browser (`words.js`, which every page has). The English is the key and the fallback. Always escape the result in HTML: sites can edit translations.
  - **Shown, never used:** date range names and categories stay English underneath, since queries use them. "X Days Starting Y Days Ago" is translated whole, and its two boxes go where the language puts X and Y.
  - **Captions:** a default caption shows in the reader's language where the general translations have its words. Files made by tasks keep their headings.
  - **Not translated:** names a site gives, such as views, categories and captions typed in the designer.
  - **Central stays in English** until its own step, its viewer page included. So do the schedule, its files and the logs.
  - **DevExpress's Spanish** is its own, with some odd choices (*Cerca* for Close in DevExtreme). A Spanish speaker should review both.
  - **Database:** `languages.sql`, after `translations_es.sql` and before the newer server, which reads the new column at sign-in.

### 4.9 Explore: SQL analysis without a dashboard (M48, decided 2026-12-20, spike built)

**Jeff:** FQ360's Explore let SQL be built and tested in a DevExpress grid (the full product), worked with named or selected SQL, and saved layouts by name. It never took the next step of saving the SQL as a view. Explore is for quick, throwaway analysis, and for proving a view that an AI agent can use later.

- **What it is:** analysis that isn't a dashboard. A user writes SQL, runs it, gets help from an AI agent if they want, and saves it for later use. It's built from scratch, not from FQ360 code.
- **The screen:**
  - an SQL editor; **Run** runs the whole text, or only the selected part;
  - a full DevExpress grid underneath: grouping, filters, totals, a pivot and Excel export (§6.6);
  - an AI agent (optional, §4.5) can write or fix the SQL, read the views' comments and captions, and run its query to check the result.
- **Runs read-only:** Explore's queries run as `intuimetra_reader` (§7.1a), so Explore can't change data, whatever the SQL says. The same row limits and timeouts as dashboards apply.
- **Saved Explores are Custom Views:**
  - **Save** stores the SQL and the grid layout (columns, grouping, filters, pivot) as a Custom View of a new kind, *Explore*. It has the same folders, owners and packages as dashboards (§5.1, §5.6). FQ360's named SQL and named layouts become named Custom Views.
  - **Explore is IntuiMetra Central's only, not a viewer function (Jeff, 2026-12-20).** Explore views are opened in Explore (its Open…, or Manage views), never listed or shown in the viewer, in a browser or in Central's main window. What the viewer shows is dashboards, which may use the `ud_` views Explore saved.
  - **Open, copy, Save as** work as they do for dashboards; opening one and changing it doesn't change the saved one until it's saved.
- **Save as view:**
  - SQL that has proved right is saved as a `report` view, with a description that becomes its `COMMENT ON` (D80). From then on dashboards bind to it as a data source and AI agents find it in the catalog.
  - **Only one `CREATE VIEW` statement over `report` and `core`** is accepted, nothing else. The server runs it as `intuimetra_author` (§7.1a).
  - **Every user-created view is saved with the prefix `ud_` (user defined), added transparently** (Jeff, 2026-12-20): the user names it *sales_by_week* and it's saved as `report.ud_sales_by_week`. AI agents' views get the same prefix. The view dropdown on Explore's top row lists the `ud_` views, with the prefix left off ("sales_by_week"). Views IntuiMetra ships never appear there to be edited, and are locked anyway (§7.1a). Since M49 (§5.6a), packaged views are `ud_` and editable too, and Custom Views use the same prefix.
  - Shipped and packaged views can still be read: selected from in SQL, and found by an AI agent through the catalog and comments.
  - **Who:** users with designer access, in Central; and AI agents, which save views to help themselves later, through the same route.
  - **Each saved view records** who made it (user, or AI agent and on whose behalf) and when, in `metra`.
  - **Changing or dropping a view a Custom View uses** is checked first: PostgreSQL knows about views that depend on views, but not about dashboard XML, so IntuiMetra looks through the Custom Views and warns or refuses.
- **Spike (built 2026-12-20):**
  - **The page** (`/explore`, Central's status bar *Explore*; Manage views' *Design* on an Explore view opens it here): a tool bar (New, Open…, Save, Save as…, Delete; *My views*, Save view, Save as view…, Delete view; Close), the views and tables on the left (report views first, then core tables, with columns, types and comments; search; double-click puts a name in the SQL), the SQL in an Ace editor (PostgreSQL highlighting, names and columns offered as you type), and the results below a divider that can be dragged.
  - **Run** (Ctrl+Enter or F5) runs the selection, or all of it. Up to 1,000, 10,000 or 100,000 rows; the status says how many, how long, and when the limit stopped it. A PostgreSQL error is shown with its hint, and the place it points to is marked in the SQL.
  - **Results:** a DevExtreme grid (grouping panel, filter row, header filters, search, column chooser, sorting, row count and sums of number columns, group sums) or a pivot (fields chooser; starts with the first text column as rows and the numbers as values). Dates and numbers in the browser's own format. *Export to Excel* exports the grid or the pivot as shown (ExcelJS 4.4 and FileSaver 2.0, both MIT, new npm dependencies copied to `wwwroot/lib`; the installer build must restore them).
  - **Saved:** an Explore Custom View keeps the SQL and the layout (grid and pivot state, and which one shows) in `metra.custom_view` (`kind` = explore, `sql_text`, `layout_json`). Opening one runs it and puts the layout back; if the columns are the same, running again keeps the layout. A new one is the user's own until they choose otherwise. Unsaved changes are marked and confirmed before New, Open or Close.
  - **Kept out of dashboard paths:** the designer's Open list, Options' preview, XML editing and automation exports skip Explore views; the designer page sends one to Explore; the viewer lists dashboards only (`/view/{code}` of an Explore view is not found).
  - **The server** (`/api/explore`, signed-in administrators and designers only): the SQL is checked to be one statement (a semicolon outside quotes and comments is refused), wrapped as `SELECT * FROM (…) LIMIT n`, and run as `intuimetra_reader` in a read-only transaction with a 2-minute cancel. Save as view checks the SQL the same way, then runs `CREATE OR REPLACE VIEW report.ud_…` as `intuimetra_author`, with the description as its `COMMENT ON`; if the columns changed it drops and re-creates the view, unless a Custom View or another view uses it. `metra.ud_view` keeps the SQL as typed, the description, who made it and when. AI agents use the same routes, with `madeBy: "ai"`.
  - **Tested** in a browser and in Central: run, errors marked, grid, pivot, save, reopen with the layout, Save as view, the viewer, Central's Design → Explore, Excel export, close with changes discarded; refusals (a second statement, `metra`, a data-changing `WITH`, replacing a shipped view, dropping a view a Custom View uses, a taken name).
  - **Signing out ends everything (Jeff 2026-12-21: "once signed out, any active connections should be terminated"):** each sign-in is a `metra.app_session` row named in the auth cookie. Signing out (or signing in again in the same browser) closes the row, so that cookie and any copy of it stop working at once, and terminates the session's database connections, running queries included (they carry `IntuiMetra s:<session>` as their application name; `metra.end_session_connections`, owned by `intuimetra_signal`, ends only reader and author connections with that name). In Central the session's other windows (designers, Explore, Options, Packages, Automation) close. The signed-out page follows the site's sign-in setting as before. Jeff: a true public session is unaffected, since a site that uses logins requires sign-in, and where both are used a refresh gives the public session; logins are about controlling what users see. Cookies from before this change have no session and need one sign-in.
  - **Connections:** Npgsql pools per connection string, so each scope has its own pool; scoped pools are capped at 10 connections and idle ones close after a minute. Many store logins at once still use more PostgreSQL connections than one pool did: watch `max_connections` (100 by default) on a large chain.
  - **Not filtered (master data):** `core.site`, and `customer`, `employee` and `site_identifier` although they carry a location; like the hierarchy lists, everyone sees them.
  - **Not built:** an AI agent in the page (§4.5's tooling isn't built), Explore views in automation, owners and settings after the first save (Save as chooses them), and paging through more than 100,000 rows.

### 4.9a Data Sets: Explore's successor (M68, Jeff 2026-12-29; steps 1 and 2 built the same day, steps 3 and 4 on 2026-12-30, step 5 on 2027-01-01)

**Jeff:** Explore should use database views as its source, as dashboards do, with named layouts that can be loaded again. A saved view is then there for future dashboards. It should support master and detail, such as an invoice with its items and its tenders, which suits JSON and XML; the Custom View restores the whole setup. Detail views get their own prefix, `DET_` and not `UD_`, and don't repeat header fields that aren't needed. The query builder can link the parts into a more detailed, or simpler, flat view.

**In Explore** *Save* kept SQL and one layout where dashboards couldn't see it, and *Save as view* made a `ud_` view with no layout. A Data Set replaces both. **What is built is under "Step 1 as built" to "Step 5 as built", at the end of this section;** the rest is still to come. Elsewhere in this document, *Explore* and *Explore view* mean *Data Sets* and *Data Set*.

| Word | Means |
|---|---|
| **Database view** | One table of rows: `ud_` for a main view, `det_` for a detail |
| **Data Set** | A main view, any detail views, and the columns that link them. A single view is a Data Set with no details |
| **Layout** | Columns, order, captions, grouping and filters for every level, or a pivot; saved by name |
| **Custom View** | What is saved and opened: a Dashboard or a Data Set |

- **The name (recommended):** *Data Set* replaces *Explore* on the buttons and lists. *Data View* was considered and dropped, as it is too close to a database view (Jeff).
- **Links between levels:** invoice → items, and invoice → tenders, side by side. A detail can have details of its own, such as an order's lines and their store allocations.

**Views**
- **Saving a Data Set saves its SQL as views,** so there is one *Save*. SQL that is only being tried out is not a view until it is saved.
- **`det_` views hold only the link, the line number or sequence, and their own fields** (Jeff):
  - `ud_invoices`: `document_id`, invoice number, date, store, customer, totals;
  - `det_invoice_items`: `document_id`, `line_no`, item, quantity, price, discount, tax;
  - `det_invoice_tenders`: `document_id`, `seq`, tender type, amount.
- **Checked on saving (recommended):** a `det_` view must have its link columns, and columns that are also in the main view are pointed out.
- **Link on document id and line number, never on a line's own `id`,** which changes when the loader rewrites a document (M67).
- **`det_` follows the rules of `ud_`:** the site's own, editable, in packages (M49), made through `intuimetra_author`. The code that looks for `ud_` has to know both.
- **`det_` views stay out of the dashboard lists (recommended).** They have no date or store to filter or group by; dashboards use `ud_` views, flat ones included.
- **Store access is unaffected:** every line, tender and allocation table in `core` carries `site_id` and its own policy (M50), so a `det_` view needn't show the store.
- **Changing a view affects everything that uses it.** List the dashboards, Data Sets, layouts and tasks first, and warn when a column is removed or renamed. This extends today's check (§4.9).
- **Keeping the list tidy (recommended):** folders and a description as dashboards have, and *Show in dashboards*, on by default.

**Dates**
- **A database view can't take parameters,** so a Data Set records its main view's date column, and IntuiMetra applies the date range (M59) to it. Details follow the main rows found.
- **SQL that uses the date parameters in its own way,** such as comparing two periods, can't be a view. It stays as SQL in its Data Set and is marked as not available to dashboards.

**Layouts**
- **Any number per Data Set, one of them the default.** Such as *By store*, *By brand pivot*, *SAP feed*.
- **A layout that has lost a column still opens,** and says what is missing.
- **A task names its layout,** so an export doesn't change because somebody rearranged the grid. It fails with a message if the layout has gone.
- **A layout's filter works on rows already loaded** (100,000 on screen), so large views need the date range or their SQL to narrow them first.
- **A dashboard can't load one directly,** as its grid is a different DevExpress control. *Add element* could start from one, copying columns, order, captions and totals, and the pivot where possible; row grouping has no equivalent. Our settings in the dashboard's XML (M56) would record which layout an element came from. The views a dashboard uses are not recorded there, as its data sources already say so. **Recommended, later.**

**One Data Set, two results**

| Result | Good for |
|---|---|
| **Nested:** each invoice with its items and tenders inside | JSON, XML, looking into one invoice |
| **Flat:** one row per item, with chosen invoice columns beside it | Dashboards, pivots, Excel, CSV |

- **On screen:** a grid of main rows, each opening to its details. A pivot uses one level at a time.
- **JSON and XML:** nested, with a name for each level (`Invoice`, `Items`, `Item`) to match what the receiver expects.
- **Excel and CSV of a nested set:** a sheet, or a file, for each level, with the column that links it to the main row on every row. *Built 2027-01-02, under M75 below.*
- **All levels are read in one database snapshot,** so a load that is running can't give an invoice without its new lines.
- **New rows (M67):** the main row decides, and the document goes whole. *New or changed* uses the main row's `loaded_local`, which moves when a line changes. Feeds that needed SQL returning one finished document can then use it too.

**Flat views**
- **Made from the Data Set:** it knows the links, so the user picks one detail, or none, and ticks the columns; IntuiMetra writes the join and saves it as a `ud_` view.
- **One detail list at a time.** Invoice with items and tenders joined together multiplies the rows: three items and two tenders become six.
- **Invoice totals repeat on every item row,** and adding them up counts them more than once. **Recommended:** offer to put them on the first row only.
- **The DevExpress query builder** is for more unusual links. The dashboard designer has it already. It opens from a Data Set and puts its SQL in the SQL box. It is for advanced users, so *Add element* stays simple (M54). It doesn't stop anyone joining two detail lists.
- **Not data federation:** a federated join is flat too, and is done in the server's memory, while all our parts are in one database. It could be a later option for combining our data with something outside it, such as a budget spreadsheet.

**Ready-made (recommended):** IntuiMetra supplies an Invoices Data Set, with separate invoice, items and tenders views, to start from. `report.sales_rows` and the other mixed document views (M51) stay as they are, for dashboards. *Built 2026-12-30, as a package; see the end of this section.*

**Existing Explore views:** the development site has none. Any elsewhere open as Data Sets with their layout called *Default*, and their SQL becomes a view the next time they are saved.

**Order to build:**
1. Views and named layouts, dates, the new name, tasks that name a layout. *Built 2026-12-29.*
2. Details on screen. *Built 2026-12-29.*
3. Nested JSON and XML, with new rows. *Built 2026-12-30.*
4. Flat views. *Built 2026-12-30.*
5. The query builder. *Built 2027-01-01.*

**Step 1 as built (2026-12-29)**
- **Saving:** new or changed SQL is saved as a `ud_` view, named after the Data Set unless someone types another name. The SQL is kept once, with the view.
  - SQL that is only `SELECT * FROM report.x` uses that view as it is, IntuiMetra's own included. Changing it later makes a view of the site's own.
  - SQL that uses the date parameters stays in the Data Set, and dashboards can't use it. A Data Set that already has a view can't be changed to such SQL; *Save as* keeps it in a new one.
- **Changing a view that is used elsewhere** names the dashboards and Data Sets, and the columns they would lose, then asks. It was refused before when the columns changed. Another database view that depends on it stopped a change of columns until step 4.
- **Layouts:** choose, save as new, rename, open with this one, delete. Layouts can be saved while the view itself is read-only. Two designers saving different layouts don't undo each other.
- **When the view and a layout differ:** what is gone is taken out of the layout on screen, with a note, and a new column is hidden until it is ticked. While the SQL is being changed, new columns show straight away. **A task doesn't guess:** a column its layout doesn't know is left out of the file, and one its layout uses that has gone stops the task with a message.
- **Dates:** the date column belongs to the Data Set and the range to each layout. A time on the last day counts. *Undefined Date Range* applies no condition, so rows without a date stay. A layout saved before the date column was chosen keeps every row. Running only part of the SQL applies no dates and leaves the layout alone.
- **Tasks** choose a layout, the first one unless changed. Copied to another Data Set, a task looks for a layout of the same name. Changing a task's layout doesn't make it forget the rows it has sent.
- **The list of views** replaces *My views*: right-click to use one in a new Data Set, copy one of IntuiMetra's, set read-only, show in or hide from dashboards, or delete.
- **Deleting a Data Set** offers to delete its view as well when nothing else uses it.
- **Packages** carry the view, date column, layouts and *Show in dashboards*. Such a package is format 2, which an older IntuiMetra refuses with a message to update. A package without any of it is still format 1. A view's SQL travels as PostgreSQL writes it out, without the comments and line breaks it was typed with.
- **Kept as they were:** the saved kind `explore`, `/explore` and `/api/explore`. Only the wording changed.
- **Database:** `Database/data_sets.sql`, run before the newer server starts. `metra.custom_view` gets `main_view` and `date_column`, layouts stay together in `layout_json`, and `metra.ud_view` gets `show_in_dashboards`.

**Step 2 as built (2026-12-29)**
- **A tab for each query:** *Main*, then a tab for each detail, with its own SQL, name, what it is inside and the columns that link it. *Add detail* makes one, as does right-clicking a view. Up to 20 details, inside one another to any depth.
- **Links:** `document_id` is offered by itself when both sides have it, and `line_no` too for a detail inside a detail. More than one pair of columns can be used. A column that holds a time can't be a link.
- **On screen** each row opens to its details, one under another, read from the database when the row is opened (up to 1,000 rows each). Running a detail's tab shows its rows by themselves. A detail that fails is left out with a note, and the rest still opens.
- **Dates** apply to the main rows. A detail can't use the date parameters.
- **Layouts** keep each detail's columns, order, widths, sorting and header filters. A change in one open row goes to the others. The link columns start hidden.
- **Saving** checks every part first, then saves all the views together or none. One question covers everything else that uses them. Columns a detail repeats from the rows above it are pointed out.
- **`det_` views** are named after the Data Set and the detail, such as `det_invoices_items`. They are listed with the views but not offered to dashboards. *Save as* shares a detail whose SQL is unchanged and makes a new view for one that was changed.
- **Taking a detail out** leaves its view in the list. Deleting the Data Set offers to delete all of its views that nothing else uses.
- **Main rows only:** the pivot, which says so. Tasks were too, until step 3, and the Excel export until 2027-01-02 (M75).
- **Packages** with details are format 3.
- **Database:** `metra.custom_view.details_json`, added to `Database/data_sets.sql`, which is safe to run again.

**Step 3 as built (2026-12-30)**
- **On the task's file, not the Data Set:** each XML or JSON file has a tick for each detail, and the names it uses for the whole, each row, each list and each of a list's rows (`Invoices`, `Invoice`, `Items`, `Item`). Two receivers can then have one Data Set under different names. JSON has no name for a row.
- **A feed changes only when someone changes it:** tasks made before this send the main rows as they did, a detail added to the Data Set later stays out until it is ticked, and renaming a detail leaves the file's names alone. A new XML or JSON file starts with every detail ticked.
- **The layout** gives each detail its columns, order, sorting and filter. The link columns stay out unless they are shown. Without a sort of its own, a detail keeps its SQL's `ORDER BY`, or goes by `line_no` or `seq`.
- **A row with nothing in a detail** has an empty list, not a missing one. The grid's grouping still makes nodes around the rows when *Nest* is ticked.
- **One snapshot:** the main rows and every detail are read in one `REPEATABLE READ` transaction. Each detail is read once for all the rows above it, up to a million rows, past which the task fails.
- **New rows:** the main row decides, only the rows that go have their details read, and each goes whole. *New or changed* also sees a changed line or tender, because the loader keeps one hash for the whole document. `document_id` on its own is treated as an id, so a document that leaves the dates and comes back isn't sent again.
- **What stops a task, with a message:** a detail or a column it uses that has gone, a list named the same as a column beside it, and a name XML can't have. Saving a Data Set without a detail that a task sends asks first.
- **Preview** on the task form shows the first three rows as the file would have them, and sends nothing. Of a large view it reads only the first 1,000 rows, and says so.
- **Web pages** hold the main rows only, and the form says so. Excel and CSV did too, until 2027-01-02 (M75 below).
- **Database:** nothing new. The names are in the Custom View's settings, so they go with it in packages.

**Step 4 as built (2026-12-30)**
- ***Flat view…*** on a saved Data Set: choose one detail, or none, and tick the columns. A detail inside another brings the levels above it. *Preview* shows the first 20 rows and the SQL. It is made from the saved views, so changed SQL has to be saved first. SQL that uses the date parameters has no view to make one from.
- **Every column is ticked to start with,** except the ones that link a detail. A name used twice gets the detail's in front, such as `items_total`, and any name can be changed. The form warns when the date column is left out.
- **A main row without any of the detail stays,** as one row, so totals agree with the main rows.
- **First row only:** a tick on each number from above the detail, on by itself for amounts but not for rates and prices. The other rows are empty, not zero. It is right by store, date or customer, and wrong once rows are filtered or grouped by a column of the detail; the form and the view's description say so.
- **Speed:** the numbering is inside each document's rows, with the chosen main columns named there too, so PostgreSQL applies a date or store condition first. Measured on 250,000 documents with a million lines, one month: 57 ms, against 266 ms when all the lines were numbered first. Nothing is numbered when no such total is used.
- **Main rows that share a link** (two rows with the same `document_id`) are refused, as each item would be counted twice. This is checked when the view is saved, not later.
- **What is saved is an ordinary `ud_` view** that reads the Data Set's own views, so changed rows and conditions come through. The form can open it again while its SQL is still as the form wrote it. One changed by hand, or installed from a package, is changed through its SQL. Changing the Data Set's links later doesn't change flat views already made.
- **Changing a view that others read:** when its columns change, the site's own views that read it are made again as they were, in the same step. If one needs a column that has gone, or is read-only, nothing is saved and the message names it. The question before saving also covers dashboards that use the view through another.
- **Deleting a Data Set** keeps the views that a flat view reads, and says so.
- **Packages:** a flat view, or a dashboard that uses one, brings the views it reads. Exporting the Data Set doesn't bring its flat views unless they are ticked. An update that changes a view's columns is refused while a flat view of the site's own reads it, and the message names it.
- **Database:** nothing new.

**Step 5 as built (2027-01-01)**
- ***Query builder…*** above the grid opens DevExpress's own window, the one in the dashboard designer, for the open tab: the main rows or a detail. *OK* puts the SQL in the SQL box and runs it; Ctrl+Z brings the old SQL back. *Cancel* changes nothing.
- **What it lists:** the same views and tables as the list on the left, reporting views first. It reads with the reporting login and the user's own stores, as the page does.
- **Joining:** tables in `core` are joined by themselves, from their keys. Views have no keys, so a line is drawn from a column of one to the matching column of the other. *OK* stays off until every table is joined.
- **It can't read SQL.** A tab with all of one view starts with that view. A query it made opens again as it was built, while the page is open and the SQL is unchanged. Otherwise it starts empty, and its title says that *OK* replaces the SQL in that tab. Keeping the diagram with the Data Set, so that it opens later too, is possible but not built.
- **Its SQL is tidied:** no needless quotes, a line to each column, and all of one view becomes `SELECT * FROM report.x`. The rows were compared before and after on joins, totals, filters, sorting and odd names.
- **Refused, with the reason, and the window stays open:** two columns with one name; an expression without a name; and conditions such as *Is this month*, because DevExpress writes them as that day's date and a saved view would keep it for good. The Data Set's own dates are used instead. `Today()` and `Now()` are fine.
- **At every DevExpress update:** the window is an internal DevExpress class (`QueryBuilderPopup`), so open it, join two views and press *OK*.
- **Database and packages:** nothing new.

**The SQL is hidden until it is wanted (Jeff, built 2026-12-30)**
- A saved Data Set, or a view chosen from the list, opens with its SQL hidden and its rows in the whole window. ***Show SQL*** brings it back. A new, empty one shows it, as there is nothing to run yet.
- It also shows by itself when it is needed: a tab is chosen, a detail is added, a name is double-clicked on the left, a view is copied to be changed, or the SQL has a mistake.
- Hiding it drops any selected text, because *Run* runs only the selection. F5, Ctrl+Enter and Ctrl+S work with it hidden.
- It is not remembered: each Data Set opens with it hidden.

**The Invoices Data Set (built 2026-12-30)**
- **It is an IntuiForge package,** `Source/IntuiMetra/Packages/Invoices 1.0.0.impkg`, and not part of the product, because IntuiMetra never ships a `ud_` name (M49). A site can change everything in it, and an update asks before replacing what the site has changed.
- **What it holds:** `ud_invoices`, `det_invoices_items`, `det_invoices_tenders`, the flat view `ud_invoices_by_item`, and the Data Set *Invoices* in Sales / Invoices, with the layouts *Invoices* and *By store*. Both open with this month's dates.
- **The same rows as `report.sales_rows`:** sales and returns, reversed ones included with their status, and a package's items but not its heading. The item and store columns keep its names.
- **Read from `core`, not from `report.sales_rows`,** for speed: on 250,000 invoices, one month of a cut-down flat view took 15 ms, against 770 ms. The finished one takes about 80 ms through the server, and about 6 s for all ten years.
- **`total` is the total with tax.** `core.sales_document.total` is empty for Retail Pro 9. `discount`, `fee` and `shipping` include tax too.
- **Cost and margin are hidden in both layouts,** so a JSON or XML file made from them doesn't send them until someone shows the columns.
- **In the flat view** the invoice's amounts are called `invoice_total` and so on, and are on its first row only.
- **Installing:** Central → Packages → Install, or the Import folder (§5.6). The IntuiMetra installer should put it there on a new site, after `data_sets.sql` has run.
- **A site that already has its own `ud_invoices`** and keeps it can't install the package: the flat view needs the package's columns, and nothing is installed.
- **To change it:** edit the files in `Source/IntuiMetra/Packages/Invoices`, raise the version in `manifest.json`, and run `Tools/make-package.ps1 Invoices`. The flat view's SQL has to stay as the form writes it, or the form can't open it. An export from Central rewrites the SQL, so the package isn't made that way.

**Totals (M71, Jeff 2027-01-01; built the same day)**

**Jeff:** allow a calculated total or a default, as an option in the totals' menu. If someone sums a unit price, that's their choice. Groups follow the same rule.
- **Right-click a total,** in the bottom row or on a group: *Sum, Average, Minimum, Maximum, Count, Calculated…, No total*. Numbers are summed until someone changes it. Dates offer minimum, maximum and count; text offers count. DevExtreme's grid has no menu of its own for totals, so this one is ours (`totals.js`).
- **One choice per column,** used for every group and for the whole grid.
- **Calculated** is a formula over the *totals* of other columns, such as `[margin] / [net_sales] * 100`, with + - * / and brackets, and an optional % sign. Columns can be hidden. Dividing by zero, or a total with no values, shows nothing. The formula is read by our own parser and never run as script.
- **Saved with the layout.** If a column the formula needs is later gone from the rows, that total goes blank and the page says so. It doesn't go back to a sum, which would be wrong.
- **Excel from the page includes the totals.** Scheduled files hold rows only, as before. V5 could add grand totals to an export, so the import may need that (§5.14).
- **Tested** on 544 sample sale lines against PostgreSQL: margin 56.51% in all (a plain average gives 57.69%), and the same for each brand; filters, the round trip through a saved layout, a lost column, and 19 formulas, good and bad. Not tested: inside Central's own window. Pivots and details keep the totals they had.

**Export types (M75, Jeff 2027-01-01; built).** *Export* on the page makes Excel, CSV, XML or JSON, and the Data Set has a default type.
- **Excel** is made by the page, as before: the grid or pivot as shown, with captions and totals, then a sheet for each detail.
- **CSV, XML and JSON** are made on the server by the code that makes a task's files, so the page shows what another program will be sent: every main row, not just the number shown, without totals, headed by the field names unless the layout has captions of its own. In XML and JSON each row holds its details, as the page ran them, saved or not, under the names a new task starts with (Jeff, 2027-01-02). Other names, leaving a detail out, and nesting by the grouping are chosen in a task. CSV with details is a zip, holding a file for each.
- **A column that holds JSON** (`json` or `jsonb`, such as from `json_agg`) is a node in a JSON file, under the column's name, beside the other columns; one that holds `xml` is the same in an XML file (Jeff, 2027-01-02). In any other type of file it is text, and a JSON column in XML is too. This is for tasks as well. A PostgreSQL array (`text[]`) is a list in text; `to_json()` makes it a node.
- **Details in Excel and CSV (Jeff, 2027-01-02; built):** a sheet for each detail after the main rows (*Invoices*, *Items*, *Tenders*), or a file (`Invoices.csv`, `Invoices - Items.csv`, `Invoices - Tenders.csv`).
  - **The columns that link them are on both sides,** even when the layout hides them: first in the detail, last in the main rows. A linking number of more than 15 digits is text in Excel, which would round it.
  - **Order:** the details follow the order of the main rows, then their own. Rows that two main rows share are there once, so totals aren't doubled.
  - **Which details:** those on the Data Set's tabs. A flat query is never split; *Flat view…* gives one row per item.
  - **On the page** they are included unless *Main rows only* is ticked in the ▾ menu, which covers all four types until another Data Set is opened. Excel's are the details of the rows on the grid, as filtered and searched, read when it is exported, up to 250,000 rows each. The pivot has none.
  - **In a task** each Excel or CSV file has a tick for each detail, with the sheet's name or the end of the file's name. A new file starts with all of them. Tasks made before this send the main rows as they did until someone ticks them. A task sends CSV as separate files, not a zip, and for new rows only the details of the rows that go.
  - **Database:** nothing new.
- **Default type:** what the button makes, and what a new automation task's file starts as. Saved with the Data Set at once, for all its layouts, and kept by *Save as* and packages. Tasks already made don't change.
- **Kept in** `layout_json` as `exportType`, only when it isn't Excel. No database change.

### 4.10 The field picker: results from a canned query (M54, Jeff 2026-12-22; first slice built the same day)

**Built so far, as *Build your own…* (Jeff: BYO) on the designer's top bar:** Daily sales, Stock on hand and Negative stock, plus any `ud_` view; two lists with captions, summaries, visible, reordering and drill-down; result a grid. Pivots and charts followed the same day (§5.1b). **Not built:** the document views, Explore, dates and translations. The tables and their contents are in `Database/field_picker.sql`, which can be run by itself on an existing database.

**Jeff:** an unskilled user picks a ready-made ("canned") query, picks fields, and gets results fast. It is deliberately **not a visual query builder**: no tables, joins or SQL, and it shouldn't grow into one. After the first result, the designer has full control.

**Purpose (Jeff):** focused SQL that runs fast over a view, because it typically asks for only a handful of fields.
- **PostgreSQL does skip what isn't picked.** Measured 2026-12-22 on `report.sales_rows`, sales lines only, with 218,000 test lines:

| | All fields | 5 fields |
|---|---|---|
| Tables read | 30 | 9 |
| Query time in PostgreSQL | 846 ms | 347 ms |
| Estimated row width | 2,860 bytes | 132 bytes |

- **In a dashboard, DevExpress totals in PostgreSQL** (its *server mode*, the default for SQL data sources). Tested 2026-12-22 with 25.2.5 through the exporter, recording the SQL PostgreSQL received. For a grid of net sales by store on a 7-field query it sent only `select site_name, sum(net_sales) … group by site_name`.
  - Each widget gets its own small query with only the fields it uses, so hidden fields cost nothing until something uses them.
  - Works for query builder queries and custom SQL (wrapped as a subquery), and for sum, average, count distinct and dates by month.
  - **Median isn't supported** on PostgreSQL in this mode, so the picker doesn't offer it. Stored procedures aren't either (we refuse them anyway), nor some calculated fields.
  - *Client mode* (`DataProcessingMode="Client"`) loads every row of every field into the server. Don't use it for the document views.
  - **The web viewer does the same** (checked 2026-12-22 in PostgreSQL's log), and a user limited to one store gets only that store's rows.
  - Still to check: what it caches between viewers in server mode (§5.3a assumes one shared cache per data source, which is how client mode works).
- **In Explore the picker's own SQL is what runs,** so it lists only the fields it needs, never `SELECT *`.
- **A canned query fixes its `row_kind`:** without it, the same 5 fields read 16 tables instead of 9.
- **Views for the picker** keep look-ups as LEFT JOINs on a unique key, so PostgreSQL can drop them. A view that groups first (`sales_daily`) does all its work whatever is picked: 28 tables with 2 fields or 10. It is still a good source, because it returns few rows.
- **A few wide views, narrowed by the user (Jeff, 2026-12-22),** replace a library of source SQL (M10): a view offers store, customer, employee, department and so on, and the user may pick only store. If something is missing, we add a view at any time, by package (§5.6). Net sales by store alone reads 4 tables of `report.sales_rows`; with department, employee and customer as well, 11; every field, 27 (sample database).

**Decided:**
- **The canned queries are our views,** classified by the need they fill, with plain English names, e.g. *Sales, line by line*, *Stock on hand now*. **They have a category and subcategory (Jeff), as Custom Views do:** negative stock is under *Alerts › Inventory*. It is the stock on hand view with one fixed condition, on hand below zero.
- **Two lists.** Left: the view's fields, grouped, without checkboxes. Right: the chosen fields, which can be reordered. Each has a **visible** checkbox and a **summary** dropdown. A dimension can only be counted; a measure has the full range of summary types.
- **A table carries the field information:** dimension or measure, plus what helps the user choose.
- **Captions can be typed and kept (Jeff):** each chosen field has a caption, which can be changed, and can be kept for the field, as its default or as another choice (the caption menu, §4.8).
- **In the designer,** every chosen field goes into the SQL data source. The visible ones appear in a new widget, in the chosen order with the chosen summaries. It is added to the open dashboard, so the user sees the result at once. The data source is then there for other widgets.
- **In Explore** the same picker writes SQL that does the summarising itself, because nothing after it does.

**Possible (Jeff):** the user also chooses the widget: **grid, pivot or chart**.

**Recommended:**
- **One view per pick.** Joining views is where totals get counted twice. If a need takes two, we supply a view for it.
- **The two outputs differ:**

| | Designer | Explore |
|---|---|---|
| Written as | A query on the one view (`SelectQuery`, §4.5), not custom SQL | SELECT with GROUP BY, as text in the editor |
| Fields in it | All chosen fields | Visible fields only: a hidden dimension in the GROUP BY would split the rows |
| Summarised by | The widget (§4.6) | The SQL |
| A hidden field is for | Filters and other widgets | The WHERE clause only |

- **Widgets follow the chosen order,** so nothing more is asked:
  - Grid: the visible fields as columns.
  - Pivot: the first dimension as rows, the second as columns, the measures as values.
  - Chart: the first dimension along the axis, the second as the series, the measures as values. A line if the first is a date, otherwise bars.
  - Pivot and chart are offered only once a dimension and a measure are visible.
- **Drill-down (Jeff: a store summary, drilled down to that store's employees)** is a standard dashboard feature, so the picker only has to turn it on: one *Drill down* checkbox, offered when two or more dimensions are visible. The dimensions become the levels, in the chosen order, and the user sees one level at a time.
  - Tested 2026-12-22: the first level asks PostgreSQL for sales by store only; opening a store asks for that store's employees only. So a level costs nothing until it is opened.
  - Explore has no drill-down; its grid can group rows instead.
- **How captions behave:**
  - The caption box starts with the field's default caption. **With no default set, it falls back to the field name (Jeff),** e.g. `net_sales`. The left list shows the same names.
  - **The default only fills in the caption when a field is picked (Jeff, 2026-12-22).** The widget's caption, filled in or typed, is then saved in the dashboard. Changing a default later doesn't change existing dashboards.
  - **The caption menu** (M73, §4.8) offers the field's captions and adds new ones, for the column in every view. A caption for one view only is set on the *Translations* screen.
  - A site's own default is never replaced by an update (§4.8).
  - **A summary that isn't the field's default** gets its own wording, e.g. *Net sales (average)*, and can't be set as the default; otherwise it would head every total.
  - In Explore the caption is written into the SQL as the column's alias (§4.8).
- **Prevent mistakes rather than explain them:** the summary is already filled in, and only summaries that make sense for the field are listed. On hand isn't added up across dates, and margin % is total margin over total sales.
- **Count and *Number of different*:** counting SKU on sales lines gives lines, not items.
- **Dates** also offer day, week, month, quarter and year.
- **Header and line amounts (§4.6a):** an item field such as Category leaves header totals on a blank row. A canned query shows one or the other, e.g. *Sales by document* and *Sales, line by line*, both over `report.sales_rows` with a fixed `row_kind`.
- **The tables** (built): `metra.canned_query` (name, category/subcategory, view, an optional fixed condition) and `metra.view_field` (view, field, group, dimension or measure, format, usual summary, order). Names come from `metra.translation` and descriptions from `COMMENT ON`, so each is kept in one place. A user's own `ud_` view gets a first guess from the column types. Most of the work is writing the captions and descriptions: only `on_hand` and `sales_daily` have column descriptions so far.
- **Applying to the dashboard (built):** the page adds the data source and grid through DevExpress's own client model, as one undo step. Nothing reloads, and the rest of the layout keeps its order and proportions. The usual save checks apply when the view is saved.
- **Picking again** from the same canned query uses the data source already there if it has the fields; otherwise it adds another. Adding fields to the existing one is possible later.
- **Numbers are plain, not money** (14,119.16), because stores can trade in different currencies and DevExpress would show every number in the page's.

**Dates (parked 2026-12-22, built 2026-12-26 as M59, §5.12).** The form has a *Dates* choice: follow the dashboard's dates by one of the query's date fields, or every date.

**Since 2026-12-23** *Build your own…* is *Add element* and *Edit element* on the ribbon (§5.1b). **Pivot and chart built 2026-12-23. Next:** the document views, and Explore.

### 4.11 The range of views we supply (Jeff, 2026-12-22; the list is a draft)

**Jeff:** our job is to provide a range of views with reasonable application, that an unskilled user can relate to, so they're satisfied they have a tool that gets results. This **commoditises analytics**, and it focuses on **actionables**: SQL and dashboards that can alert when they contain information. Users can still add narrow views of their own.

**Recommended: two kinds, both offered in the field picker (§4.10):**
- **Subjects** answer "what happened?" They are the wide views, narrowed by the user.
- **Actionables** answer "what needs doing?" **Every row is something to act on, and no rows means all is well.** So the alert needs no rule of its own: it is sent when the view has rows (§5.10). Each row says what, where, how much and since when.

| Subjects | From |
|---|---|
| Sales, line by line; sales by document; payments by type | `sales_rows` |
| Daily sales | `sales_daily` |
| Stock on hand now | `on_hand` |
| Goods received; orders and what is outstanding; transfers between stores | `receipt_rows`, `order_rows`, `transfer_rows` |
| Till events (cash drops, paid in and out, drawer opens) | `till_event_rows` |

| Actionables | Setting | Needs |
|---|---|---|
| Negative stock | None | Data held |
| Orders overdue from suppliers | Days late | Data held |
| Transfers sent but not received | Days | Data held |
| Sold below cost, or discounted heavily | Percent | Data held |
| Stock that isn't selling | Days without a sale | Data held |
| Below minimum with none on order | None | Min/max from the agent |
| Sales different from last year (Jeff: e.g. 10%) | Percent, up and down | Data held, once a year of history is loaded |
| Margin % down, or discount % up, on what is usual | Points of difference | Data held |
| Stock turn slowing | Percent | Daily stock snapshots, not built |
| Sales below or above target | Bounds (§5.10) | Sales targets, not built |

**Alerts come in kinds (Jeff, 2026-12-22).** The same subject can be a routine report and an alert:

| | Regular summary | Immediate alert |
|---|---|---|
| Sent | On a schedule, e.g. weekly, whatever it holds | As soon as a limit is passed |
| Stock that isn't selling | The week's list | Its value goes over a set amount |
| Staff | A weekly summary | Signs of suspicious activity |

**Recommended:**
- **Both use the same canned query.** The kind belongs to the automation job: *send every time* or *send only with something new* (§5.10).
- **A limit on a total** (e.g. the value of dead stock) is a second sort of condition, beside *has rows*. Passing it counts as new once, until the total has come back under.
- **"Immediate" is as soon as the data arrives:** the check runs after each load, so it is only as quick as the agent's schedule.
- **Suspicious activity** starts with plain signs in the data held: refunds, voids, no-sale drawer opens, heavy discounts and reprints, against that person's or store's usual. The wording is *worth a look*, never an accusation, and it goes to named people only, never to a store-wide list.

**Comparison alerts (Jeff: "sales are 10% different from last year").** One row per store (or department) outside its limits, with the measure, this period, the comparison and the difference. **Recommended:**
- **Compared with** the same period last year, the recent usual (e.g. the last 8 weeks), or a target. Good news as well as bad, as for targets (§5.10).
- **Like with like:** week to date or month to date rather than one day, matched by weekday and the retail calendar (§4.2), and only stores that traded in both periods. Otherwise a public holiday or a new store sets it off.
- **A minimum size,** so 3 sales against 2 isn't reported as 50% up.
- **What counts as a new row (§5.10):** the store, the measure and the direction, not the date. A store that stays 12% down is reported once, and again only after it has recovered or swung the other way. With the date in the key, every day would be new.

- **What earns a place (Jeff):** it notifies someone of a thing that needs attention **and that they would not otherwise be aware of.** They look at yesterday's sales total anyway, but not so closely at the margin, stock turn or discounts behind it, so those earn a place.
- **One view, two uses (Jeff):** someone runs it daily or weekly as they always have, or automation runs it and, if there are any records, takes the next step and sends the data to a mail list (§5.10).
- **Named as the retailer would say it,** not after the document or table.
- **The settings are few and shared** (days, percentages), with a default, so an actionable works as installed.
- **Actionables respect a user's data scope (M50),** so one view serves every store manager with only their own stores.

## 5. Custom Views

### 5.1 The Custom View is the unit (M11, decided)

A **Custom View** is a row in its own table. It **stores everything needed to run it automatically**. Custom Views keep navigation and ownership manageable:
- **Owners filter Custom Views in and out of use for particular users (M11, revised 2026-12-19).** An owner is a **user**, a **user group** or a **location**, and a view may have **several owners**: a user sees it if they are an owner, belong to an owner group or work at an owner location. "Administrators only" is an owner group.
- **Published means no owner:** visible to all users, with no restrictions. There is no separate publish step: saving in the designer updates the view for whoever it is for.
- **The designer's file commands** (top bar): Save, Save As (the current design, unsaved changes included, as a new view), Open, Delete, and **Settings** for name, category, subcategory and owners. The code, and so the view's link, never changes.
- **Back to the viewer (Jeff, 2026-12-20: "no way to exit designer back to the viewer"):** **← Viewer** is first on the designer's bar, so a narrow window never hides it. It offers to save unsaved changes, then goes back to the view last designed (after Save As, the new one). In Central it closes the designer window and the main window shows that view; in a browser it opens `/view/{code}`. **Save** and **Save as…** now carry their names as well as icons, because Jeff didn't find Save As among the unlabelled icons. Tested in a browser: back with no changes; with a change, DevExpress's *Confirm saving* came first. Tested in Central too: the designer window closed and the main window showed the view. Closing the window from inside WebView2's message event had ended Central altogether, so the close now waits until the event returns.
- **Owner names are unique across users, groups and locations (O-M13, decided 2026-12-19),** so a name alone identifies an owner, with no prefixes. `metra.owner` holds one row per user, group and location (type, name, and the source row's id); `metra.custom_view_owner` links views to owner ids, so renaming an owner doesn't break its views. New users, groups and sites are registered automatically under their login name, group code or site code. If that name is taken by any other owner, a location falls back to its site name, then to `name_type` (e.g. `alb_user`). Users and groups created in IntuiMetra are refused a taken name.

A Custom View is a sequence of optional parts:

| Part | Stores | Run interactively | Run automatically |
|---|---|---|---|
| **Pre-process steps** (M29) | e.g. run the RP9 data agent's input so data is as current as possible | Shown as "data as at…", user may ask for a refresh | Run, subject to the freshness window |
| **Process** | Dashboard XML (single connection), and/or a source query plus maps | User explores | Data filled headless |
| **Output** | Printer and print setup, file outputs (§6.6), or a data agent's output target with its map | Defaults offered, user may change them | Defaults applied without prompting |
| **Post-process steps** (M29) | e.g. archive files, notify, run another data agent | — | Run by their conditions |

### 5.1a Our settings inside the dashboard XML (M56, Jeff 2026-12-23; built for automation tasks 2026-12-26, §5.2)

**Jeff:** an extra node in the dashboard XML is ignored when it's rendered, so our own settings (with subnodes), e.g. for automation, can travel with the dashboard definition.

**The rule (decided, Jeff 2026-12-23): a Custom View defines what can be done, and never by user.** Its settings are the same for everyone. What differs by user is:

- **what is executed:** automatic filters from their data scope (§7.3c);
- **what they can see:** the view's owners (§5.1);
- **what the names in the settings mean for them.** The view says *Printer 1*, *Printer 2*, *Printer 3*; each user's own setup says which printer each one is (Jeff's example).

So a setting never holds a user's or a site's own value, only a name for it:

| Name in the Custom View | Defined by | As |
|---|---|---|
| Printer 1, 2, 3 | user, or an administrator for them | a printer, tray, paper |
| A destination, e.g. *SAP* | site | FTP address and login, or folder |
| A mail list, e.g. *Store managers* | site | recipients |

- **Printers (Jeff, 2026-12-23):**
  - **Printer 1 is the default printer until the user defines otherwise,** so printing works with no setup. By default printer means the one on the PC doing the printing.
  - **Every user can define their own printers,** web viewer users included, not only Central's: a *My printers* page in the viewer.
  - **An administrator sees and changes every user's printers in Central,** as back office work. *Built as Options → Printers (M66), which also holds a designer's own, rather than on the user in Options → Users.*
  - **Running a view by hand is not automation (Jeff, 2026-12-23): printing is always previewed, so it can be redirected.** Only automation prints straight to a named printer.

    | | Run by hand | Automation |
    |---|---|---|
    | Output | The user prints or exports what's on screen | The task's `Output` records |
    | Preview | Always | Never |
    | Printer | Chosen in the preview; starts on the user's Printer 1 where the program can set it (Central), else the browser's own choice | The named printer, as defined for the user the job runs as |
    | A name with no definition | Doesn't matter: the user chooses | Printer 1: the PC's default printer. Printer 2 and up: fail with a clear message |

  - **In the web viewer** the preview is a PDF and the browser's print window, which reaches any printer the PC has. So no server printing or tray app is needed for printing by hand.
  - **So a user's printer definitions matter mainly to automation,** and to what Central's preview starts on. For someone who only uses the web viewer, *My printers* does nothing until a job runs as them: build it after Central's.
- **Other names with no definition** (destinations, mail lists): fail with a clear message; the site must define them.
- **An automation job uses the definitions of the user it runs as,** and prints from the tray app's PC, so its Printer 1 is that PC's default printer.
- Import lists the names a view uses that the site hasn't defined yet.

**The structure (decided, Jeff 2026-12-23): a `Custom` node with `Explore` and `Automation` subnodes, and others as required.** Names inside the subnodes are a draft:

```xml
<UserData>                                  <!-- the backstop: DevExpress keeps what's in here -->
  <Custom version="1">
    <Explore>                               <!-- an array of definition records: what is produced (rows) -->
      <Definition id="1" name="Sales lines" default="true">
        <Sql>SELECT …</Sql>
        <Layout>…</Layout>                  <!-- columns, order, filters, grouping, pivot -->
      </Definition>
      <Definition id="2" name="Returns by reason">…</Definition>
    </Explore>
    <Automation>                            <!-- an array of task records -->
      <Task id="1" name="SAP sales" when="newRows" test="1">
        <Outputs>                           <!-- each task: an array of output records -->
          <Output id="1" source="explore" ref="1" format="csv" fileName="sales_{date}" />
        </Outputs>
        <Steps>                             <!-- then, in order (M62); address and login stay with the site -->
          <Step id="1" kind="ftp" to="SAP" />
          <Step id="2" kind="email" to="Accounts" onFail="continue"><Subject>…</Subject></Step>
        </Steps>
      </Task>
      <Task id="2" name="Weekly summary" when="always">
        <Outputs>
          <Output id="1" source="dashboard" format="pdf" fileName="summary_{date}" />
          <Output id="2" source="widget" ref="chartDashboardItem1" format="xlsx" fileName="tenders_{date}" />
        </Outputs>
      </Task>
    </Automation>
  </Custom>
</UserData>
```

- **Explore is the preferred source for data feeds (agreed, Jeff 2026-12-23);** widgets and whole dashboards are for reports.
- **Automation tasks are an array of records (Jeff, 2026-12-23):** one `Automation` node, one `Task` record per delivery, every record with the same fields; its files are an array of `Output` records inside it.
  - The Output tab shows them as a grid: a row per task, opening to its files; add, copy, delete, reorder.
  - Each record has an `id` that never changes and is never reused, so a site's job keeps pointing at the right task when tasks are renamed, reordered or deleted.
- **One Custom View can define several outputs (agreed, Jeff 2026-12-23).** Each task is one delivery with its own method; each `Output` in it is one file with its own source, format and name. So files that belong together go in one email, and different destinations are separate deliveries.
  - A site's job switches each delivery on or off and gives it its schedule and recipients, so an imported view sends nothing until the site sets it up.
  - Each delivery is logged and retried by itself: a failed FTP upload doesn't stop the email. Within a delivery, if one file fails nothing is sent, so nobody gets half a set.
- **Explore definitions are an array of records too (Jeff, 2026-12-23):** each `Definition` has an `id`, a name, its SQL and its layout. The end user chooses one from a list. The view carries the definitions themselves, not links to other views, so they travel with it.
  - **Saving a definition is a designer's change to the Custom View,** for everyone who uses it. An end user chooses a definition and may filter or regroup it on screen, but that isn't kept.
  - **The SQL stays the designer's.** An end user runs a definition without seeing or editing its SQL. The server runs it by view and `id`, never from SQL sent by the browser, within the user's data scope (§7.3c).
  - Needs building: Explore's page is for designers and administrators only, and the viewer lists dashboards only (§4.9).
- **SQL in the `Explore` subnode gets Explore's own checks** on save, import and run: one SELECT, the reader login, the user's or job's data scope. `DashboardPolicy` doesn't look there today, and Edit XML or a package can put anything in it.
- Existing Explore views (SQL and layout in their own columns) keep working as they are.

**Where the node goes (recommended): `<UserData><Custom version="1">…</Custom></UserData>`.** Our buttons and our store do the saving, but the XML they save is written by DevExpress: the browser sends its JSON, DevExpress's server code turns it into XML and hands that to `DesignerStorage.SaveDashboard`. So a node must also survive that rewrite. Tested on 25.2.5 with a load, a title change and a save:

| Extra node | After saving |
|---|---|
| Our own node directly under `<Dashboard>` | **Lost** |
| Inside `<UserData>` | Kept, with its subnodes and attributes |
| Inside `<CustomProperties>` | Plain text kept; **subnodes lost** |

- **Our store takes the settings out first (Jeff, 2026-12-23: "preprocess by extracting settings before passing the xml to devexpress").** This is the main safeguard; `UserData` is the backstop for any path that misses it.
  - **A settings object for each open view (Jeff, 2026-12-23: "maintain a settings xml for every custom view in memory and add to the dashboard on save. on load, extract the settings back into our own settings xml object").**
  - **Load:** the store splits the saved XML in two: the dashboard, which goes to DevExpress, and our settings object. The designer, viewer, exports and automation all load this way. Bad settings then can't stop a dashboard opening.
  - *Changed for tasks (2026-12-26): they save at once, not with the design (§5.2).*
  - **In the designer:** the page holds the settings object for the view it has open, and the Output tab edits it. A change marks the view as unsaved, like a design change, but isn't in DevExpress's undo.
  - **Save:** the page sends its settings with the design; the server checks them, adds them to DevExpress's XML and stores both as one definition. If a save arrives with no settings object, the server keeps the stored ones; it never treats *missing* as *empty*.
  - **Save as:** the same, under the new code, unsaved settings changes included.
  - **The working copy belongs to the open page, not to the server (recommended).** One shared copy per view on the server would mix two designers' unsaved changes and be lost at a restart. As with the design today, the last save wins.
  - **Edit XML and packages** show and carry the whole text, settings included.
- `UserData` also survives `Validate` rewriting a dashboard that has no layout. Edit XML otherwise saves the text as typed. Packages copy the XML, so the settings go with it.
- To test when it's built: Save, Save as, Edit XML, packages, and two people saving the design and the settings at once.
- **What travels:** what belongs to the view wherever it runs: output format and page setup, file name pattern, email subject and wording, and the suggested kind of send (every time, or only with new rows).
- **What stays in our tables:** what belongs to the site: recipients, folders, FTP addresses, schedules. **Never passwords:** the definition can be read in Edit XML and goes to other sites in packages.
- An automation job starts from the view's settings and may override them.
- **Backwards compatible by design (Jeff, 2026-12-23): new versions enhance, they don't break what came before.** XML is used so settings can be added or dropped with no schema change:
  - A missing setting means its default, and the default is how IntuiMetra behaved before the setting existed.
  - An unknown setting is ignored **and kept** on save, so an older server doesn't strip what a newer one added. The settings object therefore holds the whole XML, not only the settings this version knows.
  - A setting is never renamed or given a new meaning; a new one is added beside it.
  - A value that can't be used falls back to the default with a warning; it never stops a view opening or importing. The server still refuses anything that looks like a password.
- **Export and import elsewhere (Jeff, 2026-12-23): a Custom View arrives with its settings defined.** Packages (§5.6) already carry the whole definition, so dashboards need no new package format. The receiving site only adds what's its own: owners, recipients, destination and schedule.
  - **The design and its settings are one definition (Jeff).** Settings work as defined until a designer next saves the view. A site's settings change is a local change like any other: "changed here", with the usual keep / take / keep-both choice.
  - **Explore needs no separate settings (Jeff, 2026-12-23; replaces an earlier draft).** An Explore view already saves what it *produces*: its SQL and its layout (columns, order, filters, grouping, pivot). It doesn't repeat output format or method, so there is no new column. Calculated fields are written in the SQL; the grid has none of its own.
  - **An automation setting names its source (Jeff):** an **Explore view**, **one item of a dashboard**, or the **whole dashboard**. With the source go the output (format, file name) and the method (email, FTP, folder).
    - **Every widget has its own data source and query (Jeff, 2026-12-23),** which may differ within a dashboard, e.g. a tenders chart beside a sales by store grid. So a dashboard isn't one set of rows:
      - **Whole dashboard:** laid-out output only (PDF, image, Excel). Data files (text, JSON, XML) need **one widget** or an Explore view as the source.
      - **A widget source** is named by its `ComponentName`, not its caption, which a designer may change. It gives the widget's rows as shown (summarised, its own filters applied); an Explore view is the source for unsummarised rows.
      - ***Only with rows* or *only with new rows*** must name the widget it tests; on a whole dashboard "any rows" has no single meaning.
      - **Several sources in one setting (recommended):** e.g. tenders and sales by store as two files in one email, each with its own format and file name.
      - If a named widget has been deleted, the run fails and says so; saving the dashboard warns first.
    - **Where it's kept (recommended):** the same XML block in either place. A dashboard can carry one in its settings (M56), so it travels; an automation job holds its own, starting from the dashboard's if there is one. An Explore source is always set up in the job. The site-only parts (recipients, addresses, schedules) stay in the job.
    - **To travel, a job must be exportable:** packages would need to carry the automation setting without its site-only parts, or an Explore feed arrives at the next site with no output defined.
    - Today a job holds a list of whole dashboards, one format (PDF, Excel, PNG) and a folder; jobs like that must keep working.
    - **Explore as a source needs building:** its SQL and layout are only put together in the browser. The server must apply the saved filters, column choice and order itself, and send every row (the page stops at 100,000). Filters are the part to get exactly right, or the feed won't match what the designer saw.

**Don't key settings by an element's component name (2026-12-23).** Editing a pivot or chart, or turning an element into another kind, gives it a new one (§5.1b), as DevExpress's *Convert to* does.

### 5.1b The designer's ribbon (M57, Jeff 2026-12-23; first version built)

**Built 2026-12-23** (`designer.js`, `element.js`, `element-form.js`, `NewDashboard.cs`): the *Home*, *Insert*, *Dashboard* and *Advanced* tabs, collapsing, *Add element* and *Edit element* for grids, and the new Custom View template. Everything below applies unless it's listed here:

- **Design with nothing shown (Jeff, 2026-12-23)** opens the designer on a new Custom View (`/design` without a code), not a message. It isn't stored until its first *Save*, which asks for the name, category and owners. *New* is on the Home tab too. A view chosen in the list but not run yet opens in the designer.
- **Only the user changes the viewer's Category and Subcategory (Jeff, 2026-12-23).** Choosing a view, a link, Back or closing the designer leaves them as they are; they're kept for the session. A view opened that way is listed even if the filters leave it out.
- **Not built:** the *Output* tab (needs M56) and *Item* tab, elements other than grids in the form, changing a condition (it's shown, not edited), *Offer it in other dashboards too* (needs server work), hiding *Advanced* by user or role.
- **Found while building:**
  - DevExpress drops the focused element on a click outside the dashboard, so the ribbon keeps those clicks to itself, and the form focuses its element again afterwards.
  - Its Delete key deletes the focused element from anywhere on the page, so dialogs keep their keystrokes.
  - Hiding or removing a column takes its formatting rules, sorting by it and filters on it too, as nothing may point at a missing field. The message says so when a filter went, as the figures can change. Undo restores it all.
  - Drill-down steps only through the fields above the first number, so the form says to put them there, and leaves the tick greyed out until they are.
  - *Save as* on a query with calculated fields copies those too. DevExpress wants their names unique across the data source, so a copy is e.g. *PerUnit 2*; the column follows it and keeps its heading. It's refused if the new query lacks a field the calculation uses.
  - A query saved from another goes beside it, in the same data source; one from the ready-made list goes in the template's.
  - Taking a field out of a query is also refused when a calculated field, or a filter or hidden item of the same element, uses it.
- **Tested** in a copy of the database: add, edit, duplicate, reorder, change query, *Save*, *Save as* and the refusals, changed summaries and drill-down, each undone and redone exactly in one step; an element inserted empty from the *Insert* tab and then edited; default captions; page size, XML, data sources, Settings, Open and Save as from the ribbon; the result in the viewer; a caption change on a grid with a formatting rule, sort, widths, totals and currency altered only the caption; a new Custom View was the same after saving and reopening; read-only view; 800 px window.

Tabs like DevExpress's desktop designer, in place of the single row of icons. DevExpress has no ribbon for the web, so it's ours, regrouping the buttons of the present bar. Designer only; about 75 px high, collapsible to its tabs.

| Tab | Contents |
|---|---|
| **Home** | Add element, Edit element; Save, Save as, Open, Delete, Settings; Undo, Redo |
| **Insert** | Dashboard items, maps, filters, layout |
| ~~**Data**~~ | Dropped (recommended, 2026-12-23): with data sources hidden it has nothing left for most users; DevExpress's data source panel moves to Advanced |
| **Dashboard** | Title, currency, colours, sizing |
| **Output** | Print setup, file format and name, email wording, kind of send (saved by M56), send a test |
| **Advanced** (Jeff) | Edit XML, data sources and custom SQL, parameters; may be hidden by user or role, with the server refusing too |
| **Item** (later, when one is selected) | Duplicate, Delete, Convert to, the item's own options |

**Add element and Edit element (Jeff, 2026-12-23): replaces *Build your own…*.** A low-level user works on one element at a time, with no confusion over data sources. **Element** is the word used on screen (DevExpress says *dashboard item*, we've said *widget*).

- **One place on the Home tab, two buttons:** *Add element* always works; *Edit element* becomes active when an element is focused, and edits that one. (Not one button that changes: a new element is focused as soon as it's added, so Add would vanish.) It follows DevExpress's `selectedDashboardItem`.
- **The same form for both (Jeff, 2026-12-23):**

  ```
  Query    [ Select a query…                    ▾ ] [Save] [Save as]
  Show as  [ ▦ Grid                             ▾ ]
  Available fields          Chosen fields (caption, summary, visible)
  ▸ Advanced
                                             [Cancel] [Apply]
  ```

  - **Query:** a drop-down, with *Save* and *Save as* buttons beside it at the drop-down's height. *Add* starts on the prompt *Select a query*, with the rest greyed out until one is chosen. *Edit* fills the form from the focused element. The list has the queries already in this dashboard first, then the ready-made ones by category.
  - **Show as:** a drop-down with icons, on Grid for a new element. The icons are DevExpress's own, copied as the Insert tab's are, so the same picture means the same thing in both. Types not built yet aren't listed.
  - **Which elements the form offers (decided, Jeff 2026-12-23): grid, pivot and chart only,** for unskilled users. Everything else (cards, gauges, maps, filters and so on) stays with advanced users, on the *Insert* tab with DevExpress's own options.
    - **Built 2026-12-23:** the same form and field list, with one more choice per field, *Where*. Pivot: Rows, Columns or Values. Chart: Along the bottom, Split by or Values, plus how it's drawn (bars, stacked bars, lines, smooth lines, areas). It's filled in by default: text and dates go to Rows or Along the bottom, numbers to Values. Text put in Values is counted. *Where* belongs to the element, so it never changes the query. A pivot or chart needs at least one value.
    - **Changing *Show as* on an element** keeps its place, name, fields, captions, summaries and filters. The form says first if formatting rules or filtering other elements would be lost, and refuses if a column is calculated across the element (percent of total, running total).
    - **Too much to read:** once drawn, a chart with over 60 points along the bottom or over 15 colours says so, names the field to untick and offers *Edit element*. Dates alone along the bottom are left out: they're drawn to scale.
    - **Left to DevExpress's own options:** charts with more than one pane, or range, bubble or financial series. Anything set there (axes, legend, second axis, labels) is kept when the element is edited here.
    - *How:* a pivot or chart is made again from its own description and swapped in with `_changeItem`, as DevExpress's *Convert to* does, under a component name not used before; under its old one the screen isn't redrawn. A grid that stays a grid is still changed in place.
  - **Changes to the query are detected.** Choosing another query, Cancel or closing asks first if a change would be lost.
  - **Apply finishes:** it creates or updates the element. With unsaved query changes it asks first: *Save*, *Save as* or *Go back*.
- **Two kinds of change, two flags (decided, Jeff 2026-12-23).** *A query is changed if its set of fields is changed.* Everything else is a change to the element's own field collection:

  | Change | Changes the |
  |---|---|
  | Adding or removing a field | **query** |
  | *Visible*: whether the element uses the field | element |
  | Caption, summary, order of a field | element: its entry for that field |
  | *Show as*, drill-down | element |
  | A condition (Advanced) | query (as read here: it's part of the SQL) |

  - **Query changed:** *Save* and *Save as* become active, and Apply, Cancel, closing or choosing another query asks to save it.
  - **Element changed:** *Apply* keeps it. Cancel, closing or choosing another query asks before losing it. It never asks to save the query.
  - **A saved query is only its fields and condition,** which is what DevExpress's own query holds, so nothing extra is stored in the `Custom` node.
  - **Edit fills the form from both:** the right-hand list is the query's fields; *visible* is ticked for those the element uses, with the element's captions and summaries. Fields the element doesn't use show their default caption, unticked.
  - **Removing a field that another element uses** is refused, naming that element; *Save as* is the way round it.
  - **A field can be in the element more than once (agreed, Jeff 2026-12-23),** e.g. `net_sales` as a sum and as an average. The query is built from the unique fields: `SELECT <unique fields> FROM <PostgreSQL view>`, plus any condition. (Unique field *names*; not `SELECT DISTINCT`, which would drop real rows, such as two identical sales lines.)
    - The list gets *Duplicate* on a row (Advanced). Adding or removing a duplicate changes the element only; the query changes when a field's first row is added or its last row is removed.
- **A new Custom View starts from a template dashboard (Jeff, 2026-12-23)** that already contains the one data source, with no queries in it. Queries are added inside it, instead of a data source for each query as now.
  - **It has no queries of its own to choose until one is saved,** so the drop-down shows only *Start from a ready-made query*, by category. The first Apply asks for a name, filled in with the ready-made one's, so Enter is enough.
  - The template is `NewDashboard.Create`. It always contains the date parameters (M59, §5.12).
  - Existing dashboards without that data source get it with their first new query; their own data sources stay.
- **Save and Save as (recommended):**
  - *Save* is greyed out when nothing has changed, and for queries that come with IntuiMetra (*Save as* only), as for Custom Views (M49).
  - *Save* changes the query for every element using it. An added field makes no difference to the others; a changed condition does, so then it says which elements are affected. *Save as* gives this element its own. This replaces making a copy silently.
  - Both keep the query in the open dashboard; saving the Custom View makes it permanent. *Save as* asks for the name and has the tick box *Offer it in other dashboards too*.
- **Choosing another query while editing** keeps the chosen fields the new query also has, and lists the ones it would drop before going ahead.
- **No data source prompt for now (Jeff, 2026-12-23):** everything is in the one PostgreSQL database, so the form makes or reuses the data source without mentioning it. A *Data source* drop-down above *Query* can come later if there is ever a second one; until then each query is taken to be on the `IntuiMetra` connection, so nothing saved now needs changing.
- **Simple first, Advanced when ready (Jeff):** Simple has the query, the kind of element, fields, captions and the usual summary. *Advanced* opens in the same dialog: other summaries, hidden fields, drill-down, more conditions. Skilled users save time with it too, and still have the other tabs.
- **Recommended rules for Edit:**
  - It changes only what the dialog shows. Colours, conditional formats, sorting and anything else done in the designer are kept.
  - An element the dialog can't show properly (a gauge, a map, custom SQL) says so and offers DevExpress's own options, rather than opening half of it.
  - One undo step, as now.

- **Output rather than Automation (recommended):** the tab says *what* the view produces, by hand or automatically. *Where to* and *to whom* are the view's tasks, and *when* is the server's schedule (M61, §5.2); the tab can list the jobs that use the view and link to them.

### 5.2 Automation (M12, decided)

**M61 (decided, Jeff 2026-12-26): Central defines automation; IntuiMetra Server schedules it.** This replaces "automation happens only in Central" and "Central runs automation" (2026-12-19).

| Part | Does | Where |
|---|---|---|
| **IntuiMetra Central** | Defines each Custom View's task list: what is sent, as what, and where to. Also the named email lists and FTP sites | Any PC |
| **IntuiMetra Server** | Owns the schedule and runs it. Builds the files and delivers them by email, by FTP and to folders, with nobody signed in | The always-on server, as a Windows service (§7.4) |
| **The tray app** | Shows the schedule on the DevExpress scheduler, where task lists are given their times. Shows what ran and what failed | The server PC |

- **No separate automation service.** It would need its own database login, install and monitoring, and could produce nothing while the server was down.
- **Only the server connects to PostgreSQL.** Central, the tray app and browsers use HTTPS to the server, so a PC with Central needs the server's address, not the database's.
- **Printing and Office need a signed-in Windows user** (§5.4), so the tray app does those, on a PC that stays signed in. Those jobs depend on that PC.
- **Folders are full network paths** (`\\server\share`): a service has no mapped drives, and its Windows account must be allowed to write there.
- **Built 2026-12-26:** the task lists (below).
- **Built 2026-12-27:** *Run now*, email and FTP (M62, M63), the server's schedule and the tray app that shows it (M65, below), and printing by the tray app (M66, below).
- **Not built, and not defined:** Office. Emails, Excel files and folders no longer need it, so what an Office step should do is an open question (O-M27).

**What a Custom View can send, and where (M60, Jeff 2026-12-26).** Defined in Central (built 2026-12-26), run by the server (M61; to folders, on *Run now*, built 2026-12-27).

| What is sent | As |
|---|---|
| The whole dashboard | PDF, image |
| One element | PDF, image, or its data as Excel or CSV, formatted as the element shows it |
| An Explore view | Its data, every row, as Excel, CSV, XML, JSON or a web page. The saved layout's columns, order, sorting and filter apply |

- **XML and JSON come from Explore only (Jeff, 2026-12-27).** They get their shape in one of two ways:
  - **From the SQL (Jeff's suggestion, checked on PostgreSQL 18.6):** SQL that returns one `json`, `jsonb` or `xml` column is the document, and the file is exactly that. This suits a layout someone else has set, such as a SAP feed (§5.11). Use `json_build_object` rather than `jsonb_build_object` when the order of the names matters: `jsonb` reorders them. One row makes the whole file; several go in a JSON array, or inside one `<Data>` element. XML that isn't one complete document stops the task.
  - **From the grid's grouping,** for someone who doesn't write SQL: with *Nest the rows* ticked, each grouped column is a node, named after the column, holding the next. Without it, each row is a record.
- **Where to:** a printer (PDF), a folder, email or FTP, as steps after the files are made (M62, below).
- **HTML is new, for a group's intranet:** a page with a fixed name that each run replaces. It shows when it was updated and reloads itself. *Note:* anyone who can open the folder sees it, with no sign-in and no seat.
- **A Custom View has a list of named tasks,** as many as it needs, kept in its definition's `Custom` node (M56, §5.1a), so they travel with it.
- **Email lists and FTP sites are kept separately, by name, for the site.** A task picks the name, so changing a list changes every task that uses it, and no password is in a dashboard.
- **Running:** the server's schedule (M61). A schedule names a Custom View; the server reads that view's tasks and does them, and the tray app does the printing.
- **Dates aren't automation's concern.** A dashboard and an Explore view each have their own starting range (M59, §5.12), and a run uses it. SQL that needs different dates doesn't use the parameters.
- **Recommended:** *Copy task from another view*; when to send (always, only with rows, only with new rows); a task's link to an element survives renaming it; a run sees the data of the person who last saved the job (M50).

**M62 (Jeff, 2026-12-27): export first, then steps.** A task makes its files; once they are made, its steps run in order. This replaces one destination per task, which needed two tasks, and two exports, to email and FTP the same file.
1. **Check:** every time, only with rows, or only with new rows.
2. **Export:** all the files, into the run's own working folder. If one fails, no step runs.
3. **Steps, in the task's order:** email, FTP, copy to a folder, print. *Later:* a send-once confirmation, and custom steps (§6.4).
4. **Finish:** the files move to the archive if every step worked, or to *Failed* if one didn't.

*Built 2026-12-27: defining the files and steps, on the task form; running to folders, the archive and the event log ("Running tasks, as built", below). Built since: email and FTP (M63), printing (M66), only with new rows (M67). Not built: send once.*
- **These are M29's post-process steps,** not a second kind. A step runs when those before it succeeded, or failed with *carry on* ticked (`onFail="continue"`). A step that runs only on failure isn't needed: failures raise an alert (below).
- **Which files a step takes** is a fixed rule: printing takes the PDFs, a web page goes only to folders, and everything else takes every file. The form says so when a step doesn't take them all.
- **Retries** use the same files and start at the step that failed, so nothing is sent twice. So each step's result is logged by its id, which is never reused.
- **A copy to a folder writes a temporary name, then renames.** Only a move on the same drive is instant (to a share it's a copy), so this is what keeps a program watching the folder from picking up half a file (Jeff). FTP does the same where the receiving server allows renaming.
- **Send once (later):** the export records exactly which transactions went into the file, and the confirm step flags those, not whatever the query would return by then. The flags are IntuiMetra's own (§6.7); Retail Pro isn't written to.
- **"New rows"** are those the task hasn't sent in a run where no *stop* step failed (M67, below).
- **Archive:** one folder for the site, set in Options, never in a definition. Each run gets its own subfolder, so fixed file names don't overwrite each other. Files are deleted after a set time (recommended: 90 days), as they can hold customer details. A web page on an intranet stays where it is.
- **Print steps** wait for the tray app for an hour (decided, Jeff 2026-12-27), then count as failed.
- **A step it doesn't know,** from a newer version, is kept and shown as a problem, and the task doesn't run.

**Everything is logged as events (Jeff, 2026-12-27; built, and alerts go to IntuiPortal, below).** One log for the server: each run, file and step, with times, row counts, destination, result and error. Never the contents of a file or a password. **An alert is an event that needs someone to act,** so alerts come from the log and nothing is reported twice.

| What happened | Logged as |
|---|---|
| Sent, or nothing to send | Information |
| Failed, then a retry worked | Warning |
| Still failing after the retries, or never ran | Alert, to IntuiPortal |
| The next run works | Clears the alert |

- **The route is the one designed for IntuiPay:** through IFAgent, signed with the site's `AlertsKey`. The log is also the queue: an alert is marked as passed on, so none is lost while the connection is down.
- **Passing alerts on, as built (M64, 2026-12-27).** `Automation/AlertRelay.cs` sends each alert, and later its all-clear, to IFAgent on the same PC, in order. IFAgent signs them with the *Central User* licence's `AlertsKey` (the *User* licence's if Central has none), so IntuiMetra holds no key.
  - An alert is marked as passed on only once IFAgent has it on disk. While IFAgent is off, busy or has no licence for IntuiMetra, alerts wait in the log, and the reason is logged once.
  - **Every alert is a *Warning* for now:** by the portal's default policy it opens a ticket after 24 hours, or sooner if it keeps failing (IFAgent passes on a repeat at most every 6 hours), and is cleared when the task next works. A manual run counts too.
  - **Deleting a task closes its alerts,** as it can never work again.
  - `IntuiMetra:AlertRelay` is IFAgent's address; empty turns this off. Each site needs `Database/automation_alerts.sql` before the newer server.
  - **Not passed on yet:** licence alerts, which are only in the server's own log.
- **Severity is set per task (recommended),** so a failed SAP feed can open a ticket, and a missed weekly summary emails a contact.
- **Business alerts** such as negative stock still go to the retailer's own people (§5.10).

**Running tasks, as built (2026-12-27).** *Run now* and *Results…* on each task in Central.
- **One worker in the server** (`Automation/TaskRunner.cs`), one run at a time. A task already waiting or running can't be started again. It needs a valid IntuiMetra Central licence.
- **A run sees the data of whoever pressed *Run now*** (M50), and stops if that user has since been removed or made inactive. An administrator's *All data* override doesn't carry over.
- **A task that can't be done whole isn't started:** one with no mail server for its email step, or a Printer 2 its user hasn't chosen, says so and makes no file.
- **Only with rows** counts an element's rows without its totals, so a grid holding nothing but a totals line isn't sent.
- **A query that fails stops the task.** DevExpress would otherwise put the error in the file.
- **Nothing is left out silently.** An Explore file holds up to 1,000,000 rows, and past that the task fails. It also fails if the saved view has something in its search box, a filter on the pivot, or a filter the server can't follow (such as a month ticked in a date column's list). Put those in the SQL. A filter that is switched off on the grid isn't applied.
- **Folder step:** three attempts, 2 and 8 seconds apart. A file of the same name is replaced. If one file arrives and a later one doesn't, *Try again* copies only the ones still missing (the same for FTP).
- **If the server stops during a run,** or loses the database, the run is marked failed when it recovers, not repeated by itself.
- ***Try again*,** on a task's latest failed run, uses the same files and does only the steps that haven't worked. If the files were never made, they are made again with the data of whoever pressed it. If they are gone and a step was already done, it is refused: *Run now* does the whole task.
- **Testing a task (M74, Jeff 2027-01-01; built):** *Test…* beside *Run now* makes the task's real files for the person to save and look at, and lists what each step would do with them. It sends nothing and does no step.
  - **Nothing is recorded:** no run, event or alert, and no rows marked as sent. An open alert, *Try again* and the next real run are unaffected.
  - **It shows the files even when a run would send nothing** (no rows, or none new), and says so. With none new, the files hold every row.
  - **A step that isn't ready doesn't stop it:** with no mail server, or a printer not chosen, the files are made and the reason is shown.
  - **The data is that of whoever tests,** as for *Run now*. A scheduled run uses that of whoever last saved the schedule.
  - **The files** are in the automation folder under *Test*, for that user only, always as a download. They go after an hour, or when the server starts. One test is made at a time.
  - **How:** `Automation/TaskTests.cs`. `TaskRunner.MakeFiles` makes the files for both, so a test can't differ from a run; `SentRows.Peek` finds the new rows without changing anything.
- **If a step fails, the run has failed,** even when a later step carried on. Its files go to *Failed*.
- **Archive:** Options → *Where to send*. Left blank, it is `C:\ProgramData\IF\IntuiMetra\Automation\Archive`, open to the PC's administrators only. Clean-up takes only the files a run recorded, never anything else in the folder. If the files can't be archived, the run still counts as done, with a warning.
- **Files take the server account's rights:** a shared folder has to let that account write to it (§7.4).
- **Database:** `Database/automation_runs.sql`, run as postgres: `metra.task_run` and `metra.event_log`. Both are kept for a year. The log has no page of its own yet; a run's results are under *Results…*.
- **New rows (Jeff, 2026-12-27; built as M67, below): a unique ID together with the date IntuiMetra last wrote the row** (`loaded_local`), not the source's modified date. The loader compares `row_hash` and writes a row only when something in it changed, so re-reading the same data doesn't move the date. Every source has it, whereas a source's own modified date can be missing. The ID says which row it is, and the date says whether it has changed since it was sent.

**Email and FTP steps, as built (M63, 2026-12-27).**
- **Where:** Options → *Where to send*. The site has one **mail server**, which only an administrator can change; a designer sees whether there is one and the address emails come from. Email lists and FTP sites stay with designers.
- **Mail sign-in:** a user name and password, **Microsoft 365 as an app**, or none (a relay on the client's network). A password is never sent over an open connection, and *STARTTLS* means required, never "if available".
- **Why Microsoft 365 is separate:** Microsoft turns off password sign-in for SMTP by default for existing tenants at the end of December 2026, and is to announce the final date in the second half of 2027. SMTP with OAuth stays. IntuiMetra signs in as an app the client registers in their own Entra, limited to one mailbox; the form lists the steps. SMTP was chosen over Microsoft Graph because Graph needs an upload session and `Mail.ReadWrite` for files over 3 MB. **Not yet tried against a real tenant.** The app's client secret ends on a date the client chooses, and emails stop until a new one is entered.
- **Knowing it's the right server:** SFTP has no certificates, so its key is approved once (*Check connection* shows its fingerprint) and a different one is refused, before any password is sent. FTPS and mail use the certificate if Windows trusts it; otherwise it is approved the same way. A new server, port or type needs approving again.
- ***Check connection*** signs in and finds the folder, and writes nothing, as something may be watching it. ***Send test*** sends one email.
- **One email a step,** to everyone on the list. If the mail server refuses one address nobody gets it, and the message names the address, so *Try again* never sends to some people twice.
- **An email that may have gone isn't sent again by itself:** if the connection is lost once the message is on its way, the step fails and says so. Every try has the same Message-ID.
- **Subject and message** take `{date}`, `{time}` and `{view}`, as file names do: the date is when the files were made.
- **FTP uploads** go up as `name.im-part` and are then renamed; a tick on the site turns that off for servers that don't allow renaming. A server that won't rename over a file has the old one removed first, but only once renaming is known to work.
- **Retried** (3 attempts): no connection, no answer, a busy server. **Not retried:** a wrong password, a refused address, a changed server. A server that says nothing for a minute is given up on (`IntuiMetra:SendTimeoutSeconds`).
- **Not included:** SFTP sign-in with a key file instead of a password; FTPS servers that insist on resuming the same TLS session haven't been tried.
- **Libraries:** MailKit, SSH.NET and FluentFTP (MIT). About → *Open source…* lists every open-source library with its licence; `Tools/open-source.mjs` makes the list, and stops if a library that ships isn't in it. Oracle's driver (RP9 agent) isn't open source: its own `LICENSE.txt` goes with it in the installer.
- **Database:** `Database/automation_sending.sql`, run as postgres.

**The task lists, as built (2026-12-26; steps 2026-12-27).**
- **Where:** *Tasks* on the designer's Home tab, and *Tasks…* on Explore's bar. Email lists, FTP sites and folders are in Options → *Where to send*, and can also be added from inside a task. Designers and administrators can change both.
- **Stored in the view's definition:** a dashboard's in `UserData` → `Custom` → `Automation` (§5.1a). **An Explore view has no XML, so it keeps the same `Custom` node in its own column** (`metra.custom_view.settings_xml`); this settles O-M26.
- **DevExpress never sees them.** The designer's and viewer's storages take the node out on load; saving a design puts the stored one back. Edit XML, packages, *Save as* and *keep both* carry it.
- **Each task change saves at once, apart from the design** (as Settings does). This replaces §5.1a's plan for the open page to hold the settings until the design is saved: a design save and a task save then can't undo each other. Unsaved design changes are offered for saving first, because a task can name any element.
- **Folders are named too,** like email lists and FTP sites, so a definition never holds a site's own path (§5.1a's rule).
- **A task's link to an element:** by component name, with its caption. Renaming the element updates the task when the design is saved. If it's deleted, the task drops the component name and shows as broken: DevExpress may give a later element the same name, and the task would have sent that instead. An element changed into another kind is found again by its caption.
- **Ids are never reused** (`nextId`), for tasks, files and steps, so a schedule can't end up pointing at another task.
- **Settings a server doesn't know are kept** when a task is changed. Any name containing *password* is refused in Edit XML and in packages.
- **Views that come with IntuiMetra, and read-only ones, are locked (M49):** tasks are part of the definition, so *Save as* first.
- **A list, site or folder in use** can't be renamed or deleted. A package's preview names those its tasks need that the site hasn't set up.
- **FTP passwords** are encrypted with the server's own keys and never sent to a page. Changing the server or user name asks for the password again. If the keys change (the development run and the Windows service have different ones), the site says the password must be entered again.
- **Printing** offers Printer 1 to 3 (§5.1a), PDF only. A web page goes to a folder only. Explore sends data or a web page, not PDF.
- **Database:** `Database/automation_tasks.sql`, run as postgres.

**Automation means running one or more Custom Views automatically instead of interactively**, using what each one stores. For example:
- A Custom View with a default printer and print setup **prints**.
- A Custom View that updates RP9 stores its **map**. The engine reads the source, applies the map and calls the RP9 data agent's output.
- Update the Shopify schema, select the new records, and export them through another data agent's output (§6.5).

An **automation job** is a schedule, an ordered list of Custom Views, the identity it runs as and the host it runs on. Every run writes a run log (§6.7).

**Central runs automation (Jeff, 2026-12-19; replaced by M61, and kept for why printing and Office need a signed-in PC).** Automation is only in IntuiMetra Central, and Central executes the jobs; a scheduled job depends on a Central PC being on.
- **The split:** Central holds no database credentials, so the server still queries the data and builds the exports (PDF, Excel, files) through the management API. Central delivers them: printing, email, FTP, file shares, Office.
- **Why it suits Central:** it runs as a signed-in user, so it has what a Windows service lacks:
  - the user's mapped drives, network shares, local printers and VPN routes;
  - desktop software: Outlook, Excel and other Office automation, which Microsoft doesn't support from a service, and Windows programs a custom step runs (M28);
  - reliable printing (§5.4);
  - email through the user's Outlook or Microsoft 365 account, with no stored SMTP password.
  - Email and FTP themselves work from anywhere; what Central adds is the user's identity, desktop and machine.
- **What it costs, and how it's handled:**
  - **The PC must be on and Central running.** Windows Task Scheduler can start Central for a job (`IntuiMetra.Central.exe --auto JOB`), so nobody has to open it first; a logged-off Citrix session stops jobs, so automation belongs on a fixed PC.
  - **Runs use the user's rights.** A custom step can do whatever that user can, so the run log records the user and the PC.
  - **One host per job:** each job names the Central PC that runs it, so two PCs never both run it.
  - **No Central seat** is used by a running job: automation is included in the Central licence (M40).

**The schedule and the tray app, as built (M65, 2026-12-27).** This replaces the first automation spike (M40, 2026-12-20), in which a tray app on each PC ran jobs of its own.
- **A schedule is** a Custom View, all its tasks or named ones, a first run, a repeat, on or off, and the user who last saved it (`metra.task_schedule`). *Every task* includes tasks added later. Deleting a view deletes its schedules.
- **The server runs it by itself** (`Automation/Scheduler.cs`), signed in or not, with the tray app open or not. When a time comes it queues the tasks exactly as *Run now* does, so files, steps, retries, archive and alerts are the same.
  - **Up to 15 minutes late still runs** (the server was restarting or the PC asleep). After that the run is recorded as *missed*, with the reason, and raises an alert, which clears when the task next works.
  - **Never a backlog:** after days off only the latest time counts, and the log says how many passed.
  - **A time runs once,** whatever restarts: a unique index on schedule, task and time.
  - **A task that is already running** is waited for, within the same 15 minutes.
  - **Changing only the tasks runs nothing.** Changing the time, or switching it back on, starts the schedule from now.
  - **The licence:** nothing runs unless the site's Central licence is valid; times that pass meanwhile are missed, with the licence as the reason. After a restart it waits for the licence check rather than failing the run. No seat is taken.
- **Times are local wall-clock times with no time zone,** so 07:00 stays 07:00 across daylight saving. A time in the hour skipped as daylight saving starts runs an hour later by the clock.
- **Whose data: the person who last saved the schedule** (M50). The form and the calendar both say whose, and a drag or a skip that changes it says so. *Note:* a designer who changes a task or view that someone with wider access has scheduled gets that person's data sent.
- **The tray app** (`IntuiMetra.Automation.exe`, on the server's PC): the next runs, the last results, what needs attention, and a message when something fails or is missed. It asks the server every 30 seconds with Central's certificate and key and no user, so it can't change anything. It also prints (M66); closed, print steps wait for it and everything else goes on.
- **The schedule window,** opened from the tray icon: DevExtreme's Scheduler by day, week, month or as a list. Double-click to add, drag to move, *Skip or remove* on an item; a repeating one asks *this run* or *every run*. Dragging every run changes the time of day and keeps the first run's date; runs skipped or moved one by one stay so. Beside it: what needs attention, what is switched off, and the latest runs. A designer or administrator signs in each time it is opened.
- **Central no longer has an Automation window.** Its task list shows each task's next run.
- **DevExtreme writes removed runs and *End repeat* dates in UTC** though the times are local; the server turns both back into local time. A repeat ending "on 24 December" last runs on the 23rd, as the calendar shows. Its repeat editor can't say *last business day of the month*, though the server can run such a rule.
- **Ical.Net** (5.2.4, MIT) works out the repeats: a third-party package the installer build must restore.
- **Each site needs** `Database/automation_schedule.sql` before the newer server. It removes the spike's tables only if they hold no jobs or runs.
- **Not built:** starting it at sign-in (the installer's job), and *Run now* from the schedule window (it is in Central).

**Printing, as built (M66, 2026-12-27).** The server makes the PDF, and the tray app on the server's PC prints that file.
- **What prints is our own PDF** (`PdfOutput`, M58): footer, orientation, page size, and every row of a view that is one grid. The tray app adds nothing and doesn't use DevExpress's dashboard printing. Compared on a three-page grid: the print matches the PDF page for page. A page larger than the paper is shrunk to fit.
- **The run is parked, so nothing else waits.** At a print step the run becomes `parked` in `metra.task_run` and the worker goes on to other tasks. Once the step is over the run rejoins the queue and finishes as it was begun, even if the view has changed since. It survives a restart of the server.
- **An hour** to be taken by the tray app, then the step has failed (`IntuiMetra:PrintWaitMinutes`). A tray app that takes it and then goes quiet for 5 minutes fails it too, saying it may have been printed.
- **Never printed twice by itself.** Each file is noted once Windows has it, and *Try again* prints only the others. *Sent to* the printer is as far as any program can see: a paper jam isn't reported.
- **Printer 1, 2 and 3** are each user's own (§5.1a), and a run uses those of the user it runs as. They are set in Options → *Printers*: your own, or anyone's for an administrator. Each is a printer on the server's PC, with a tray and paper if wanted (`metra.user_printer`). Not chosen, Printer 1 is that PC's default printer, which can move: with *Let Windows manage my default printer* on, it follows the last printer used, our own prints included, so the page advises choosing one; Printer 2 or 3 stops the task before any file is made.
- **Refused, with the reason:** a printer that asks for a file name (*Microsoft Print to PDF*, XPS, OneNote, fax), as its window would wait for ever; one that is missing or offline; and a **default** printer that belongs to a computer connected by remote desktop, so a site's reports don't come out at a support person's desk. Such a printer can still be chosen by name, and works only while that computer is connected.
- **Access:** the tray app has no user and the files hold data, so the server answers only on its own PC (`/api/automation/work`), gives each step to one tray app with a token, and hands out only that run's PDFs. They are not saved to disk.
- **Library:** `DevExpress.Document.Processor`, the same version as the server's DevExpress.
- **Testing without paper:** `IntuiMetra.Automation.exe --print-to=FOLDER` prints to PDF files there.
- **Database:** `Database/automation_printing.sql`, run as postgres after `automation_schedule.sql` and before the newer server.
- **Not built:** *My printers* in the web viewer (nothing runs as a viewer's user), and a printed header or copies.

**Only new rows, as built (M67, 2026-12-27).** A task can run *only when there are new rows*, or, for an Explore view, *new or changed rows*. With none it makes no file, sends nothing, and its result says how many are there that were sent before.
- **Each task remembers the rows it has sent** (`metra.task_row_sent`): what tells the row from others, and its `loaded_local`. It doesn't go by "since the last run", because the written date is when a load started, so rows from a load still running would be missed. What is kept is a hash, so no customer details.
- **Explore views:** the user ticks the columns that tell one row from another. `row_id`, or else `id`, is ticked for them. A row with nothing in those columns, or two rows alike in them, stops the task with a message. *New or changed* needs `loaded_local` in the view's SQL.
- **Dashboards:** one grid on it is the test, by its columns without the totals; new rows only. A whole dashboard, chart or pivot can't be tested.
- **What goes (for Jeff to confirm):** an Explore file holds only the new rows, unless *Put every row in the file* is ticked. A dashboard's files hold everything it shows.
- **The first run sends everything (for Jeff to confirm),** as nothing has been sent yet. *Results…* shows how many rows are remembered, and can forget them so everything goes again.
- **Remembered only once the steps have worked:** no *stop* step failed and at least one step was done. Until then they are held against the run (`metra.task_row_run`), so waiting for the printer, a restart or *Try again* loses nothing. A failed run's rows are new again next time.
- **Gone and back:** a row that leaves the view and returns is new again, such as an item below its minimum a second time. Not when the only column is `row_id` or `id`, as those are sent once. A run by a user who sees fewer stores forgets nothing it couldn't see.
- **Only rows inside the view's own dates are looked at,** so the range should be longer than the gap between runs.
- **In an email's subject and message,** `{new}` is the number of rows found and `{before}` the number still there that were sent before.
- **Changing the columns starts afresh.** Deleting the task or view forgets its rows.
- **The document row views:** `row_id` is now made from the document's id and the line's number or sequence. The loader deletes and writes again a changed document's lines, so their own `id` changes, and every line of an edited receipt would have been new. A line inserted in the middle still renumbers those after it. `loaded_local`, the document's, is the last column.
- **Not possible:** SQL that returns one finished JSON or XML document, as it has no rows to compare. Data Sets (M68, §4.9a) are to replace most of these.
- **Database:** `Database/core_transfers_asn.sql` (only for `core` tables made before D84–D86), `Database/document_rows.sql` again, then `Database/automation_new_rows.sql`, as postgres, after `automation_printing.sql` and before the newer server. It replaces the views in place, so a site's own `report.ud_*` views that use them stay; only a site with an old column order has them dropped and made again, and there such a view must be dropped first.

### 5.3 Pre- and post-process steps (M29)

**Decided:** a Custom View stores pre- and post-process steps, e.g. running the RP9 data agent first. **Recommended:** the details.

Step types, the same list for both:
- run a data agent's input;
- run a custom step (§6.4);
- refresh database objects, e.g. a materialized view after an agent load;
- run another Custom View;
- post-process only: archive or move files, send a notification or email, run a data agent's output.

Each step has a **run condition**: always, on success, or on failure. For example, alert someone when an export fails, and archive only after success.

Safeguards:
- **Freshness window:** "skip if this data agent loaded within the last N minutes", read from the agent run log (§6.7). Without it, every opening of a dashboard would start an agent run.
- **One shared refresh:** concurrent requests for the same agent input share **one** run; later requests wait for it. That covers 20 store browsers at once, or a scheduled job overlapping a user.
- **The web viewer never starts agent runs.** Viewers see data as at the last refresh, so a browser can't put load on RP9.
- **Change-based steps:** a step can run only if the input changed something, e.g. "export only if the Shopify run inserted or updated orders" (§6.7).
- **Time limits:** each step has a timeout, so a stuck agent can't block a job forever.
- **No overlap:** a job never starts while its previous run is still going.

### 5.3a Automatic refresh (M36, 2026-12-19)

**Jeff:** refreshing looks different from a first load (the spinner sits in a corner card over the faded item, and the item stays on screen), and that suits an **automatic refresh** when a data agent polls its source into PostgreSQL in near real time. **Recommended:**
- **Decided (Jeff, 2026-12-19): automatic refresh is an IntuiMetra Central feature.** Central's own viewer window refreshes automatically; the web viewer in a browser keeps the manual ▶ refresh and shows "Updated hh:mm". Central tells the page it is Central before the page loads; in a browser the page opens no event stream and starts no timer.
- **A Custom View setting, *Refresh automatically in IntuiMetra Central*:** Off (the default), *When its data changes*, or *Every N minutes* for data no agent loads.
- **When its data changes:**
  1. A data agent running on a short poll logs each run in `sync.sync_run` (§6.7). At the end of a run that changed rows, it sends a PostgreSQL `NOTIFY` naming the run and the entities it changed.
  2. IntuiMetra Server keeps one connection that `LISTEN`s. It works out which Custom Views read those entities, through the reporting views their data sources select from (PostgreSQL records which tables each view depends on).
  3. It tells the open viewers of those views, over one server-sent-events stream per browser.
  4. The server first marks only those data sources out of date in DevExpress's shared cache (`DataSourceCacheKeyCreated` → `InvalidateCacheRecord`). The viewers then call `refresh()`: the first request refills the cache with one query, and every other viewer reads it. The corner spinner shows, and the user's filters, drill-down and selections stay as they were.
- **Safeguards:**
  - **A minimum interval** (e.g. 30 seconds, per view). Changes inside it are combined into one refresh, so a busy agent can't make a dashboard flicker.
  - **Hidden tabs don't refresh.** They refresh once when shown again.
  - **One query for many viewers.** DevExpress already keeps one in-memory cache per data source and parameter values, shared by all users (refilled on request once older than `DataReloadingTimeout`, 300 seconds by default, settable per data source). Automatic refresh must not use `reloadData()`: that resets the shared cache for everyone, so twenty viewers would mean twenty queries. The ▶ button keeps `reloadData()`, because a person asking for fresh data should get it.
  - **Viewers still never start agent runs (§5.3).** Automatic refresh only re-reads what agents have already loaded.
- **The viewer shows "data as at hh:mm"** from the run log, updated after each refresh, so people can see the data is live.
- **Automation is unaffected:** scheduled runs fill data once, as before.
- **Checked 2026-12-19:** the DevExpress web dashboard (25.2.5) has no automatic or timed refresh of its own, neither an option nor a documented pattern. It offers `reloadData()`, `refresh()`, `markDataSourcesForReload`, the reload timeout and cache invalidation, which this design uses.
- **Spike: built 2026-12-19.**
  - Columns `metra.custom_view.refresh_mode` (off / changes / interval) and `refresh_minutes` (1–1440), set in the designer's Settings dialog.
  - Agents send `NOTIFY intuimetra_data` with JSON `{"run": <sync_run id>, "entities": ["core.stock_movement", …], "asAt": "<local time>"}`, or a plain comma-separated list of entities.
  - `metra.report_views_reading(entities)` walks `pg_depend` to the `report` views that read those entities; a Custom View is affected if its XML names one of them.
  - Instead of invalidating cache records, each view has a data version that is part of DevExpress's cache key (`DataSourceCacheKeyCreated` → `CustomData`). A change bumps the version of the affected views only, so the next request makes one new cache record that all viewers share.
  - **Saving a view's dashboard also bumps its data version (2026-12-21):** the designer, the XML API and a package that replaces a view all save through `CustomViewStore`, which bumps it, because DevExpress's cache key doesn't include the query: without it, viewers kept the old dashboard's cached data (old SQL results, or no rows for a column the new dashboard reads) until the server restarted.
  - `/api/events` is the server-sent-events stream. Central's viewer (`IntuiMetra.Central --view CODE`, or *View* in the main window) listens and calls `refresh()`, at least `IntuiMetra:MinRefreshSeconds` (30) apart, and waits while hidden.
  - Tested: a notice for `core.stock_movement` refreshed Central's open Sales by Store window (one data request, new "Updated" time); the browser viewer of the same view did not refresh.
  - Still to do: "data as at" from `sync.sync_run` instead of the refresh time.

### 5.4 Other design points (recommended)

- **Printing:** printer names belong to a machine, and Windows services have known problems printing from the background session. Jobs that print are tied to a named host and run as a user account or print an exported PDF. Each Custom View stores a fallback printer.
- **Versioning (superseded 2026-12-19):** no separate draft and published copies; saving updates the view (M11). To work on a view without its users seeing the changes, Save As a copy owned by yourself, then save over the original when it's ready. Keeping earlier saved versions for rollback is still worth having.
- **Schema note:** `metra.dashboard` (D53) already has the owner model. The Custom View either extends or replaces it. "Administrators only" isn't an owner type yet (O-M2).

### 5.5 The selector and dashboard URLs (M33)

**Decided:** IntuiMetra Server provides a **viewer and a selector** of the Custom Views available to the user, and each Custom View has a **URL**, which is also useful for automation. **Recommended:** the details.

- **The selector is the web viewer's home page.** It lists only the Custom Views the signed-in user may see (published, or with the user, one of their groups or their location as an owner), organised by folder or category, with search and favourites, and "data as at…" from the agent run log (§6.7). Opening one shows its dashboard. Central uses the same list and order to manage them.
- **Every Custom View has a stable URL**, built from its code rather than its name, so renaming doesn't break links. Uses:
  - links in emailed or exported reports from automation;
  - bookmarks and shortcuts for store staff;
  - wall or kiosk displays showing one dashboard.
- **A URL still needs sign-in.** A wall display uses a view-only kiosk user with a named device token, so it takes one seat.
- **URL parameters** are limited to those the Custom View declares (e.g. site, date range) and validated like any input. A URL never carries SQL.
- Signed links that expire could come later, if access without signing in is ever wanted.

### 5.6 Custom View packages (M34)

**Decided requirement:** Custom Views can be **exported and imported**, for canned installs and paid customisation (§2). **Recommended:** the details.

- **Business partners can sell their own customised reports.** Partners have traditionally sold their customers their own sets of customised reports. Packages let them keep doing that: a partner builds Custom Views in their own Central against the standard schema and sells them as a package.
- **A single Custom View can be installed on its own.** If a dashboard is customised for one client, a package containing just that view installs it, without touching the client's other views. A package holds one Custom View or a set.
- **Packages are portable because every customer has the same database schema.** Views built against IntuiForge's sample database run on any customer's server. A package can't contain connection details (it uses the single `IntuiMetra` connection), so nothing site-specific travels with it.
- **What a package contains:** the Custom Views (dashboard XML, steps, maps, outputs, parameters, folder), plus anything they depend on that isn't standard:
  - reporting views or functions that aren't in the base schema, as installable SQL;
  - the data agents or agent versions the steps need, declared as requirements rather than shipped inside.
- **Identity and versions:**
  - each package and each Custom View in it has a stable identifier, a version and its author: IntuiForge, a named partner, or the customer;
  - the server records which package version installed each view.
- **Import is validated:** the validator (§4.4) runs on every imported view against the customer's data, and missing requirements (a view, an agent) are reported before anything is installed.
- **Updates and local changes:** when a new package version arrives for a view the customer has changed locally:
  - IntuiMetra shows the conflict;
  - the customer, partner or IntuiForge chooses to keep the local version, take the new one, or keep both, with the new one saved under a new code.

  Local changes are never silently overwritten.
- **Ownership on import:** the importer chooses the owners (none = published).
- **Partner content:** whether partners can protect their package content from being copied or edited is open (O-M12).
- **Import without Central:** canned installs receive packages through a server-side import, e.g. done by the installer or by IntuiForge support, so a customer without Central can still be updated.
- **Views in packages (2026-12-20, with M47 and M48):** packages have two jobs, **reproducing a head office setup at other sites** and **distributing custom content** (IntuiForge, partners). Both carry `report` views as well as Custom Views:
  - **A package can hold views only,** with no Custom View: e.g. views proved in Explore at head office (§4.9), sent to every site.
  - **Explore Custom Views travel like dashboards** (SQL and grid layout).
  - **Dependencies:** export follows view-on-view dependencies (`pg_depend`) and the views each Custom View's SQL names, and includes any that aren't shipped with IntuiMetra, in an order that installs cleanly. Import reports a missing `core` table or column before installing anything.
  - **Packaged views are locked where they land:** the server-side import creates them as the setup owner, not as `intuimetra_author`, so the receiving site can't replace or drop them from Central or an AI agent (§7.1a). Only a newer version of the package changes them.
  - **Exporting (decided 2026-12-20, closes O-M18):** an export takes `ud_` views, and the Custom Views to go with them are highlighted (selected) for export. A selected Custom View brings the `ud_` views its SQL uses, and a view-only export takes chosen `ud_` views on their own.
  - **Names stay as they are,** so the Custom Views' SQL needs no rewriting. A head office `ud_` view keeps its name at the sites, but Explore's dropdown lists only `ud_` views owned by `intuimetra_author`, so the packaged copy is locked and doesn't show there. A clash with a site's own view of the same name gets the same keep / take / keep-both choice as Custom Views.
  - **Identity:** each view records its author (IntuiForge, a partner, head office, the customer, or an AI agent) and the package version that installed it, as Custom Views do.
  - **Never replaces a shipped view:** a package view with the name of a view IntuiMetra ships is refused.
- **Superseded in part by M49 (§5.6a, 2026-12-21):** packaged views and Custom Views are user defined (`ud_`) and editable where they land; they're no longer locked. Export takes everything `ud_`.
- **Built 2026-12-21 (spike):**
  - **The file:** a `.impkg` zip (`PackageFile`): `manifest.json` (format, a package id that stays the same across versions, name, version such as 1.2.3, author and kind (IntuiForge, partner, head office, customer), description, the items), then `views/ud_x.sql` (the view's SELECT, every name schema-qualified) and `custom-views/UD_X.xml` or `.json` (Explore SQL and grid layout). Views are listed first, in install order. Limits: 20 MB, 500 items. No signing (O-M12 stays open).
  - **Export** (Central → **Packages** → Export): lists the site's `UD_` Custom Views and `ud_` views. A chosen Custom View brings the `ud_` views its XML or SQL names, and a view brings the views it reads (`pg_depend`), shown as *included*. Each item carries its read-only setting, which can be changed for the export. Every export is recorded (`metra.package_export`), so choosing an earlier package fills in its name, items and the next version; a version must be newer than the last export and than any installed version of the same package.
  - **Install** (Packages → Install, choose a file): a preview first, changing nothing. Each item is **new**, **unchanged here** (installed by this package and not changed since: replaced, without asking, read-only items included), **installed already**, **changed here** since the package installed it, or **this site's own** (same name, not from this package). The last two default to *keep this site's*; the choice is *take the package's* or, for Custom Views only, *keep both* (the package's gets a new `UD_` code and "(version)" in its name). Views get keep or take only: a second copy under another name would break the package's Custom Views, which name it. An older version than the one installed gets a warning.
  - **Checked before installing:** the views that would install are created, in order, in one transaction as the author login, then rolled back, so a missing `core` table or column, or a view reading a missing view, is reported and nothing is installed. Explore SQL is run with LIMIT 0 in that transaction; dashboard XML is checked as Edit XML checks it. A view whose columns change is dropped and created; if other views read it, that's allowed only when the package recreates all of them, otherwise it's refused, naming them.
  - **Owners:** the site chooses who sees new Custom Views (one owner, or none). With none, dashboards are published and Explore views (which can read any `core` table) belong to the user installing. Owners of items being replaced stay as they are.
  - **Records:** `metra.package_install` (each package and the version installed), `metra.package_item` (which package and version installed each item, and a hash of it as installed, which is how "changed here" is known), `metra.package_log` (each install's result). Read-only changes made by an install go in `metra.read_only_change` as "(package)". The **Installed** tab lists them.
  - **Read-only items:** the event triggers let the install replace a read-only view (`SET LOCAL intuimetra.package_install`); read-only guards against accidents, not against someone determined.
  - **The drop folder (import without Central):** `C:\ProgramData\IF\IntuiMetra\Packages\Import` (`IntuiMetra:PackageDropFolder`), checked at start and every minute. With nobody to ask it takes the defaults: anything changed here or the site's own is kept and reported. New Explore views belong to the first active administrator. An older version than the one installed is refused. Each file moves to `Installed` or `Failed` beside it, with a `.log.txt`. It needs no Central licence.
  - **Not one transaction:** the views are installed first, then the Custom Views and records. If the second part fails, the views stay (re-installing finishes it).
  - **Server:** `PackageService`, `PackageApi` (`/api/packages`: exportable, export, preview, install, installed; signed-in designers on the admin port, both PortGate lists), `PackageDropFolder`. Central: a **Packages** button on the status bar opens the page `/packages`.
  - **Tested** with throwaway items: export with dependencies; install on a site without them (owners as above); re-import of the same version; a newer version over a local edit (kept) and over a read-only view (replaced); take, and keep both; an older version (warning in Central, refused by the drop folder); a missing column (refused, nothing installed); a column change with a reader outside the package (refused) and inside it (dropped and recreated); the drop folder with a good, an old and a broken file; the Central page (preview, choices, install, Installed, Export with the earlier package filled in).
  - **Not built:** owners, captions, automation jobs and agent requirements travel with a package; uninstalling a package; checking a kept Custom View still works with views the package changed (dashboard XML is checked for form, not against the data); signing (O-M12).

### 5.6a User defined and IntuiMetra's own (M49, decided 2026-12-21)

**Decided (Jeff, 2026-12-21):** the `ud_` (user defined) prefix marks everything that isn't IntuiMetra's own, for **Custom Views as well as `report` views**. It says what Central may edit and what an export takes.

- **Two kinds, told apart by the prefix:**

  | | IntuiMetra's own | User defined (`ud_`) |
  |---|---|---|
  | What | Custom Views and `report` views the IntuiMetra product ships (installer, setup, product updates) | Everything else: made at the site, by an AI agent, or contracted (IntuiForge's paid customisation, a business partner, head office) and delivered as a package |
  | In Central | Read-only: open, run, copy (Save as gives a `ud_` copy) | Editable and deletable |
  | Export | Never (every site has it) | Yes |

- **Contracted content is user defined too.** It arrives in a package as `ud_` and can be edited at the site, like the customer's own. **The onus is on the user not to edit anything custom.** A package update over a local change still shows the keep / take / keep-both choice (§5.6), so a local edit is never silently lost.
- **The prefix is added transparently** and left off wherever names are shown: the user names a view *Sales by week* and it's saved as `ud_sales_by_week` (a `report` view) or with a `ud_…` code (a Custom View). Titles, captions and the selector show the name without it.
- **The code and the link carry the prefix,** so a Custom View's kind is known from its code alone. Custom View codes are upper case: `UD_SALES_BY_WEEK`, link `/view/UD_SALES_BY_WEEK`.
- **No clash with a product update:** IntuiMetra never ships a `ud_` name, so a later version can't collide with anything a site made or bought. Import refuses a package item whose name lacks `ud_`.
- **Enforced by the server, not only hidden in Central:** the designer and management APIs refuse saving, deleting, Edit XML and replacing a Custom View whose code lacks `ud_`. `report` views IntuiMetra ships are owned by the setup login, so the author can't replace or drop them (§7.1a).
- **Export (replaces the `ud_`-view rule in §5.6):** an export offers every `ud_` Custom View and `ud_` view. Choosing a Custom View brings the `ud_` views its SQL uses; a view-only export takes chosen `ud_` views on their own.
- **Partner content (O-M12):** partners can't lock their content at a customer's site under M49. What's left open is the package format, signing, and whether a site may re-export a partner's content.
- **A read-only toggle for user defined items (Jeff, 2026-12-21):** any `ud_` Custom View or `ud_` view can be set read-only in Central, and set back. This guards against accidental changes, e.g. a paid addition is locked down, and unlocked when a bug fix is needed, without re-importing the correct version. Unlocking and fixing becomes support maintenance.
  - **While read-only** it behaves like IntuiMetra's own: open, run and copy only. It stays `ud_`, so it's still exported, and the export carries the setting.
  - **A package can deliver its items read-only.** A newer version of the package replaces a read-only item without the keep / take / keep-both question, because nobody can have changed it locally.
  - **A designer setting (Jeff, 2026-12-21):** users with designer access (designers and administrators) switch it, in the item's Settings in Central. Each change is logged (who, when, locked or unlocked).
  - **Enforced by the database for views too, recommended:** the author login's event trigger checks the setting and refuses `CREATE OR REPLACE` or `DROP` of a read-only view, so an AI agent or a tech in pgAdmin is stopped as well as Central.
  - Stored as `read_only` on `metra.custom_view` and on `metra.ud_view`; every change goes in `metra.read_only_change` (item, on or off, the signed-in user, when).
  - **Built 2026-12-21:**
    - **Custom Views:** *Read-only* in the designer's Settings (user defined views only). While set, the bar is Save as…, Open and *Read-only* (Settings), as for IntuiMetra's own, and the name and category are greyed out; unticking allows a rename in the same save. Changing it with unsaved design changes is refused. In Explore, a *Read-only* button beside Delete does the same for the open Explore view. Manage views' Delete is disabled.
    - **Views:** a *Read-only* button beside My views; a read-only view shows "(read-only)" there, its SQL still opens and runs, and Save view and Delete view are disabled. Save as view… under a new name works.
    - **Server:** `CustomViewInfo.IsEditable` (user defined and not read-only); `CustomViewStore` refuses saving, deleting and renaming (`LockedViewException`, 403). `ExploreService` refuses replacing and dropping a read-only view; `PUT /api/explore/views/{name}/readonly`; Custom Views through `PUT /api/manage/views/{code}/settings` with `readOnly`.
    - **Database:** two event triggers on the author login (`ddl_command_end` for CREATE VIEW and COMMENT, `sql_drop` for DROP VIEW, SECURITY DEFINER because the author can't read `metra`) refuse changing a read-only view, so an AI agent or pgAdmin is stopped too. Other logins (setup, support as postgres) aren't.
    - **Tested** in Central and as the author in psql: set and unset in Settings (bar, greyed name, rename on unset, refusals of XML, delete and rename while set, the log with the user); Explore's two buttons and their refusals; the database refusing replace, comment and drop, and allowing them again once unset.
    - **Packages delivering items read-only:** built with packages (§5.6).
- **Working on a view in Explore (Jeff, 2026-12-21):** a `report` view is worked on in Explore: its SQL is brought into the editor, run and changed there.
  - **`ud_` views:** **Save view** replaces it, after asking first (built 2026-12-21: Cancel leaves it unchanged); **Save as view…** saves under a new name, and asks before replacing a different `ud_` view of that name. The server never replaces a view unless asked to (`replace`), AI agents included.
  - **IntuiMetra's own (bundled) views:** Save view isn't available, and the SQL isn't opened directly (Jeff, 2026-12-21). (A read-only `ud_` view still opens its SQL in My views; only Save view and Delete view are off.) **Save as my view…** copies it to a `ud_` view first; the copy's SQL then opens in the editor to work on. Built 2026-12-21 for bundled views: right-click a reporting view in Explore's list (the site's own offer *Open in My views*). The copy keeps the view's description; the definition is read with every name schema-qualified.
- **Owners and refresh of IntuiMetra's own Custom Views stay the site's choice (decided, Jeff 2026-12-21; built):** they say who sees the view and when it refreshes, not what it is. Its name and category can't be changed.
- **Custom Views, built 2026-12-21:**
  - **Codes:** every Custom View made in Central gets `UD_` + its name (`MakeCode`): new views, designer Save as, Explore views. `CustomViewInfo.IsUserDefined` is true for a `UD_` code.
  - **Server:** `CustomViewStore` refuses saving dashboard XML or Explore SQL over IntuiMetra's own, deleting it, and changing its name or category (`BundledViewException`, 403 with the reason from `/api/manage` and `/api/explore`). Owners and refresh are accepted.
  - **Designer:** for IntuiMetra's own, the bar has Save as…, Open and Settings only (no Save, Delete or Edit XML). Ctrl+S explains that it can't be saved over. Settings greys out the name and category. Leaving with changes offers Save as… or Discard, instead of DevExpress's save prompt.
  - **Explore:** Save and Delete are disabled for IntuiMetra's own Explore views; Save as… works.
  - **Manage views (Central):** Delete is disabled for IntuiMetra's own.
  - **The dev database's two dashboards were made here,** so they were renamed `UD_SALES_BY_STORE` and `UD_BRAND_SALES_WITH_STORE_CHART` (a one-off, not in `spike_setup.sql`); their old links no longer work.
  - **Tested** in Central with a temporary IntuiMetra dashboard and Explore view: refusals from the APIs; owners change accepted; the designer's bar, Ctrl+S, Settings, Save as (gave a `UD_` copy with the full bar) and leaving with changes (Cancel stays, Discard leaves, nothing saved); Explore's buttons. Manage views' disabled Delete wasn't clicked through.
  - **Not built:** import creating `ud_` views as `intuimetra_author` (packages aren't built).

### 5.7 Themes, custom CSS and the loading image (M38, 2026-12-19)

**Jeff:** Central's options should include themes and CSS for the viewer and the designer. **Recommended:**
- **An *Options* window in Central** holds the site's appearance settings, stored on the server (in `metra`) so every browser and every Central PC gets them. Central has no options window yet.
- **A theme each for the viewer and the designer,** set separately: a designer may prefer a light theme while a wall screen runs dark.
  - DevExpress 25.2.5 ships the dashboard in its generic themes (light, dark, carmine, darkmoon, darkviolet, greenmist and softblue, each normal and compact) and in Material (blue, lime, orange, purple and teal, light and dark, compact only): 24 choices. DevExtreme's high-contrast theme has no dashboard style sheet, and the light-blue and dark-blue custom themes have no DevExtreme one, so they aren't offered. The server offers a theme only when all three of its files are installed, so a DevExpress update needs no code change. Each choice loads three matching files: DevExtreme (`dx.*.css`), analytics (`dx-analytics.*.css`) and dashboard (`dx-dashboard.*.css`).
  - The server writes the chosen theme's links into the page, so there is no theme flash on load.
- **A user may override the theme** for themselves (stored per user). The site's choice is the default.
- **Custom CSS:** a site stylesheet, edited in Central's Options and served by the server after DevExpress's files, so it can restyle anything: fonts, the top bar, item captions, the site's colours.
  - There's one for the viewer and one for the designer, since the designer's ribbon and dialogs are ours too.
  - Only administrators can edit it. CSS can hide or rearrange things, but it can't run code or reach data.
  - It's a specialist tool, like Edit XML (§4.7), with a preview and a *Reset to standard* button.
- **The loading image (Jeff, 2026-12-19):** a site can replace the spinning IntuiMetra mark with its own image, such as its company logo turning, which encourages people to see the product as theirs. Options take a GIF, PNG or WebP of up to 1 MB; when it's blank, the IntuiMetra spinner is used. SVG is refused, because an SVG opened on its own runs script on the server's site.
- **IntuiMetra's own parts follow the theme:** the top bar, play button, "Updated" label, Settings and XML dialogs use CSS variables set per theme, so a dark theme isn't left with a light top bar.
- **Not the same as a dashboard's colours.** Chart palettes and colour schemes are saved in each dashboard's XML by its designer; the theme is the frame around them. A package (§5.6) can carry a recommended theme but doesn't change the site's.
- **Spike: built 2026-12-19.**
  - `metra.app_setting` (key/value: `viewer.theme`, `designer.theme`, `viewer.css`, `designer.css`; a missing row is the standard) and `metra.app_asset` (the loading image).
  - The page head writes the chosen theme's links and `html[data-im-tone=light|dark]`; `theme.css` holds IntuiMetra's colours as variables with a dark set. The site CSS is `/appearance/{viewer|designer}.css?v=…`, linked last; the loading image is `/appearance/spinner?v=…`.
  - Central: *Options…* on the main window. A tab each for the viewer and designer (theme, custom CSS, *Reset to standard*), and *Loading image* (*Choose image…*, *Use the IntuiMetra spinner*), with a live preview of the draft (`?theme=` plus the draft CSS put into the page). Save applies them for everyone; pages opened from then on use them.
  - Not built: the per-user theme, which needs sign-in (§7.3).

### 5.8 Central starts at the viewer; a status bar; Options as sections (M39, 2026-12-19)

**Jeff:** Central starts at the web viewer, so Central and the browser work the same way. A status bar holds settings, user change, the default printer and, later, an automation option. Options want something more modern than tabs. DevExpress's dashboard demo (`DevExpress Demos 25.2\Components\Dashboard\CS\AspNetCoreDashboard`) was checked for ideas. **Recommended:**
- **Central opens on the viewer page,** the same page a browser shows, with the same selector. The page itself only adds automatic refresh when it's in Central (M36).
- **Design lives in Central, not on the viewer page (Jeff, 2026-12-19).** Design is an option Central shows, not a button on the viewer's top bar. The viewer page is what every user sees, so it carries no design control at all, not even a hidden one (M9). Central's own window, around the page, holds the Central-only options:
  - **Design**: opens the designer for the view shown in the page (Central reads which view that is from the page);
  - **Manage views**: the Custom View list (New, Delete, owners at a glance); the designer's Open covers day-to-day use;
  - **Options** (below).
  - These sit in a slim Central toolbar or in Central's part of the status bar, drawn by Central, not by the page.
- **A status bar along the bottom,** slim like an editor's, the same in Central and the browser:
  - *left:* the signed-in user (click: change user or sign out, after sign-in, §7.3), and the site;
  - *middle:* the view's state: "Updated 21:30", with the live dot when it refreshes automatically;
  - *right:*
    - **Desktop / Mobile:** a toggle for DevExpress's phone layout, like the demo's buttons, so a designer can check how a view looks on a phone; phones pick Mobile on their own;
    - the theme (a personal choice, as in the demo's palette button, after sign-in) and personal settings;
    - later *Auto* (below);
    - **an info icon** for About (below).
  - The "Updated" label moves there from the top bar, which keeps only the brand, the selector and ▶.
- **Auto runs the view as automation (Jeff, 2026-12-19).** What a Custom View does when it runs automatically is part of the view, set in its Settings and saved with it (M12, M29): its pre- and post-process steps, refresh, printing, file outputs and maps. *Auto* in the status bar runs the shown view that way, here and now, instead of interactively; a view with no automation settings just runs.
  - **Kiosk mode is one of those settings, not a separate mode:** full screen without the selector, refresh automatically (M36), and optionally move on to the next view of an automation job after a set time, so a wall screen cycles through its views.
  - So the same definition serves a scheduled job on a server, a person pressing *Auto*, and a kiosk.
- **Printing (Jeff, 2026-12-19): no printer selection in IntuiMetra.** People print the exported PDF from the browser's PDF viewer and choose the printer in its print dialog, in a browser and in Central alike (WebView2 has the same PDF viewer).
  - **Built 2026-12-23 (M58): the print icon in the viewer's status bar,** beside About. It prints the whole dashboard as it is on screen (filters, selections, drill-down, sorting): the PDF opens in its own tab, or its own window in Central, with the PDF viewer's print button. Where the browser blocks new tabs, the PDF is downloaded instead. It is off in Mobile layout, where DevExpress prints only the title; switch to Desktop to print. Each element still has its own *Export To* menu.
    - **A view that is one grid or pivot** (filter elements aside) is printed as that element: every row, over as many pages as it takes. DevExpress's whole-dashboard PDF copies the screen, so it stops at the rows showing (31 of 78 on a stock list). Scheduled PDFs do the same; with no screen to measure, a grid of more than five columns, or a pivot, is landscape.
    - **With several elements** the page is still as on screen. When a grid has rows that don't print, a line under the footer says so and points to the grid's own *Export To*. Only the browser knows this (it sends `rowsLeftOut` with the export), so scheduled PDFs of such views have no note.
  - **DevExpress's web dashboard has no print command of its own** (checked in DevExpress's demo, 2026-12-19): the dashboard and each item have *Export To* with PDF, Image and Excel. Exporting to PDF opens it in the browser's PDF viewer, whose print button prints it (confirmed with Firefox).
  - **DevExpress's *Export To PDF* dialog** has: file name, page layout (portrait, landscape, auto), paper size, show title and the title, size mode (none, stretch, zoom), whether to include filters and parameters, and where the dashboard state goes (e.g. below).
  - **IntuiMetra sets that dialog's defaults from the Custom View (Jeff, 2026-12-19):** paper size (A4 here, not DevExpress's default of Letter), page layout and size mode are saved in the Custom View, set in its Settings, so every export of it starts the same way and automation prints the same way (M12). DevExpress's client exposes its PDF export options for this.
    - **Built 2026-12-23, the same for every view until M56's settings** (`pdf-output.js`, used by the viewer and the designer): A4. The user can still change everything in the dialog.
    - **Orientation is chosen for the element.** A grid or pivot is portrait when its columns fit at the printed text size, otherwise landscape; a grid too wide even for that is squeezed to the page width. Cards print as arranged on screen, landscape when wide. Pies and gauges are portrait. DevExpress turns the page itself for charts, maps and whole dashboards, and fits a whole dashboard to one page.
    - **Filters:** an element's PDF lists the filters it was made with, by name ("Brand: …"). A whole dashboard lists them only when one was made by clicking a grid row or chart, because filter elements already print with their value and the list takes a page of its own.
    - **The user's column sorting and column filters are kept,** in PDF and Excel: DevExpress's browser code sends them with the export and its server applies them. (The testbed called the server exporter directly, which skips that, so PDF sorting looked impossible there.) So a viewer's export must always go through DevExpress's own request.
    - **DevExpress 25.2.12 fault, worked round:** the dialog's paper *Size* did nothing and every PDF was Letter. The browser sends `PaperKind`, the server reads `PaperKindId`; we send both. Check it again with each DevExpress update.
  - **Automation prints unattended** to the printer stored in the Custom View (§5.4), set in its automation settings, not by the person viewing. Automation is only in Central and Central runs it (§5.2), so it isn't limited to the browser's PDF viewer: it prints the export straight to that printer.
  - **Headers, footers and page numbers need custom programming (Jeff, 2026-12-19).** DevExpress's PDF export has a title but no page headers, footers or page numbers. The route is the server's export hook, `CustomExport` on the dashboard configurator, which hands over the report before it becomes a PDF.
    - **Built 2026-12-23: the standard footer on every PDF** (`PdfOutput.cs`, on both configurators, so menu exports, the print icon and scheduled jobs all get it): view name left, date and time printed centre, page *n* of *m* right. It goes in the page's bottom margin, so DevExpress's own content isn't touched. The time is the server's, with the month as a word. Images and Excel files have no footer. Headers, the other fields and per-view choices come with M56.
    - **What they can show:** page *n* of *m*, the date and time of printing, the Custom View's name, the "data as at" time, the site, the user, and fixed text (e.g. "Confidential"), each placed left, centre or right in the header or footer.
    - **Saved in the Custom View** with its other export settings, with a site default (e.g. footer: view name left, printed date and time centre, page *n* of *m* right) for views that set none.
    - The same headers and footers apply to automation's printing and PDF file outputs (§6.6).
- **About and licences (the info icon):** the product, version, server, and the licence details: for **IntuiMetra** and **IntuiMetra Central** (§8.1) each, the licence ID, status, expiry, seats in use and quantity, read from the Licence Server on the fixed server.
  - **Applying licences belongs here too, in Central only:** *Apply licence…* activates or updates the IntuiMetra or IntuiMetra Central licence in the fixed server's Licence Server (one activation each, §8.3) and shows the result. Browsers show the details read-only, with no apply option, the same rule as Design (M9).
  - This makes About the one place to see and fix licensing, e.g. when every seat is in use.
- **Options as sections instead of tabs:** a settings page with a section list on the left (*Appearance: Viewer, Designer, Loading image*; later *Printing*, *Automation*, *Users*, *Database* (M42)) and the settings on the right, as in Windows Settings and the demo's dashboard list.
  - Built as a web page in Central, like the designer, so it follows the theme, uses DevExtreme's controls and the Ace editor (already loaded) for CSS with syntax highlighting, and keeps the live preview. It replaces the WinForms Options window from the M38 spike.
- **Other ideas from the demo:**
  - **The mobile layout:** DevExpress's viewer has a phone layout (the demo's *Desktop / Mobile*). Worth turning on for phones in the browser.
  - **Custom items:** the demo adds a D3 funnel, an online map and a web-page item as custom dashboard items, a route for any gap found in the FQ360 feature check (§3.1).
  - Its Save As extension and theme chooser match what IntuiMetra already does.
- **Spike: built 2026-12-19.**
  - **Viewer status bar** (browser and Central): "Not signed in" and the server's name on the left; "Updated hh:mm" in the middle; on the right *Desktop / Mobile* and the info icon. Mobile sets DevExpress's `mobileLayoutEnabled` to *Always* and, on a wide screen, shows the dashboard at phone width; Desktop sets *Never*; the choice is kept in the browser.
  - **About** (`/api/about`): version, server, database (name and host only) and DevExpress version, and a card each for the IntuiMetra and IntuiMetra Central licences, which say "Not checked" until the Licence Server connection is built.
  - **Central opens on the viewer** (`CentralForm`). Central injects its own script (`Shell\central-shell.js`, embedded in Central), which adds *Design*, *Manage views* and *Options* to the status bar and *Apply licence…* to About, and turns on automatic refresh. The viewer page has none of them; a browser shows none. Design opens the designer for the view shown (`window.intuiMetra.current()`); the viewer reloads when the designer, Manage views or Options closes.
  - **Manage views** is the former main list. **Options** is a web page (`/options`) in a Central window: sections on the left (*Appearance: Viewer, Designer, Loading image*; *Printing, Automation, Users* shown as later), the Ace editor for CSS, and a live preview: theme changes reload it with `?theme=`, CSS shows as you type. It replaces the M38 WinForms Options window.
  - Not built: sign-in and the user menu, the personal theme, *Auto*, Apply licence (it says the Licence Server connection isn't built yet), the admin port (§7.2).

### 5.9 Buying and replenishment add-on (M52, Jeff 2026-12-21; decided, not built)

**Jeff:** planning, open-to-buy and purchase order production sound like an add-on module for Central; replenishment in general, since that includes warehouse supply to stores; treat purchase orders to suppliers as different from replenishment from the warehouse; designed to assist the process, not provide everything necessary, which is still an ERP job; Retail Pro (8, 9, Prism) has auto min/max, so IntuiMetra only works with min/max ordering and replenishment. Written up in the product proposal's first draft (`Source/IntuiMetra/Documentation`, §24).

- **A licensed Central add-on that proposes; a person approves; the retail system (or ERP) keeps the documents.** IntuiMetra never becomes a second place where orders live. It writes to its own schema with its own login (plans, proposals, policies); the reporting logins stay read-only.
- **Min/max is the basis.** Retail Pro sets minimums and maximums (its auto min/max calculates them); IntuiMetra reads them (`core.stock_position.min_qty`/`max_qty`), orders and replenishes against them, and flags ones that look wrong. It doesn't calculate them.
- **Two separate functions, plus optional planning:**
  - **Warehouse and store replenishment** (stock the business owns): store needs from the warehouse, new-season distribution with a reserve held back to follow sell-through, store-to-store rebalancing, shortfalls shared by a stated rule. Output: a Retail Pro **transfer order** from the warehouse listing the stores; Retail Pro sends it to those stores, and fulfilment and receiving stay in Retail Pro.
  - **Supplier purchasing:** suggested orders from min/max against on hand and on order, rounded to pack sizes, with lead time; new-season orders whose store shares are the PO's allocations, on a drop-ship PO (delivered to the stores) or a marked-for PO (delivered to the warehouse; Retail Pro then carries the marked-for allocations into the transfer order and its picking/packing slips); an ordering policy per supplier (stores or head office raise, consolidated or not, who approves). Output: a draft **purchase order** in Retail Pro.
  - **Planning and open-to-buy (optional):** plans by month, department and store with re-forecasts; an order counts against its destination store's budget even when delivered to the warehouse. Plain sales targets stay in core Central (Business Pulse needs them everywhere).
- **Setups:** single store (supplier orders only); small group (plus rebalancing); mid-range with the warehouse as a Retail Pro location (transfer orders, two-stage: gains most); ERP or third-party warehouse (store replenishment is a PO to the warehouse as a vendor; needs that warehouse's available stock from an agent; supplier buying is the ERP's).
- **Left to an ERP:** supplier invoices and matching, warehouse operations (picking, put-away, labour, carriers), landed cost and inter-company pricing, EDI, min/max calculation in the first version (see the future addition), statistical forecasting and supply-chain optimisation.
- **Future addition (Jeff 2026-12-21): AI sets min/max at the IntuiMetra end, fully automatically,** because implementing Retail Pro's auto min/max still takes work setting its rules (Jeff once worked with a POS company that predicted sales rather than using min/max). **Recommended:** forecast sales per product and store, then derive the levels: min = lead-time sales + safety stock for a chosen service level; max = min + one order cycle, never below presentation stock. Write them back to Retail Pro so its own min/max ordering carries on. Out-of-stock days (from daily snapshots, held) aren't read as zero demand; slow sizes forecast at style level and split by size curve; new products borrow from similar ones; seasons, promotions and events adjust; short-life seasonal ranges stay with distribution and reserve. Automatic within bounds, larger changes and low-confidence ones to a buyer; every run measured against actual sales and its effect on stock, stockouts and sell-through. "AI" = forecasting models on the retailer's history, run nightly by the server; a language model explains the levels and takes rules in plain words, it doesn't produce the numbers. Supersedes "doesn't calculate them" above once built; needs a min/max write-back output agent.
- **Data:** held — warehouses as locations, min/max, orders on suppliers or other locations with dates, transfers with order links, ETA and verification, lead times, costs, sizes, seasons, and (D83, built 2026-12-21) the store allocations under each PO and TO line with the Retail Pro PO/TO types, header stores and approval (every item has allocations summing to its qty, even for a single store; drop ship and marked for are PO types on the header; Retail Pro's single/multi is subsidiaries; multi-store comes from the allocations; `report.order_rows` has ALLOCATION rows). Needed — pack sizes and order minimums, store delivery days, picking/packing slips linked to their TO (marked-for allocations flow into the TO and then the slips), a vendor flag for warehouses (so supplier dashboards leave them out and their orders count as replenishment), ordering policies, plans, external warehouse availability, and output agents for transfer orders and purchase orders.

### 5.10 Exception dashboards by email (M53, Jeff 2026-12-21; noted, not built)

**Jeff:** automated dashboards that show an issue are sent by email, and not sent when the data isn't anomalous. It's related to alerts, but it tells the right people that the *data* is anomalous; it isn't an IntuiPortal alert.

- **Not the IntuiPortal alert route.** Alerts to IntuiPortal (M40, §8) are about the system: a missed or failed run, a licence problem. They go to IntuiForge and the site's support contact. Exception dashboards are about the business (for example sales down, a stock anomaly, an order overdue) and go to the retailer's own people by email. The two share no recipients and no routing.
- **Built on automation (M40) and steps (M29), not a new mechanism.** **Recommended:** a job gets a *send only if* condition: the job runs on schedule, and the server evaluates the view's condition first. If nothing is anomalous, nothing is sent, and the run log records *ran, nothing to report*. That way a quiet run is still visible, and isn't mistaken for a job that never ran.
- **The condition belongs to the Custom View**, so it travels in packages with the dashboard. **On an actionable view (§4.11) the condition is simply that it has rows,** so there is nothing to set up. **Recommended** for other dashboards: a check query (a count of the exception rows, under the same M50 scope as the recipient) or a threshold on a dashboard measure. Start with rules a person sets (below target by N%, negative on hand, overdue by N days). Detecting anomalies from the retailer's own history can come later, alongside the forecasting in M52's future addition.
- **The appropriate people:** recipients come from IntuiMetra users and their scope (M50). Each store manager gets only their own stores' exceptions, and a store with nothing anomalous sends nothing, so one job can serve all stores. Head office gets the whole picture. Email goes through Central's delivery (Outlook or Microsoft 365, §5.2).
- **Mail lists (Jeff):** the data can also go to a mail list. **Recommended:** a list is a named set of addresses, which can include people who don't use IntuiMetra. They have no scope of their own, so the list carries one (its stores, or all), chosen when it is made.
- **The email carries the result, not just a notice:** a short summary in the body (what is anomalous, where, by how much) plus the dashboard as PDF and/or a link to the view (§5.4 links).
- **Budget targets are the prime example, and it works both ways (Jeff 2026-12-21): good news as well as bad.** A target has a lower bound (a *condition not met*: sales below target) and can have an upper one (for example more than 5% over target). Below the lower bound sends a *bad news* email; above the upper bound sends a *good news* email; between the two, nothing is sent. **Recommended:**
  - The bounds are set per target, as percentages of the target (for example below 95%, above 105%), with a default for the whole business. Each direction can be turned on or off, and each has its own recipients and wording, so a store team might only get the good news while the area manager gets both.
  - Targets come from Central's sales targets (M52 keeps plain sales targets in core Central, because Business Pulse needs them everywhere), compared by store, by day, week or month to date, and against the pace to date as well as the full-period target, so that a month running behind shows up in week two rather than at month end.
  - The same evaluation feeds both emails, so the good and bad news can't contradict each other. Measures other than sales (margin, units, average sale) use the same bounds when they have targets.
- **Regular summaries too (Jeff, 2026-12-22):** a weekly dead stock or staff summary is sent on schedule whatever it holds, while passing a limit is sent at once. The kinds are in §4.11; the rule below is for alerts.
- **Repeats (decided, Jeff 2026-12-22): an email is sent only when there are new rows.** An exception that is merely still there doesn't send another. **Built as M67 (§5.2),** kept per task and not per recipient. **Details:**
  - The new rows, then a count of those *still open* (`{before}`).
  - Each row has a stable key (store and item, or the document), and the keys from the last run are kept per job and recipient. A row that was cleared and comes back counts as new.
  - The keys are kept only once the email has gone, so a failed send is tried again rather than lost.
  - The run log records *ran, nothing new* with the number still open.
  - A reminder of what is still open isn't included. It could be an option later.

### 5.11 Data feeds (M55, Jeff 2026-12-22; not built)

**Jeff:** the old system already feeds marketing and customer systems, and connects to SAP. In effect a feed is a scheduled report sent to a specified destination. **In use today:** text, Excel, JSON and XML files, sent by email and FTP. No APIs yet.

**Recommended: one kind of job for summaries, alerts and feeds.** Only the answers differ:

| | Regular summary (§4.11) | Alert (§5.10) | Feed |
|---|---|---|---|
| What | Dashboard or canned query | Canned query | Canned query, or a map for a fixed layout |
| When | Schedule | After each load | Schedule, or after a load |
| Send if | Always | New rows, or a limit is passed | Always, or only new and changed records |
| As | PDF, Excel | Email body, with a link | Text, Excel, JSON, XML |
| To | People | People | A system: email or FTP now, API later |

- **Two sizes of feed:**
  - **Simple:** one row per record, e.g. a customer list for marketing. The field picker (§4.10) chooses and orders the fields, then a format and a destination. No map, so an unskilled user could set one up.
  - **Mapped:** the receiver dictates the layout, e.g. SAP. It uses the four output layers, custom steps and sent log (§6.3–6.7), and is built by IntuiForge or a partner.
- **Column names are the dashboard's own (Jeff).** The default captions only save typing; the captions are saved in the dashboard or feed, which is what keeps a file's column names fixed. So translating captions at load (§4.8, O-M23) must never touch a feed.
- **No surprises for the receiver:** the setting for no records is explicit (an empty file with headings, or no file), and dates, numbers, separators and encoding are set in the feed, never taken from the PC.
- **A failed feed alerts IntuiPortal (Jeff: alerts are part of the spec, and the more serious become support tickets).** A system won't notice a missing file as a person would. It goes the way IntuiMetra's other alerts go (§5.2): through IFAgent, with the severity deciding whether a ticket is opened. **Recommended:** a failure that is retried successfully is only logged; one that isn't, or a feed that never ran, is an alert; the feed's owner is told too. Business alerts such as negative stock stay with the retailer (§5.10).
- **Personal details:** a customer feed carries only the fields picked, leaves out people who haven't agreed to marketing (next point), and uses SFTP or FTPS where the receiver allows it. Plain FTP and email attachments aren't protected on the way. The run log keeps who made the feed, where it went and how many records, not the contents.
- **Marketing opt-in is checked in our SQL (Jeff).** Retail Pro has the option, and the check belongs in the view, not in each feed: the marketing view returns only customers who have opted in, so nobody can forget it. Not recorded counts as no. **To do first:** `core.customer.marketing_opt_in` exists, but no agent fills it yet.
- **APIs later:** an API is one more way to deliver (§6.3), so existing feeds keep their query and format. An API that others call to fetch data *from* IntuiMetra is a separate piece of work.

**Sending email to many people (Jeff: what if there are hundreds of users? Emails sent need counting per client, to be billed monthly).** **Recommended:**
- **The work is per result, not per person.** Users with the same data scope get the same file, so it is made once and sent to all of them: 300 users in 20 stores is 20 files.
- **A queue in the server** sends at a steady rate and retries, so a large run doesn't hold up dashboards, and a restart neither loses nor repeats an email.
- **The client's own mail comes first (Jeff, 2026-12-27).** Sending through IntuiPortal is **a future possibility, on hold**; the email step is built so either route can sit behind it. What follows is kept for then, with these points to settle:
  - Postmark's terms on sending for clients.
  - A separate Postmark server for client reports, so one client's bounces don't affect ticket and invoice emails.
  - The From address: IntuiForge's with replies to the client, or the client's own domain, which needs DNS records.
  - Attachment size: about 10 MB an email, to be checked. Larger files go by FTP or to a folder.
  - Privacy: reports pass through IntuiForge and Postmark, which keeps the content for a time. Feeds with customer details are better sent by SFTP.
  - Price: a volume charge on top of the helpdesk subscription, with an allowance included, then blocks. Alert emails aren't charged.
- **In future, email could go through an IntuiForge mail service,** which the portal's Postmark account could provide. The server hands each email to IntuiPortal, which checks the client's key, sends it and counts it.
  - **That is where the billing count belongs:** one place for all clients, and the client can't change it. The server keeps its own log too, so a query on a bill can be answered line by line.
  - **What counts (Jeff, 2026-12-22): the portal records a count for every successful email,** one per recipient. Retries and refused emails aren't counted. *To settle:* whether successful means accepted by Postmark (known at once) or delivered (needs Postmark's delivery webhook, which the portal doesn't handle yet).
  - **Recipients are the company's contacts in IntuiPortal (Jeff, 2026-12-22).** The count is kept per contact's email address and summarised monthly by company, for the invoice. **Recommended:**
    - The service sends only to a company's contacts, so a mistyped or unknown address is refused.
    - IntuiMetra adds its users and mail list addresses as contacts itself; nobody types hundreds in. They are marked *reports only*: no portal sign-in and no IntuiForge campaigns.
  - **Alerts and events are part of the helpdesk subscription (Jeff).** Not every alert is actionable, so an alert can go to contacts by email instead of opening a ticket. **Recommended:** those emails are included in the subscription and counted separately from billed report and feed emails.
  - A warning near an agreed limit, and a hard stop well above it, so a badly set-up job can't send thousands.
- **Or the client's own mail** (Microsoft 365 or SMTP). It isn't billed, and personal details don't pass through IntuiForge, but it has the client's sending limits. The server can still count it for information.
- **Emails to IntuiMetra users and mail lists only.** Sending marketing to customers stays with the marketing system the feed supplies.

**Moving the existing feeds is a project in itself, for some of them (Jeff).** They were built on RP9 data in Oracle SQL, within the limits of the old analytics framework. **Recommended:**
- **Rebuild what the receiver gets, not the old SQL.** The file is the specification; much of the old SQL may only be there to work around the framework.
- **One at a time, simplest first,** running beside the old feed until the files match for an agreed period. The old system keeps the rest going.
- **SAP last,** as it has the most rules (fixed layout, invoices that balance after rounding, §6.4).
- **Each is estimated on its own,** from a sample file, its SQL and its schedule.

- **To start:** list the feeds running now (receiver, contents, format, schedule, delivery, all or changes only). They are the test: each old file can be compared with the new one before switching over.

### 5.12 Dates: one choice for a dashboard or Explore view (M59, Jeff 2026-12-26; built)

**People choose a range by name (Last Month, This Week To Date, X Weeks Starting Y Weeks Ago, Custom Date Range…) and PostgreSQL works out the days.** The names are FQ360's.

**The functions** (`Database/date_ranges.sql`, schema `report`): `period_start`, `period_end` and `period_bounds`. In custom SQL:

```sql
WHERE business_date BETWEEN report.period_start(@DateRange, @X, @Y, @CustomStartDate, @CustomEndDate)
                        AND report.period_end  (@DateRange, @X, @Y, @CustomStartDate, @CustomEndDate)
```

- For a column with a time, use `>= period_start(…)` and `< period_end(…) + 1`.
- **A name it doesn't know is an error, not every date,** and so are a missing X or Y and custom dates that are missing or backwards. Only *Undefined Date Range* means every date.
- *This Week*, *Month*, *Quarter* and *Year To Date* are new. Weeks start on Monday for now (O-M22).

**Dashboards**
- **Five parameters, always there:** `DateRange`, `X`, `Y`, `CustomStartDate`, `CustomEndDate`. The template has them, and an older dashboard gets them when it is opened in the designer, or in the viewer if it uses them.
- **They can't be broken by accident (Jeff, 2026-12-26).** The designer won't delete the five, rename them or change their type, and a cleared range, X or Y goes back to its default. Saving a design, and opening one changed in *Edit XML*, puts back whatever is missing or wrong. A designer's own parameters aren't affected.
- **They are hidden from DevExpress's own parameter window; ours replaces it.** X and Y, and the custom dates, appear only when the range needs them, which FQ360 couldn't do. If a designer makes them visible, DevExpress's window works too, with `DateRange` as a drop-down list (Jeff, 2026-12-26).
- **Linking is automatic.** In custom SQL, write `@DateRange` and the rest; the server links them to the dashboard's parameters. In *Add element*, choose the date field in *Dates*.
- **A query that needs other dates doesn't use the parameters.** One dashboard can have both kinds.
- **Viewer:** a dates button beside ▶, shown only when the selected view uses the dates.
  - **Before running a view (Jeff, 2026-12-26):** it shows the range the view starts with. *Run* opens the view with the range chosen; *OK* keeps it until ▶ is pressed. The data is read once.
  - **While it runs:** a change redraws each element once and keeps the filters.
- **Designer:** the dates in use show in the dashboard's title bar, beside Export, when a query follows them. Click them, or *Dates* on the *Dashboard* tab, to set the range the dashboard starts with (DevExpress's Default Value). The ribbon button is off until a query follows the dates. Scheduled exports use it too.
- **PDFs** show the range above the title when the view uses the dates.

**Explore**
- The same window, from the button beside *Run*. If the SQL doesn't use the dates, *Add to the SQL* puts the condition at the cursor.
- **The range is saved with the Explore view,** in its layout, and it opens with it. It travels in packages.
- A PostgreSQL view can't take a range, so *Save as view* refuses SQL that uses one and says why.

**How it works:** `DateRanges.cs` (parameters, linking, `/api/dates`), `dates.js` (the window), and a DevExpress criteria function, `InPeriod`, for queries made in *Add element*. Today's date is part of the dashboard cache key, so *Today* moves on at midnight.

**Not built:** fiscal periods and administrators' own ranges (§4.2), the first day of the week as a setting, and range names in other languages.

### 5.13 The AI assistant (M69, Jeff 2027-01-01; proposal, not built)

**Jeff:** for designers in Central first. A licensed add-on with a monthly allowance, packaged like a managed service. It works with a provided API key first, and is designed so that ours can replace it, charged monthly by queries or by token usage.

Everything else in this section is recommended, not decided. §4.5 has the wider idea and its limits; this is the plan for building and selling it.

**First version: an *Ask* panel in Data Sets**
- The designer asks in plain words. The assistant finds the views, writes the SQL, runs it, corrects its own mistakes and puts the SQL in the box of the open tab, where Ctrl+Z undoes it, as with the query builder (§4.9a, step 5).
- It can also explain the SQL that is there, or an error, and say what the rows show.
- A person reads the result and saves it. **The assistant never saves, deletes, emails or schedules anything.**
- It shows the SQL behind every figure it gives.
- Without the add-on, or with no connection, the panel isn't there and everything else works as before. Scheduled runs never depend on it (§4.5).

**How it fits together**
- **The IntuiMetra server does the work, not the page.** The page sends the question. The server runs the conversation, answers the assistant's requests with its own code, and streams the reply back. The key and the provider's address never reach a browser.
- **We run the conversation ourselves** rather than use a provider's hosted agent, because the tools need the site's database and the same code has to work with a provided key or with our service.
- **What it can ask for** (a fixed list, each request checked by the server before it is carried out):

  | Request | What it does | Runs as |
  |---|---|---|
  | Find views | Searches view names and descriptions | the signed-in user |
  | Describe a view | Columns, types, captions, comments | the signed-in user |
  | Check SQL | Column names and types, or the error; no rows | `intuimetra_reader`, the user's stores (M50) |
  | Run SQL | The number of rows, and the first few if the site allows it | the same |
  | Propose SQL | Puts it in the open tab | the page |

- The SQL goes through the routes Data Sets already uses: one statement, read-only, time limit, row limit, the user's own stores. The assistant gets no login of its own and can't see more than the person asking.
- **Text in the data is data, not instructions.** A product description could say "ignore your rules"; the short list of requests, none of which changes anything, is what makes that harmless.

**The connection: a provided key now, our service later**

One setting, *Connection*, in Options → AI assistant (administrators only):

| | Own key (first) | IntuiForge service (later) |
|---|---|---|
| Requests go to | the AI provider | an IntuiForge address, which passes them on |
| Signs in with | the key entered here | the licence, with an `AiKey` made as the `AlertsKey` is |
| Who pays the provider | whoever owns the key | IntuiForge |
| Model and instructions | supplied with the product; the model can be changed here | chosen by the service, improved without an update |
| Limit | a monthly limit the site sets | the allowance on the licence |
| Usage that counts | the site's own record, for information | the service's record, which is the bill |

What makes the change a setting and not a rewrite:
1. **All requests leave through one class** (`AiConnection`): an address, a way of signing in, and nothing else that differs. No other code knows which is in use.
2. **Our service accepts the same messages as the provider,** streaming included, so the server sends the same request to either.
3. **The product asks for a purpose, not a model:** *write SQL*, *explain*, *design a dashboard*. A small table turns that into a model and settings: in the product for an own key, in the service for ours.
4. **Usage is recorded the same way from the first day,** in both modes, so the figures from the pilot can set the price.
5. **A conversation stays with the connection it started on.** The provider ties parts of a conversation to the account that made them, so changing the connection starts new conversations.

The key is write-only and encrypted with the server's own keys, as FTP passwords are (§5.2). *Test* sends one tiny request and shows the result. The key is never logged, exported in a package or included in a support file.

**Recording usage** (`metra.ai_usage`, one row for each question)
- When, who, the purpose, the model, the connection, how many calls it took, and how it ended (answered, stopped, failed, over the limit).
- Tokens in four counts, because each has its own price: input, written to cache, read from cache, output. The provider reports them with every reply; we never estimate them.
- An identifier for the question, sent with each call. One question may take several calls, and a retry must not be counted twice.
- **Not the question, the SQL or any rows.**
- Options shows this month's questions, tokens and approximate cost, by user.

**The IntuiForge service and the monthly charge**
- **A small service of its own, apart from IntuiPortal,** so heavy AI use can't slow the portal. It checks the licence, applies the allowance, adds the provider's key, passes the request on and records the usage. It keeps no questions or answers.
- **Charging by queries or by tokens: record both, sell credits.** Tokens are what we pay for, but a customer can't predict them. A query is easy to understand, but one may cost many times another. A credit is a fixed amount of our cost: an ordinary question uses about one, a dashboard several. Either simpler method can still be charged from the same records.
- **The allowance** is for the whole site and starts again each month. The panel shows what is left and warns at 80%. At 100% the assistant stops until the next month or a top-up; there is never a charge nobody agreed to. A question that has started is allowed to finish.
- **Not charged:** questions that failed through our fault or the provider's.
- **Billing:** at the end of the month the service gives IntuiPortal one total for each licence, for the add-on and any top-ups. Sending the same month twice changes nothing. Our totals are compared with the provider's own usage report before invoices go out.
- **If the service can't be reached,** the panel says so. It doesn't quietly fall back to an own key.
- **The licence:** the add-on is a setting on the Central licence, with the allowance and the `AiKey` in its Custom Data (§8.5). It is needed with an own key too, as the customer is paying for the assistant and not only for the AI.

**What could be sold**

| | What the customer gets |
|---|---|
| **AI Assistant** | The *Ask* panel for designers, with a monthly allowance. Build this first |
| **AI Assistant Plus** | A larger allowance, dashboard items, and later questions from store managers |
| **Managed Reporting** | IntuiForge's people build and check an agreed number of dashboards, Data Sets or feeds each month, using the assistant. It needs little extra software, so it could be offered early |

**Privacy**
- **What may leave the site,** set by an administrator:
  - *Names and descriptions only* (the default): view and column names, comments, captions, the question, and SQL errors with any values removed. *Run SQL* tells the assistant how many rows there were and nothing in them. Enough to write SQL.
  - *Results too:* totals and up to 50 rows, so that it can say what they show. Columns marked as customer details are left out by the server, whatever the SQL calls them.
- What a person types is sent as typed; the panel says so.
- The provider may keep requests for a time under its own terms (30 days for the recommended model). Those terms, and ours once requests pass through us, go to the customer before the add-on is turned on.
- The server needs to reach one address on the internet, and only when the add-on is on.

**Keeping the cost down**
- The instructions and the list of views come first and never change within a conversation, so the provider's cache is used for them; cached input costs a small fraction of the normal price. No dates, user names or counts in that part.
- Views are searched, not all sent: names and one line each, with the columns only for the views it chooses.
- Totals are worked out by PostgreSQL. The assistant never adds up rows.
- Each question has a limit on calls and tokens, and a *Stop* button.
- Good answers are saved as views and Data Sets, which cost nothing to run again.

**Provider and model (recommended):** Claude, through Anthropic's own C# library, starting with Claude Opus 5.6 (`claude-opus-5-6`). One provider first: supporting several well means testing every one of them. The connection class and the purposes table are where another would go in. A cheaper model is tried for *explain* once there is a set of test questions to compare them with.

**Rough cost, to be measured and not used for a price:** a question that takes four calls, with 15,000 tokens of instructions and views and 3,000 tokens written, comes to about US$0.15 at the prices of December 2026, and less while the cache is warm.

**How we'll know it is good:** 30 to 50 real questions with known answers from the sample data, such as sales by store last month or stock with no sales. They are run again whenever the model, the instructions or the views change, comparing the rows and not the SQL.

**Order to build:**
1. The connection with an own key, *Test*, the usage record and the limits. No panel yet.
2. The *Ask* panel in Data Sets, names and descriptions only, and the test questions.
3. *Results too*, with customer details left out.
4. A pilot, with IntuiForge's own key, measuring real use.
5. The IntuiForge service, the licence settings and the monthly totals to IntuiPortal.
6. Dashboard items (§4.5).
7. Questions from store managers in the viewer. They can't check SQL, so they get answers only from supplied views and saved Data Sets.

**Settle before selling it (O-M28):** the provider's terms for reselling; the privacy terms; the price, allowance and what a credit is worth, after the pilot; whether own keys stay available once our service runs (recommended: yes, for large customers with an AI contract of their own); which columns count as customer details; and whether a month is the calendar month or runs from the licence's date.

### 5.14 Importing FlexQuery V5 custom views (M70, Jeff 2027-01-01; proposal, not built)

**Jeff:**
- Many customers still use FlexQuery V5. Study bringing their custom views into IntuiMetra before starting the AI assistant (§5.13).
- **RP9 only.** RP8 use was very limited and long ago; Prism was an interim support measure.
- **What matters is the output: the columns and data seen, not how V5 produced them.**
- Names are preserved. V5 is all grid. The minimum is a fixed import of a custom view.
- V5's captions are IntuiMetra's translations (§4.8).
- The Flexecute settings on a custom view are needed for automation in Data Sets. Outside tools such as Febooti carry on from the file.
- The first client is the most automated one, and quite corporate. A copy of their V5 data is expected in the week of 2027-01-04. IntuiMetra is to be set up on their "Citrix Unity setup", reached the same way as their stores get V5 reporting now (§8.3).

Everything else in this section is recommended, not decided. V5's code isn't reused; its behaviour is described here from its source and user guide.

**The rule: match the output, not the query.** A report has come across when these match:

| Part | Why |
|---|---|
| Column names, captions and order | People recognise the report, and outside programs may depend on the headings |
| What one row stands for | An invoice, an item, or an item per store: the same columns with other rows is another report |
| Which rows are included | Dates, filters, returns, reversals, kits |
| The figures | With or without tax, discounts, signs |
| The file, for an automated report | Format, separators, encoding, file name |

**How exact it has to be depends on the use (Jeff, 2027-01-01).** The conversion is there to assist:
- **A dashboard is a starting point.** The converted widget might not be quite right, but it can be edited in the designer like any other.
- **Integration is a direct translation:** the fields, and any grouping, carry over exactly as they are, because another program reads the result.

Recommended, from that:
- **For a dashboard, the import makes its best choice and lists what to look at** (an attribute that adds rows, a format or filter it couldn't translate). It doesn't stop to ask.
- **For a Data Set used in automation, nothing is guessed.** If a field, filter, grouping or file setting can't be carried over exactly, the import says so, and its schedule stays off until someone has compared a file with V5's.
- **A second import never overwrites edits.** It makes a new copy.

**V5's Oracle SQL isn't converted.** It reads Retail Pro's own tables, and redoes work our data agent has already done: one assembled query has 152 SELECTs and returns about 330 columns. It is assembled from snippets at run time, and V5's XML export holds no SQL at all, only the id of the source query. The SQL is used as a reference when a column's meaning isn't clear.

**About ten wide `report` views instead,** with V5's column names: sales, documents and tenders, stock movement summary, on hand, stock by date, purchase orders, vouchers and ASNs, transfers, adjustments and counts, customers. V5 5.1.1 lists 331 supplied queries, but many are one query grouped differently. How many the views cover was judged from the query names, not tested.

**Each column a client uses** (shown, filtered, sorted or grouped on) is one of:
1. **We have it:** it gets V5's name and caption.
2. **We can work it out:** it is added to the wide view.
3. **We don't load it:** it goes on the RP9 agent's list, with the number of reports that need it.
4. Columns nobody uses are left out.

The client is shown the result for each report before moving, such as "38 of 40 columns, 2 missing".

**What V5 has, and where it goes:**

| V5 | IntuiMetra |
|---|---|
| Custom view | A Custom View with one grid, and a summary chart above it where one fits (below), for viewers; a Data Set, for designers and automation |
| Visible fields in the layout | The columns selected for the grid |
| Saved filter, and the pre-filter in a wrapped query | The Data Set's or grid's filter, or the WHERE in its SQL |
| Dates on the custom view or its group | Date ranges (§5.12). No match yet: *Last Run To Now*, *Same Day X Months From Now* |
| Global caption of a field | `metra.translation`, type `column`, any view, as the default. A second V5 wording for the same field can go in as another choice |
| Caption on one custom view | Stays with that Custom View, since many V5 custom views would share one database view |
| Flexecute settings | A Data Set's task list (§5.2) |
| Automation user that owns the automated custom views, so stores don't see them (Jeff) | An *Automation* group that owns them. Data Sets are for Central only, so stores can't see those in any case |
| A group run | A schedule. Ours names one Custom View; a group needs several in one run |
| Windows login, master filter, user class | §8.3 |

- **An automated file's headings are fixed at import.** Its captions are written into the Data Set, so a later change to the caption table can't change a file another program reads (the same rule as data feeds, §5.11). Only what people see on screen follows the table.
- **One install replaces both.** Production and Citrix V5 become one IntuiMetra on the fixed server. A custom view found in both comes across once if the two are the same. If they differ, the automated one is kept as its own Data Set, so a change made for stores can't alter a file.
- **Automation needs a user that sees all stores.** A schedule runs with the data scope of whoever last saved it (§7.3c), so one saved by someone limited to some stores would send a short file without an error. The import saves them under an unrestricted user.
- **The imported layout is called *Default* (Jeff).** *Save as a new layout…* keeps a changed one beside it, so the imported one is always there to go back to. That is how Data Set layouts already work (§4.9a): the first is *Default*.
- **A layout can override any caption (Jeff).** A Data Set's layout holds what has been done to the grid, so a layout made by the import can give every column its V5 caption, over the translated default. The order is: the layout's caption, then the translation table, then the column name (built, M72, §4.8).
- **Captions can differ by V5 user class,** because a class has its own column names. The caption table has no class: one class supplies the defaults, and where another differs, its captions stay on its own Custom Views.
- **Dates inside a total** (stock as at a date, for example) can't be a plain view; those stay as SQL with date parameters.
- **Freshness:** V5 reads Retail Pro live. IntuiMetra is as current as its last load, and people must be told.

**Layouts and filters follow DevExpress's own rules (Jeff, 2027-01-01),** so they can be read by rule. A layout is the settings DevExpress's VCL grid saves. A filter that isn't a pre-filter in the SQL only filters what the grid shows, not the data behind it. Checked in 2,513 sample layout files (910 different ones):

| In the layout | In IntuiMetra |
|---|---|
| `Visible`, `Index`, `Width` | The columns, their order and width |
| `SortOrder`, `SortIndex` | The sort |
| `GroupIndex` (used in 797 files, about a third) | Row grouping in a Data Set; ordinary first columns in a dashboard grid (below) |
| Summaries: sum, average, count, minimum, maximum, in the footer or group | Totals |
| Number formats, such as `$,0.00;-$,0.00` | Our formats, from a short list of patterns |
| Conditional formatting (17 files) | By hand |

- **Hidden columns are left out.** About four in five columns in the samples are hidden: a layout lists every column of the query. A hidden column still counts if a filter, sort or group uses it.
- **Grid filters become a condition around the finished query,** never inside it: the same rows and totals, with less data sent. Check blanks and upper or lower case, which a grid and PostgreSQL can treat differently.
- **A filter stored in the layout isn't the one to use.** V5 saves one there, but the code found that loads a layout asks for the summaries only. The chosen filter is the separate one named on the custom view.
- **No file when no rows are left after filtering:** V5 counts the filtered rows.

**A grouped V5 view: two forms, one source (Jeff, 2027-01-01).** In a dashboard the grouping is done in line, in the SQL, by the group fields. A Data Set groups in the grid, as V5 did. Dashboards are a different class, and use DevExpress's own code for efficiency.

| | Dashboard | Data Set |
|---|---|---|
| Rows | One per combination of the group fields and other fields shown | Every row of the query |
| Grouping | In PostgreSQL | In the grid: group rows that open and close, and can be changed |
| Group fields | Ordinary columns, first in the grid, repeated on each row | Group rows |
| For | Seeing totals quickly | Detail, analysis, automated files |

- **DevExpress writes the grouped SQL itself (recommended: let it).** Its server mode wraps the query and sends PostgreSQL a `GROUP BY` of just the fields the widget uses, custom SQL included (tested 2026-12-22, §4.10). So the import doesn't write a grouped query: both forms use the same wide view, and only the fields differ. If the grouping were fixed in the SQL, averages would be averages of totals, and a filter on a field left out would be impossible.
- **Attribute fields stay in (Jeff, 2027-01-01).** Fields that only describe a group (a style's description, vendor or category) need no summary, so they are included as ordinary columns rather than dropped. The data shows which are safe. Sample sales by store and style, 28 rows, the total the same every time:

  | Fields added | Rows |
  |---|---|
  | Store code, description, category, vendor, brand | 28: they describe the group |
  | Employee | 33: more than one for some styles |
  | Size | 78 |
  | Invoice number | 467 of 544 lines: hardly grouped any more |

  The import counts the rows with and without each visible field. No extra rows: include it. Extra rows: leave it out of the dashboard and list it, so the person can add it in the designer. A Data Set always keeps it. This is a test on one client's data, so a field that is safe today can split a row later; the totals still hold.
- **Percentages:** a calculated field of totals, margin divided by sales. To check: that server mode accepts it.
- **Subtotals in a dashboard:** the standard grid has a grand total only. A pivot has group subtotals as standard. Extending the grid (next) is the last resort.
- **PDF and Excel then need nothing special,** because the group fields are ordinary columns.

**A summary chart above the grid (Jeff, 2027-01-01),** as in the sample *Brand Sales with store chart*. V5 had only the grid, so this is an extra. Jeff wants imported dashboards to have it; the details are recommended:
- **Columns, by the first group field, showing the report's main figure:** net sales if it is there, otherwise the first value that is added up. With no group field, the store; with no store, the date by month.
- **Same query as the grid,** so its dates and filters apply to both. Clicking a column can filter the grid, which is standard in DevExpress dashboards (to try: whether that suits people used to V5).
- **Too many columns to read** (styles, customers): the ten largest, and the title says so.
- **Left out when it wouldn't help:** no figure to add up, only one group, or a plain list. The import has a tick to leave charts out, and a chart can be deleted in the designer like any element.
- **Dashboards only.** Data Sets and their automated files stay as V5 had them.

**Extending the dashboard grid instead: possible, kept in reserve.** Row grouping isn't standard behaviour of the widget, but the full grid it is based on (DevExtreme's data grid) can do it, and can recalculate fields such as margin %. **Tried the same day** on *Sales by Store* in the running viewer, from the page only, nothing saved: grouped by brand, with the group panel, subtotals per brand, a grand total and a recalculated percentage. All worked. Nothing is built.
- **Field order (Jeff):** the group fields come first, in V5's `GroupIndex` order, then the other visible fields, then the values.
- **A widget's figures are already totals** for its combination of fields, so subtotals add those up. That is right for sums. It is wrong for averages, percentages and distinct counts, which must be recalculated from their parts. In the test, one brand's percentage was 11.01 recalculated and 11.07 as an average of its two stores.
- **So the parts travel with the grid:** margin % needs margin and sales in the grid's data, hidden if the report doesn't show them. The import marks such columns as *recalculate*, never *sum*.
- **Rows that look the same are merged.** V5 shows every row of its query; the widget combines rows whose fields all match. Sums stay right, but the row count changes. A report that needs every row needs its document line's id in the grid, hidden.
- **Apply it on every data load.** After a refresh the subtotals stayed but an added column was lost, so the settings belong in the dashboard control's own grid events (`onItemWidgetOptionsPrepared`, `onItemWidgetUpdated`), and in `UserData` in the dashboard XML (§5.1a), or a designer save loses them.
- **PDF and Excel (not tested):** the server makes these from the dashboard's own definition, so grouping added in the browser isn't expected in them. A grouped export needs its own work, or comes from a Data Set.
- **Data Sets had a related fault,** adding up unit prices and percentages. Fixed the same day: each column's total can be changed or calculated (M71, §4.9a). The import sets a V5 percentage to *Calculated* where it can tell its parts.

**Gaps to close, in order:**
1. **RP9 data:** retail prices, MISC and AUX fields, daily stock; then sales orders, price adjustments and loyalty, if used.
2. **The wide views.**
3. **Captions applied when a dashboard loads** (§4.8), and in Data Sets. **Built 2027-01-01** (M72), except in the designer.
4. **The import:** names, columns, captions, filters, dates. V5's XML export also lacks layouts, saved filter contents, captions, group dates, email lists and FTP sites, so it isn't enough by itself (O-M31).
5. **Automation:** V5's file formats (it also writes text, PDF and XLS), CSV separator, delimiter and encoding, its file name and date codes, running a group, and no file when there are no rows.
6. **Row grouping for viewers,** with the group fields in line in a dashboard grid, or a pivot where subtotals matter (below, O-M32).

**First step, before building:** work through the client's V5 data. Needed:
- their `Users` folder, `Source\RP9` folder and `FlexQuery.ini`, with the V5 version. The database connections aren't needed. **Two installs (Jeff, 2027-01-01):** the one on the production server runs the automation, and its list of custom views is close to the stores' list on Citrix.
  - **Production server first.** It is one fixed install and holds the automation, so it is the starting point.
  - **Then the Citrix install, kept apart,** for what stores have that production doesn't. One copy is enough if `UserPath` in `FlexQuery.ini` points every pool server at one shared folder; otherwise views saved on one server may be missing from the others (§8.3), and a copy from each is needed.
  - The lists are then compared, and the client says which version of a view counts where they differ;
- the Febooti or Task Scheduler jobs, with command lines and times;
- a recent output file from each automated job, and what reads it. **This matters most**;
- if they agree, their RP9 data for the same dates. Without it the columns can be matched, but not the figures;
- how the stores reach V5 (§8.3).

It is confidential (customer details, saved logins) and stays out of the repositories. The first result is a list of their automated jobs, the columns each sends, and which we have. Then one common report is proved, row by row, against V5's own output from the same RP9 database.

**When it isn't worth it:** if most of a client's views turn out to be their own SQL. Then only the wide views are built, the important reports are made by hand, and V5 runs alongside. Full V5 compatibility isn't promised.

## 6. Data agents, maps and pipelines

### 6.1 Data agents (M26, decided)

- **Each data agent lives in `Agents\{AgentName}\`**, e.g. `Agents\RP9\`, `Agents\Shopify\`. It's the same pattern as IntuiPay's `Providers\{Id}`: the shared contract ships beside the host, never as shared DLLs inside agent folders.
- **A data agent handles input and output.**
  - **Input:** extract data and store it in the analytics schema (`core`, its own source rows only) or **its own schema** where appropriate.
  - **Output:** take specific data and get it into the target system **by whatever means that system allows**.
  - Example: the RP9 agent loads RP9 data into `core` and also writes into RP9 through **ECM XML files**, as the legacy FQDMA product did. FQDMA's behaviour is rebuilt from a description, not from its code (M1).
- **External systems are inputs too (M13, decided).** Shopify data is processed into the database so a SQL data source can use it: an in-house CData-like layer, because CData's licensing is impractical.

Recommended:
- **A manifest per data agent** declares its input entities and target schemas, its output targets with the fields each expects, its settings, and which formats and delivery methods it uses.
- **Data agents run as separate processes** started by the engine, not DLLs loaded into it. The RP8 agent must be 32-bit for RDA2 COM (D5), and separate processes keep each agent's dependencies apart. Engine and agent talk through the shared contract, e.g. JSON over a pipe (D14: agents share only the contract and loader).
- **Incremental input:** each agent keeps a watermark per entity (`sync.sync_watermark`), so each run fetches only new or changed data (M43).

### 6.1a Updating from a date, and rebuilding (M43, decided 2026-12-20)

**Jeff:** a data agent should allow a modified date to start from (by default, the last replication), and also an option to rebuild, which should not be a common exercise. Builds on the datastore note's watermarks, overlap and "re-extract period X" (its `-rebuildmonth` replacement).

- **The normal update** starts each entity from its watermark: the highest modified date the last successful load committed, less a small overlap because replication can deliver late. The watermark advances only after the loader commits.
- **Update from a date:** an administrator can give a modified date to start from instead of the watermark, e.g. after a replication problem at the source. The agent re-reads changes since then and the loader merges them, so nothing is duplicated or wiped.
- **Rebuild: rare, and treated that way.**
  - **An administrator action in Central only.** It never runs on a schedule, and automation jobs can't start it.
  - **Scoped:** choose the entities and the period. A full rebuild (every entity, from the beginning) is a separate, explicit choice.
  - **Preview first:** what it will read, roughly how many rows and how long; confirmed by typing the agent's name.
  - **No truncate:** it re-reads the source and reconciles: changed rows are updated, rows the source no longer has are deleted or flagged. Reports keep working while it runs, and a failed rebuild leaves the data as it was.
  - **Stock is the exception:** a rebuild never overwrites on hand. Differences go through the audit-compliant on-hand build (datastore note, confirmed 2026-12-13), as posted movements with a document.
  - **Logged** as its own run kind (rebuild) in `sync.sync_run` (§6.7), with who, why, the scope, and rows inserted, updated and deleted; and an alert to IntuiPortal, since a rebuild is unusual.
- **Not built:** the rebuild action. The RP9 agent has the normal update and a full re-read (§6.1b).

### 6.1b The data agent contract, and the RP9 agent (O-M8, D82; built from 2026-12-22)

**The contract (version 1, `Agents\IntuiMetra.Agents.Contract`):** the loader starts the agent as a separate process and reads one JSON message per line from its standard output.
- Messages: `hello` (agent, source, versions; first), `lookup` (a default code mapping, which never replaces the site's own), `row` (entity, company, key, data; a document carries its lines, allocations or tenders inside), `end` (an entity is complete, with its watermark), `note` (something a person should know), `done` (last).
- **An agent that stops early changes nothing:** without `done` and exit code 0, the loader commits nothing.
- After 100 notes of one kind, the rest are only counted.
- The agent never sees the datastore's connection, and connection strings come from the environment, never the command line.
- Left for when they're needed: manifests, output targets, and running from Central.

**The loader (`IntuiMetra.Loader`)** works as `intui_loader`, in blocks with a maximum number of records (Jeff, 2026-12-22):
- **The whole run is staged first**, by binary COPY to a temporary table. The source is released as soon as it has been read, however long the load takes.
- **Then one block at a time**, each with one kind of record and at most 20,000 records (documents and their lines; `--block`), in one transaction. A document is never split, and its hash, lines and movements are committed together.
- **Fixed order:** slips before the vouchers that receive them, on hand last. Reversal links, ASNs that are gone, opening balances and the watermark wait for the last block.
- **An interrupted load keeps its finished blocks** (`PARTIAL` in `sync.sync_run`), and the next run finishes it. Until then reports show part of the data, so tell users before a big first load.
- A block may only touch its own documents. SQL that reads a whole table belongs in the finish section, or loading slows down as the data grows.
- `--history` sets how far back a first load goes (D87).

It uses set-based SQL (`Load.sql`). A content hash per row skips what hasn't changed; a changed document replaces its lines. Every run is in `sync.sync_run`, including failed ones, and notes are in `sync.sync_error`. A document whose store wasn't loaded stops the run instead of being dropped.

**The RP9 agent (`Agents\RP9`)** reads with Oracle's managed driver in one read-only transaction, because `reportuser` isn't strictly read-only (it can write to three `REPORT_*` scratch tables and create its own objects). It loads seasons, the chosen subsidiaries, stores (not RP9's own 250 and up), employees, vendors, DCS, customers, styles, items, receipts with tenders, POs and TOs with store allocations, vouchers, slips, quantity adjustments and on hand.

**What counts as a sale follows RP9's own report code:**
- `INVC_TYPE` 0 is a sale and 2 a return, by the schema comment, the RP9 help and XML definitions, and the data (there is no type 1). Cancelled (`STATUS` 1), held and lost sale receipts aren't loaded; the run's notes count them.
- **Quantities are signed within the document.** On a sale +1 takes stock and −1 returns it; on a return +1 adds stock and −1 takes it. So net sold is sales less returns, and the stock change is its opposite.
- **High-security receipts and check-in/out are loaded as till events (Jeff, 2026-12-22): reportable, never sales.** They sit in `core.sales_document` with their lines and tenders, under document types of class `TILL_EVENT`. `report.sales_rows` leaves them out and `report.till_event_rows` shows only them, with the person, reason and comments. **A query straight on `core.sales_document` must filter on `document_type.doc_class`.**
  - Types, named as RP9 itself writes them in the receipt comments: `HISEC_TYPE` 1 Exit POS, 2 Open Drawer, 4 Cash Drop, 10 Open Register, 11 Close Register, 12 Paid Out, 13 Paid In, 14 Misc Drawer Open. 3 Reboot and 5 Manager Override come from the XML definitions. `INVC_TYPE` 3 and 4 are employee check-in and check-out. An unknown code loads as `SECURITY_OTHER` with a warning.
  - `STATUS` 1 on these doesn't mean cancelled: RP9 sets it on every reboot, cash drop, paid in and paid out.
  - RP9 stores a cash drop as a positive amount although cash leaves the drawer; `drawer_change` has the sign put right. Don't total amounts across event types.
- Reversed receipts and their reversals are both loaded and net to zero.
- **Kits and packages (Jeff and the RP9 help, 2026-12-22)** share a structure. **Sales reports show a kit, but a package's items rather than the package (Jeff):** the items carry the money, the cost and the stock, and some may have been substituted. Every line is loaded, with `kit_role`, `parent_line_id` and two flags:

| `KIT_FLAG` | Line | `counts_as_sale` | `affects_stock` |
|---|---|---|---|
| 1 | Kit (assembled, stocked as itself; its items aren't on the receipt) | Yes | Yes |
| 4 | Kit item: listed only when its kit was broken at the till | Yes | Yes |
| 3 | Package (a heading with the price) | No | No |
| 5 | Package item | Yes | Yes |
| 2 | Kit broken at the till: RP9 ignores the line, and adjustment memos take the kit out of stock and put its items back | No | No |

  This is also how RP9 totals a receipt. In `report.sales_rows` each package item names its package (`package_line_no`, `package_sku`, `package_description`), so a package's cost and value are the totals of its items. The broken-kit rule comes from the help (*Listing Package and Kit Items*) and is untested: no receipt here has one.
- **An item that isn't stocked** (inventory `FLAG` 2: services, loyalty items) is a sale with no stock movement. `core.v_sales_line`, and so `report.sales_daily`, adds those lines from the receipts. On any other document such an item has no movement either.
- A receipt's percentage discount is spread over its lines. An amount-only discount stays on the header.

**What moves stock (second slice, 2026-12-22):**

| RP9 document | Loaded as | Movement |
|---|---|---|
| Receipt line | `sales_document` | SALE or RETURN by the line's sign, with its money |
| Voucher, `VOU_CLASS` 0 | `receipt_document` | RECEIPT, or VENDOR_RETURN for `VOU_TYPE` 1. Pending, cancelled (`STATUS` 64) and held vouchers aren't loaded; the notes count them |
| Voucher, `VOU_CLASS` 2 (ASN) | `order_document` of type `ASN` | None |
| Slip | `transfer_document` | TRANSFER_OUT at once, TRANSFER_IN when received |
| Voucher with `SLIP_FLAG` 1, or no vendor code (D85) | `receipt_document` with `slip_flag` true, linked to its slip | None: it is the receiving side of its slip, so counting both would double the stock. It gives the slip its received quantity and date. With no linked slip, TRANSFER_IN |
| Adjustment, `ADJ_TYPE` 0 | `adjustment_document` | COUNT_ADJUSTMENT from a physical inventory, else ADJUSTMENT: `ADJ_VALUE` less `ORIG_VALUE`. Not `ADJ_QTY`, which is also filled in where nothing moved |
| Price and cost adjustments | Not loaded yet | None (D34). They belong to no store (250), and the table needs one |

- **Transfers arrive when they are received (D84, changes D31).** RP9 doesn't add an unreceived slip to the receiving store's on hand. `in_stock_date` is that date, never before the slip's own; empty means in transit. A reversing slip has the opposite signs.
- **A voucher with no vendor code is a received transfer even without `SLIP_FLAG` (Jeff, D85),** because the RP8 to Prism importer leaves the flag null. The agent sets the flag in PostgreSQL and marks it `extra.slip_flag_corrected`, so an export can later correct Retail Pro. `report.receipt_rows` shows vendor receipts only. Here both rules pick the same 13 vouchers. Tested on this data with every flag read as blank and one slip link removed: all 12 received ones were flagged and stock still matched RP9. Not yet tried on data the importer made.
- **ASNs are kept after they are received (Jeff, D86).** Receiving one turns the record into a regular voucher in RP9, so what was advised is lost there. Here `report.receipt_rows` and `report.transfer_rows` show the `asn_no`, and `report.order_rows` shows each ASN with its quantities advised, received and not received, and its `received_voucher_no`. 10 vouchers here carry an ASN number; their ASNs were gone before the first load. Receiving, receiving short and deleting the one open ASN were tested by replay, not yet with a real receipt.
- **Opening balance:** once per location, on its first load, for each item: RP9's on hand less the movements already there, dated the day before the first of them. Later differences aren't posted; they show in `core.v_on_hand.on_hand_diff`.
- **A changed document replaces its movements** but keeps its stock date (D13) and the location's place in the hierarchy at the time (D47). Days already in a snapshot are marked for recalculation.
- **Changed since the last run** means modified or arrived at head office (`CMS_POST_DATE`) since then, less a day, so a store that was offline is still picked up. A slip is read again when its voucher changes. On hand is read in full each time.

**Checked against RP9 on L15-JEFF, in a separate database (`intuiforge_rp9`):**
- 697 receipts, 646 till events, 20 orders, 1 ASN, 78 vouchers (12 of them received transfers), 13 slips, 16 adjustments and 236 on-hand rows.
- **Movements by type and store equal an independent count in RP9**: all 29 groups, in lines, units and cost.
- **The opening balances test the rules.** Of all the store and item pairs, 14 aren't zero. Twelve (8 items at store 0, 4 at store 3; 37 units) match `TRANSFER_OUT_QTY` in RP9 with no slip behind it. The other two are *ERT COMMISSION*, sold but never given stock.
- `sales_daily` equals `sales_rows`: 539 units, 32,573.46 net. Every till event type matches RP9's count. PO and TO quantities match RP9's counters in `INVN_SBS_QTY`; for the two marked-for POs RP9 counts everything as on order at the ship-to store. 695 of 697 receipts equal their payments; the other two (433 and 436) don't balance in RP9 either.
- **Block loading:** blocks of 7, 40, 200 and unlimited records give the same database, also after being stopped halfway or just before the end and run again. Tested too with every document in reverse order, with an ASN and its voucher in different blocks, and with a slip that arrives a run after its voucher.
- **Volume:** the test documents copied over 26 years (290,000 documents, 52 blocks) loaded in 4 min 42 s on the dev PC, with no stock differences. Sales blocks took about 6 s each from the first to the last. A separate test with 1.5 million movements in one year: sales by store for a day 16 ms, by category for a month 0.35 s, by store for the year 0.8 s. A large chain's volume hasn't been tested
- Replayed with edits in a copy: a slip received short, a receipt taken back, a changed voucher, a deleted item, an unknown store and a run cut short. Replaying the original restored the original figures.

**Not in these slices:**
- order rows in the stock audit (D78), pending vouchers, sales orders, prices, price and cost adjustments;
- daily snapshots, so on hand is added up from every movement;
- voucher tax, freight, fees and discounts: this database has none to check against;
- order links (TO to PO, PO to sales order, vouchers and slips to their orders), `SRC_SBS_NO`, reason codes, workstations and currency;
- reversed vouchers are untested: this database has none. The sign follows RP9's own view (`VOUCHER_V`);
- deletes in RP9;
- **volume (Jeff, 2026-12-22): RP8 is 26 years old, so a Prism site can hold decades of imported vouchers with a blank or 0 slip flag.** Before a first full load of such a site:
  - match vendorless vouchers to their slips by source store and slip number (D85). Without that, every imported transfer without a link leaves its slip in transit;
  - check what arrival date imported documents have. If it is the day of the import, all their movements fall on one stock date, although the business dates are right;
- **PostgreSQL settings the installer should set (recommended):** `max_locks_per_transaction` 256 (default 64), because a report locks every partition; `random_page_cost` 1.1 on SSDs, because the default passes over useful indexes; and `shared_buffers`, which is only 128 MB by default;
- multi-subsidiary orders are mapped but untested: this database has none, and no customer of Jeff's uses them.

### 6.2 Agent schemas

- Data that isn't analytics-shaped but is needed later, e.g. to update another system, goes in the data agent's **own schema**: `shopify` holds Shopify customers and orders as Shopify has them.
- **Combining agent schemas with `core` is plain SQL**, because it's one database.
- **Ownership:** each data agent writes only to its own schema and its own source rows in `core`.
- **Agent schema tables carry the same load columns as `core`:** `last_run_id`, `first_loaded_local`, `loaded_local` and `row_hash`. That makes new and changed rows detectable (§6.7).
- Dashboards read agent data through views, so the reporting role never reads agent schemas directly.

### 6.3 Output in four layers (M27)

**Decided requirement:** output must allow data to be **mapped to targets that aren't a database**, e.g. RP9's ECM XML schema, or the legacy FQv5 SAP integration (a fixed-format file delivered and moved via FTP). This has to be designed in from the start, because adding it later is hard. **Recommended:** four layers, each with its own contract:

| Layer | What it does | RP9 (FQDMA-style) | SAP (FQv5-style) |
|---|---|---|---|
| **Map** | Source columns → the target's fields: transforms, constants, lookups (the cross-reference table), conditions, nesting | Rows → RP9 document fields | Rows → SAP record fields |
| **Format** | Turns mapped data into the target's file or message | ECM XML, nested, checked against RP9's schema before it goes | Fixed format: positions, padding, header and trailer records |
| **Deliver** | Moves it to where the target picks it up | ECM's pickup folder | FTP upload, then a move to the processed folder |
| **Confirm** | Finds out whether the target accepted it | ECM results or errors, if ECM leaves them | Whatever SAP returns, e.g. a reply file |

- **The map targets a description of the schema, not a database.** Each data agent publishes its target schemas, e.g. RP9 documents as a tree. Maps are data, stored with the Custom View's output, and built in IntuiMetra Central: the source query on one side, the target schema tree on the other.
- **Formats and delivery methods are shared parts, not owned by an agent.** Formats: XML, JSON, CSV, fixed format, Excel. Delivery: folder, FTP/FTPS/SFTP, HTTP API, email. Data agents supply what's specific to them, e.g. RP9 target schemas, ECM conventions, Shopify's API.
- **Some targets need no data agent.** SAP may be just a fixed-format template plus FTP delivery, unless it needs logic beyond formatting.
- **Input is the same layers in reverse:** pick up (FTP, folder, API) → read the format → map → the agent's schema or `core`. Files coming back from SAP by FTP then need no extra design.
- **Define all four contracts at the start**, even if the first build only does folder delivery and XML.

Details that are hard to add later:
- **Fixed formats:** field positions and lengths, padding and alignment, number and date formats, character encoding (SAP often needs a specific code page, or UTF-8 without a BOM), line endings, header and trailer records with counts and totals.
- **Files:** naming patterns with sequence numbers or timestamps; upload under a temporary name then rename, so a half-written file is never picked up; archive what was sent and keep it for a set time.
- **FTP:** FTPS and SFTP alongside plain FTP, with credentials in the integration registry (§6.8).
- **Hierarchy:** header and lines, an order with its customer. Maps must nest, not just map flat columns.

### 6.4 Custom steps (M28)

**Decided requirement:** some outputs need post-processing. SAP invoices must balance after rounding, which a custom app does today. **Recommended:**
- A **custom step** can sit anywhere in a pipeline, e.g. map → custom step → format.
- **The contract is an external program:** the engine passes an input file (mapped data as JSON, or the formatted file) and an output path. The program writes its result, may write a log or rejected-rows list, and exits with success or failure. On failure the run stops, the sent log is unchanged, and the reason is recorded.
- The existing SAP app can be wrapped with small changes, and customer-specific code stays out of IntuiMetra. A .NET plugin interface can come later.
- **A built-in balancing transform** may come later: round lines as the target expects, compare their sum with the total, and add a rounding line or adjust the largest line. It's the line-rounding problem D81 handles on the analytics side.

### 6.5 Pipelines: why "simple" isn't simple

The example "update a Shopify schema, extract new records, export through an agent's output" becomes:
1. **Pre-process:** run the Shopify data agent's input.
2. **Select:** query the new records (§6.7).
3. **Map** to the target agent's schema.
4. **Custom steps**, if any.
5. **Format, deliver, confirm.**
6. **Record** what was sent, and log the run.

The parts to design deliberately:
- **"New records" needs tracking:** a sent log keyed on source key and output, written only after the output succeeds and, where possible, is confirmed. A failed run retries just what didn't go.
- **Identity across systems:** a Shopify customer must become *the same* RP9 customer every time. A **cross-reference table** maps source system and key ↔ target system and key, with a matching rule for existing records (email? phone?) so duplicates aren't created.
- **Order of dependencies:** customers before orders, items before order lines. An order whose customer failed waits.
- **Confirmation:** ECM processes files asynchronously, so "file written" isn't "imported". If ECM leaves results or errors, the sent log is confirmed from them. To check against RP9's ECM behaviour.
- **Bad rows** go to a quarantine list with the reason (`sync.sync_error`), rather than failing the whole run.
- **Dry run:** write the output files to a review folder without delivering them. Essential for testing maps against live systems.
- **API limits:** Shopify's rate limits shape the input step.

### 6.6 File outputs and interactive export (M30, decided)

- **Engine outputs**, whatever the source: export to **Excel** and save to disk, or build an **XML or JSON** file (and CSV) from the processed data.
  - Automated runs write to a configured path, e.g. a network share the service account can write to.
  - Nested XML or JSON (an order with its lines) uses a small **shape template** that groups flat rows into the file's structure. *Since M68 (§4.9a), a Data Set's own levels and names are to do this for feeds made in Central.*
- **Interactive:** as in FQ360, IntuiMetra Central exports a data source to Excel for further exploration. It gets the data from the server and saves it on the PC, so the PC still needs no database credentials.

### 6.7 Agent run logging (M31)

**Jeff (2026-12-19):** logging data agent updates makes changes easier to detect. **Recommended**, building on the `sync` tables already in the schema:
- **Every data agent run is logged in `sync.sync_run`**, which already records the agent, kind, start and finish, status, and rows inserted, updated, unchanged and deleted. Problems go to `sync.sync_error`; watermarks to `sync.sync_watermark`.
- **Add per-entity counts**, e.g. a `sync.sync_run_entity` child table (run, entity, inserted, updated, deleted). Then "did this run change any orders?" is a lookup.
- **Log output runs too:** extend `run_kind` (or add an output-run table) for output runs: target, rows sent, confirmed, rejected, and the files written.
- **Every loaded row carries `last_run_id`, `first_loaded_local` and `loaded_local`**, in `core` already and in agent schemas (§6.2). So:
  - **new rows** since the last export are those first loaded by runs after the output's last successful run;
  - **changed rows** are those whose `last_run_id` is newer, with `row_hash` telling real changes from re-reads.
- **Uses:** the freshness window (§5.3) reads the latest successful run; change-based steps read the per-entity counts; "new records" selection reads the load columns; the sent log records the run that sent each row.
- **A sync-status dashboard** over these tables shows each agent's last run, failures, quarantined rows and what was sent where.

### 6.8 The connection registry

- **Today:** connections are kept in a VistaDB database.
- **Recommended (M14):** move the registry into PostgreSQL, in its own schema (e.g. `integration`) that only the engine's role can read. It holds each data agent's and delivery method's connection details and **encrypted credentials**. The dashboard role never sees it.
- **Retire VistaDB** with a one-time import that re-encrypts the secrets.
- **The one exception** is PostgreSQL's own connection, which stays in a local configuration file on the server.

## 7. Security

### 7.1 Database credentials (M15, recommended)

The datastore's defaults apply: no hardcoded passwords (D15), and Windows SSPI first (D23). Where a password is needed for the `IntuiMetra` login:
- **Generate it randomly at install.** Never hardcoded, never shown, never the licence password itself.
- **Encrypt the stored copy with a key derived from the IntuiMetra licence password**, so it can be recovered on a rebuilt or replacement server from the licence password alone.
  - Machine-bound encryption (DPAPI) can't do this: a Comet backup restored to a different machine can't decrypt it. Comet backups still matter, but recovery doesn't depend on them.
  - If the licence password changes, IntuiMetra re-encrypts the stored copy. The database password doesn't change.
- **A "Reset database credential" action**, administrators only, generates a new password and applies it with `ALTER ROLE`.
- **Superseded by M47 (decided 2026-12-20, closes O-M19):** every IntuiMetra login (reader, author, the app's own `intuimetra_app`, which writes `metra`, and the loader logins) has a fixed, obfuscated password, the same at every site. Each login has its own, and a site that needs different ones sets them (write-only, §7.2a); the reset action above stays for that. See §7.1a.

### 7.1a The reader and author logins (M47, decided 2026-12-20)

**Jeff:** the original RP8 datastore used a fixed, long PostgreSQL password, changed from the default to protect access and to make sure only FlexQuery V5 could get in. An AI agent may want to save views to help itself later, so it needs access, and a user should be able to do the same from inside Central. So the password can be the same for all sites: a tech can get in through pgAdmin, and IntuiMetra obfuscates the passwords. It's a locked door rather than an unlocked one: a lock won't stop a serious burglar, but casual users are put off or never know to look.

| Login | `core` | `report` | Used by |
|---|---|---|---|
| `intuimetra_reader` | read | read | Dashboards, Custom SQL and Explore at run time (§4.3, §4.9) |
| `intuimetra_author` | read | read; create, replace and drop its own views | Save as view in Central's Explore, AI agents saving views, techs in pgAdmin |

- **Neither login writes table data,** and neither can create anything outside `report`. `intuimetra_reader` can create nothing at all (its session-only temp tables aside).
- **A default privilege** gives `intuimetra_reader` SELECT on every view `intuimetra_author` creates, so a saved view can be used straight away.
- **Views run with their owner's rights,** so a view the author saves can read only what the author can.
- **Locked views:** views IntuiMetra ships are owned by the setup login. The author can't replace or drop them, because PostgreSQL lets only a view's owner do that. Ownership is the lock. Views a package installs are user defined (`ud_`), owned by the author and editable (M49, §5.6a).
- **Passwords:**
  - each login has its own fixed, long password, the same at every site and never published to customers; the app and loader logins are the same (closes O-M19, §7.1). A site that needs different passwords sets its own;
  - IntuiMetra keeps them obfuscated in its settings and its binaries, not as plain text. The obfuscated values are in the source code, so someone with the repo or a decompiler can recover them: a lock, not a vault, as intended;
  - the PostgreSQL superuser password is separate and isn't built in.
- **Accepted trade-off:** because the reader reads `core`, anyone with designer access can query any `core` table (customers, costs, every site), without the per-user site limits that the viewer applies.
- **Built 2026-12-20** (spike_setup.sql and the dev database): the reader's `core` grant (direct, not through `intui_reader`, which can read `metra` and so users' password hashes), `intuimetra_author`, its default grant to the reader, and an event trigger that lets the author create, comment on and drop views only, never tables or functions. Tested as each login: the reader can't create, neither reads `metra`, the author can't replace or drop a shipped view, the reader reads the author's view.
- **Functions in `core`:** with USAGE on `core`, both logins could call any `core` function granted to PUBLIC. `core.ensure_month_partition` is SECURITY DEFINER (it makes partitions as its owner), so EXECUTE is revoked from PUBLIC and granted to `intui_loader` only; tested as both logins. The rest run with the caller's rights, so they can't write for these logins. The datastore's own roles script (`Schema/intuiforge_v0_roles.sql`) should do the same.
- **Not built:** the fixed passwords and their obfuscation; the dev logins still use short passwords from pgpass.
- **The designer and Explore are gated (2026-12-20):** they answer only on the admin port, with a signed-in administrator or designer (§7.2b). The first version recognised Central by its WebView2 user-agent mark; the admin port replaced that the same day.
- **`/api/manage`** is on the admin port only, behind the certificate and key; Central's own code calls it with no user (§7.2b).

### 7.2 The web viewer can never design (M9, decided; enforcement recommended)

Only IntuiMetra Central designs. Enforced on the server, in layers:
1. **Viewer-only endpoint.** The web viewer runs the dashboard control in viewer-only mode, and its backend registers no design features: no data source wizard, no connection list, no SQL editing.
2. **Read-only storage.** It loads only published or permitted Custom Views. Save attempts are refused and logged.
3. **Separate designer endpoint on an admin port, as HermesServer does (Jeff, 2026-12-19).** HermesServer listens on two HTTPS ports: commands on 92 and admin on 93. Its admin endpoints answer *not found* on any other port, and also need the admin key (`X-Admin-Key`); IFMonitor, HermesServer's admin app, talks to it on the admin port. IntuiMetra Server does the same, with Central in IFMonitor's place (M4):
   - **The main port** (7055 in the spike) serves browsers: the viewer, its dashboard endpoint, the viewer's events and the site CSS and images.
   - **The admin port** (e.g. 7056) serves IntuiMetra Central and the automation tray app (M65): the designer endpoint, the management API, Options and appearance saving, *Apply licence*, the schedule and its window.
   - Admin endpoints check the port they were reached on, so they don't exist on the main port. A firewall can then open the main port to the network or VPN and keep the admin port to Central PCs.
   - On the admin port, Central and the tray app present the installer's **client certificate** (WebView2 too) as well as the admin key; ordinary browsers have neither.
   - **Built 2026-12-20:** see §7.2b.
4. **Designer permission and a Central seat.** The user needs the right access level (`metra.app_user.access_level` ADMIN/DESIGNER) **and** a seat on the IntuiMetra Central licence (§8). With no Central licence, the designer endpoint and the management API refuse everything except package import by the server itself (§5.6).

### 7.2a The database connection and SSL (M42, decided 2026-12-20)

**Jeff:** PostgreSQL access must be set in Options. PostgreSQL may need its own server, while the data agents (the update agents) stay on the main PC that hosts IntuiMetra; the default is localhost. Given the nature of the data, PostgreSQL should run with SSL, and client certificates are desirable for security.

- **A *Database* section in Central's Options** (§5.8): host (default `localhost`), port (default 5432), database (`intuiforge`), how to sign in (Windows sign-in by default, D23, or a password), and the SSL mode.
  - **Saved in a local settings file on the server PC, not in PostgreSQL:** the server needs them before it can reach the database (M14's exception).
  - **Passwords are write-only:** they can be set but never read back, and are stored encrypted with a key from the licence password (M15).
  - **Test connection** tries the new settings before they're saved; the server switches to them only once they work.
  - **The server serves this section even when the database can't be reached**, so a wrong host or a database that's down can be fixed from Options rather than locking everyone out.
- **The data agents on the main PC** read the same local file for host, port and SSL, and keep their own logins: the loader login for updates, never the viewer's read-only login (§7.1, D23).
- **PostgreSQL on its own server:** Windows sign-in across PCs needs a domain; without one, the server and the agents use password logins, encrypted as above. `pg_hba.conf` allows the loader and owner logins only from the IntuiMetra host (datastore note, network restriction).
- **SSL:**
  - **PostgreSQL turned on for it:** `ssl = on`, TLS 1.2 or later (its default minimum), with a certificate and key for the database server's name issued from the IntuiForge root, like IntuiPay's (`IF\SSL`; never the legacy RIQ certificates).
  - **`pg_hba.conf`:** `hostssl` for connections from other PCs, and no plain `host` lines from the network, so unencrypted connections are refused (TLS required off-box, as the datastore note says).
  - **Clients check the server:** to another server, Npgsql's `SSL Mode=VerifyFull` with the IntuiForge root as the root certificate, so the certificate must come from IntuiForge and match the host name; this stops anyone impersonating the database. *Require* only encrypts, and Npgsql's default (*Prefer*) uses SSL only if offered. On localhost the default is *Prefer*: the traffic never leaves the PC, and it uses SSL when the server has it on.
  - **Client certificates (desirable, Jeff):** `hostssl … clientcert=verify-full` lets only PCs holding an IntuiForge-issued client certificate connect at all, as well as signing in. The installer issues them to the IntuiMetra host and each agent PC, alongside the certificates it already issues.
  - **The cost is small:** a TLS handshake when a connection opens; connections are pooled.
- **The installer** sets up the server certificate, `ssl = on` and the `pg_hba.conf` lines when it installs PostgreSQL (§8.4), and the client certificates.
- **Not built:** the spike's connections are in `appsettings.json` (localhost:5433, pgpass for passwords), and the development PostgreSQL has SSL off.

### 7.2b The admin port (M41, built 2026-12-20)

**Jeff:** "Implement M41." The admin port replaces Central's user-agent mark as the way the server knows Central.

| | **Main port** (7055, `IntuiMetra:Port`) | **Admin port** (7056, `IntuiMetra:AdminPort`) |
|---|---|---|
| TLS | Server certificate only | Client certificate **required** (Kestrel), checked against `IntuiMetra:ClientCa` |
| Every request | – | `X-Admin-Key` (the admin key) |
| Serves | The viewer: `/`, `/view/*`, `/api/viewer`, session, seats, about, events, appearance CSS | Everything, the viewer included |
| Central's routes | **Not found** (404): `/design`, `/api/designer`, `/explore`, `/api/explore`, `/options`, `/automation`, `/api/manage`, `/api/automation`, `/api/admin` | Served; the pages and Explore/designer APIs also need a signed-in ADMIN or DESIGNER |
| Sign-in | Every active user, as a viewer | Only ADMIN and DESIGNER; the blank first-setup admin password only here. A viewer-level user's sign-in cookie (the cookie belongs to the host, not the port) counts as signed out here |
| Seat | Viewer seat | Central seat (one per user, viewing included); the tray app and scheduled runs take none |

- **The client certificate** must be issued to `CN=IntuiMetra Central` with the client-authentication usage, by the CA in `IntuiMetra:ClientCa` (default `C:\ProgramData\IF\SSL\rootCaIFcrt.pem`, the IntuiForge root). The name stops another IntuiForge client certificate (a PostgreSQL client, M42) opening the admin port. The server trusts that CA for this alone, not through the Windows store. Central and the tray app take it from the Windows user's personal store (then the PC's), as WebView2 must.
- **The admin key** is kept as HermesServer keeps its own: DPAPI for the machine in `C:\ProgramData\IF\IntuiMetra\secrets.dat`, made when missing. Central and the tray app read `%ProgramData%\IF\IntuiMetra\admin.key` if the installer put one there (PCs other than the server); otherwise they ask the server (`/api/admin/localkey`, which answers only on the server's own PC, on the admin port). Central's WebView2 adds the key to every request to the server (pages, frames, XHR, events) and picks the certificate without showing a picker.
- **No usable Central licence, in Enforce mode (§8.2a):** Central's pages and the management API answer 403 ("needs a valid IntuiMetra Central licence… Apply one in About"). Sign-in, the viewer (which shows the licence notice), About and Apply licence stay open. The tray app isn't refused: it says the licence isn't valid. The server runs nothing meanwhile, and due times are recorded as missed (M65). Report mode refuses nothing.
- **Central and the tray app** default to `https://localhost:7056/`. Started on the main port, they say it is the browser port. *Open in browser* (Manage views) opens the main port, which the server reports in `/api/about` (`ports`).
- **Code:** `Auth/AdminPort.cs`, `Auth/PortGate.cs` (replaces `DesignGate`), `Shared/AdminConnection.cs` (linked into Central and the tray app), `Shared/WebViewSetup.cs`.
- **Development:** a development CA and client certificate in `%LOCALAPPDATA%\IntuiForge\IntuiMetra Dev CA` (made with OpenSSL; the CA is in no Windows trust store); `appsettings.Development.json` points `IntuiMetra:ClientCa` at it; the client certificate is imported into the developer's personal store.
- **Tested (2026-12-20):** main port: viewer works, every Central route 404. Admin port: no certificate or one with another name refused in the handshake; certificate without or with a wrong key 401; a viewer-level user refused at sign-in (and signed in on the main port); blank admin password refused once an admin has one; designer pages 401 signed out, 200 signed in. Central: main window, designer, Explore (run), Options' designer preview frame, Automation page, events stream and Manage views all work; its window takes a Central seat. The runner registers and checks the licence on the admin port. Path tricks on the main port (`//api/manage/views`, `/api/manage/./views`, upper case, `%2F`, `..`) all 404. A viewer-level cookie from the main port is signed out on the admin port. Enforce was tested on a second server instance whose Licence Server was unreachable with no earlier valid check (so no grace period): Central's pages and management 403, sign-in, About and Apply licence open, runner told not allowed. *Not applied* and *expired* weren't tested separately; they go through the same `Allowed` check.
- **Not built:**
  - **Issuing the client certificate:** IFSSLCertificate (riqlicensing) issues server certificates only; it needs a client certificate option (`CN=IntuiMetra Central`, client authentication, signed by the IntuiForge root, PFX into the user's or PC's store) for the installer, and the installer must put `admin.key` on Central PCs other than the server.
  - The firewall rules for the two ports (the installer's job).

### 7.3 Users, sign-in and HTTPS

- **M16 (decided): IntuiMetra Central manages users and permissions.** It sets up the web viewer's users, logins, groups and permissions (`metra.app_user`, `metra.user_group`, D54).
  - **Sign-in:** Windows sign-in where there's a domain, otherwise IntuiMetra accounts with standard password hashes (datastore open item O34).
- **M17 (decided): the web viewer must use HTTPS.** The IntuiForge certificate used for IntuiPay/Hermes is acceptable (IntuiForge root and IF\SSL; never the legacy RIQ certificates).
  - **Server names:** the certificate must cover every name or IP users type over the VPN.
  - **Trust:** devices must trust the IntuiForge root. Company PCs get it through the installer or Group Policy; phones and tablets need it installed by hand, or a public certificate on a real domain name.
- The VPN is the outer wall; signing in is still needed because Custom Views have owners.

### 7.3a Sign-in and the public PC session (M45, built 2026-12-20)

**Jeff (2026-12-20):**
- Without signing in, the user is the **local PC name**, with **public access only**. That session still takes a seat.
- It is not a user: it has **no row in `metra.app_user`** and no password.
- Replace the licence key on the status bar with a sign-in button that opens the sign-in screen. Licence details stay in About.
- An option decides whether a signed-in user is required, so whether the sign-in screen always shows.
- **IntuiMetra Central users must always sign in**, and every recorded user is set up with a password.
- From Central's sign-in screen there is a way into the users area.
- The button goes at the far left of the status bar, so it's easy to find.

**Built:**
- **The status bar** starts with **Sign in** (or **Sign out**), then who is using the page: the user's name, or `{PC} (public)`. Clicking it opens the sign-in screen (user name, password). Signed in, it shows who you are and **Sign out**.
- **The public PC session** (browsers):
  - It sees **published Custom Views only** (views with no owners), as the viewer always has.
  - It takes a viewer seat, `Viewer:{device}`.
  - **Its name:** on the server's own PC it's the server's name. Otherwise the server looks the client's address up in DNS, once an hour per address, waiting at most 1 second, and uses the host name; failing that, the address. This is for display only. The seat still belongs to the device token (§8.2), because addresses can be shared or change.
- **Signed in:**
  - A user sees published views, plus views owned by them, their groups or their location. Administrators see every view (as `metra.can_see`).
  - Both the views list and the dashboard endpoint are filtered per user. A view that isn't the user's is refused even after another user has opened it.
  - The seat is `Viewer:{device}:{login}` (§8.2, device + user). Signing in releases the device's public seat, and signing out releases the user's.
  - The session is the `im_auth` cookie: HTTPS only, SameSite strict, 12 hours, renewed while in use.
- **Passwords:**
  - Stored in `metra.app_user.credential` as PBKDF2-SHA256 hashes with a random salt and 210,000 iterations, compared in constant time. Never logged.
  - The server's database login may update only `credential` and its change stamps (spike_setup.sql).
  - A password needs at least 8 characters (a spike rule).
  - A wrong user name and a wrong password get the same answer, after the same work.
- **IntuiMetra Central:**
  - Central always signs in, and only **Designer or Administrator** users may.
  - Central's own buttons (Design, Manage views, Automation, Options) and Apply licence appear once signed in.
  - Central's seat is `Central:{login}`.
  - Central is recognised by the admin port: its client certificate and the admin key (M41, §7.2b). Its WebView2 user-agent mark is kept, but nothing trusts it now.
  - **A new installation (Jeff, 2026-12-20: "distribute the db with an admin user and no password"):** the database ships with an `admin` user (Administrator) and no password: spike_setup.sql adds it when the database has no administrator at all, so a rerun after admin has been renamed adds nobody. In Central, an active administrator with no password signs in with the password left blank, **only until some administrator has a password**, so an administrator row added later without one isn't an open door. A browser never can, and nor can a designer.
    - **Risk until then:** anyone who can reach the admin port with Central's client certificate and the admin key can sign in as admin. Set admin's password straight after installing. The status bar then shows `{name} (no password yet)` and the sign-in screen says to set one in Users…. An earlier version, where Central opened unsigned during a "first setup" and later where the administrator chose a password on the sign-in screen, was replaced the same day. Before the admin port (M41) a browser that copied Central's user-agent mark could do it too.
  - **Renaming users:** an administrator renames any user in Options → Users (§7.3b), including `admin` itself (Jeff: "presumably the admin user can change its login name also?"). The owner name changes with it (owner names are unique across users, groups and locations). The signed-in session follows the user's id, so it carries on under the new name; the seat held under the old name is released after about 3 minutes. Nothing else stores the login name.
  - **Who manages users:** the users list, Set password, Rename and the sign-in option answer only a signed-in administrator. Others get 403, and Options says to sign in as an administrator.
  - **Users…** on Central's sign-in screen (administrators) opens Options at **Users**.
- **Options → Sign-in:**
  - **Browsers must sign in:** off by default. It is refused until some user has a password, so nobody gets locked out. When on, an anonymous browser gets the sign-in screen, which keeps reopening until someone signs in, no views, a 401 from the dashboard endpoint, and no seat.
  - Users, passwords and renaming moved to **Options → Users** (§7.3b, M46).
- **Cache:** IntuiMetra's own scripts and stylesheets are versioned (`asp-append-version`), so a changed file always loads. Central's WebView2 had kept an old `options.js`; an upgrade would have done the same.
- **Tested (2026-12-20)** in the browser pane and in Central:
  - the public session (`DELPHIDEV (public)`, published view only);
  - a wrong password refused;
  - Albany signed in, saw a test view owned by Albany, and the public session was refused it (page 404, dashboard refused) right after Albany had opened it;
  - the seat moved at sign-in and sign-out;
  - with sign-in required: no views, 401 from the dashboard endpoint, no seat, and Escape didn't get past the screen;
  - turning the requirement on with no passwords set was refused;
  - Central refused Albany (viewer access), let a designer in, and showed its buttons and took `Central:trail_buyer`;
  - Users… and Options' user list;
  - signed out, setting a password got 403; the admin, signed in, could set one; a designer was refused the user list;
  - an administrator with no password signed in to Central with it blank; a browser and a designer were refused the same; the administrator renamed itself (a taken name, case ignored, was refused) and stayed signed in, and its owner name followed;
  - once `admin` had a password, a second administrator with none was refused the blank sign-in;
  - renaming a user to a group's name (STORE) or a site code (ALB) was refused and left the user unchanged;
  - under Enforce with no Central licence, the cover left the status bar free: the notice and ⓘ opened About, with **Apply licence…**;
  - the licence notice (§8.2b) on a server with no licences: Central showed "No IntuiMetra Central licence: apply it in About", and clicking it opened About; a browser showed "No IntuiMetra licence"; with the real licences there was none;
  - the Options preview took no viewer seat.
  - The test view, test users and test passwords were removed afterwards. Jeff has set `admin`'s password on the dev database.
- **Addresses:** `https://localhost:7055` on the server; `https://DELPHIDEV:7055` from other PCs (browsers). IntuiMetra Central and the tray app use the admin port, `https://localhost:7056` by default (§7.2b). The IntuiForge certificate covers the PC name, `.local` and its addresses; the port must be open in the firewall.
- **Not built:**
  - ~~Server-side checks on the rest of Central's management API and designer endpoint~~: built with the admin port (M41, §7.2b).
  - Lockout after failed attempts, and rate limiting.
  - Password rules beyond the length.
  - Users choosing their own password.
  - A user's own language and settings.
- **Active Directory (Jeff asked, 2026-12-20; recommended as a follow-on):**
  - Each user gets a sign-in method: an IntuiMetra password, or **Windows**.
  - **Windows sign-in (Negotiate/Kerberos)** signs domain users in without a prompt, in Central's WebView2 and in browsers that trust the site. Each AD account maps to a user (`login_name` = `DOMAIN\user`), or an AD group gives the access level.
  - The other route is to check the user name and password against AD (LDAP) on the same sign-in screen.
  - Either needs a NuGet package outside the DevExpress offline set, and a site with a domain to test on (the dev PC isn't on one).
  - **The first V5 client needs the Windows route (2027-01-01, §8.3):** its stores open V5 from Citrix with no second sign-in.

### 7.3b User management in Options (M46, built 2026-12-20)

**Jeff:** "build user management in Options next". This is M16's user management, in IntuiMetra Central's Options.

- **M46 (built): Options has Users and Groups sections, for signed-in administrators only.** Others get 403 and the section says to sign in as an administrator. Both sections drop the preview, so the list has the room. Each change saves straight away, not with the page's Save.
- **Users:**
  - The list shows user name, name, access, location, groups and whether a password is set. Inactive users are hidden unless *Show inactive users* is ticked.
  - **Add user…** and clicking a user open a dialog: user name, name, access (Administrator, Designer, Viewer), location, brand, active, groups, and the password (set when adding, or Set / Remove later).
  - The location and groups decide which owned Custom Views a user sees (§7.3a). The brand is stored (`app_user.brand_id`) but nothing uses it yet.
- **Groups:** code, name, description, active and members. The code is the group's owner name.
- **Rules (the server keeps them):**
  - **Names:** a user name or group code can't match another user, group or location, case ignored, because owners are found by name (M11). Renaming updates the owner name too.
  - **Always an active administrator:** a change or deletion that would leave none is refused.
  - **No locking yourself out:** administrators can't take away their own administrator access, make themselves inactive, delete themselves or remove their own password.
  - **Owners aren't deleted:** a user or group that owns Custom Views can't be deleted, because its views would become public (a view with no owners is published). Make it inactive, or change the views' owners first. Deleting something that still owns designer items is refused the same way.
  - A password needs at least 8 characters. Removing one stops that user signing in.
  - `created_by` and `modified_by` record the administrator.
- **Database:** the server's login may now insert, update and delete users, groups, members and owner rows, and read brands and view owners (spike_setup.sql).
- **Tested (2026-12-20)** against the API and in Central:
  - a non-administrator was refused;
  - a user was added with a location, a group and a password, then renamed, made a designer and taken out of the group, with the owner name following;
  - names taken by a location (ALB) and by a user (Albany) were refused, and so was a short password;
  - an administrator was refused demoting, deleting, or removing the password of their own account;
  - a password was removed and set again;
  - a group was added with a member, renamed (owner name followed), emptied and deleted;
  - deleting a user who owned a view was refused, making them inactive worked, and once the view was no longer theirs they were deleted;
  - in Central: Users… opened Options at Users, a user was edited and saved in the dialog, and the group dialog listed its members.
  - The test users, the test group and the name change were removed afterwards.
- **Not built / not tested:**
  - The "always an active administrator" refusal isn't exercised in a test, because the dev database's only other administrator is Jeff's `admin`.
  - Who owns which views is changed in Manage views, not here.
  - Access finer than the three levels, a user's own settings, and Active Directory (O-M17).

### 7.3c A user's data scope (M50, decided by Jeff 2026-12-21; built)

**Jeff (2026-12-21):**
- A user has a **locations** field listing the locations they can see. The Albany store login sees only Albany; an area manager sees all the locations they manage.
- It **controls the data they see**, and is integral to how the system works, not only which Custom Views are listed. It's the user's permission setting for everyday use.
- **Blank is like a Custom View with no owner: public,** so the user sees everything. For an operational user that's generally a mistake in setting the user up.
- A user may be in **several user groups**, and sees a Custom View if any of their groups is an owner. Not having it in one group doesn't hide a view another of their groups has. **Groups can carry locations too** (Jeff: wanted).
- **Related data is seen too:** a store sees data related to its own, e.g. POS sales, and transfers in and out (either end is theirs).
- **Administrators override it, compliance first:** in IntuiMetra Central an administrator sees their own scope by default, with a visible switch to see everything. Browser dashboards can never override.
- **The same principle extends to every data identifier,** not only locations. In Options → Users an administrator picks from the database's own lists (a checked combo box per identifier), so it's easy to assign. **The default is the current location with its related identifiers already checked,** so a user is less likely to be set up wrong.

**The design (recommended where not Jeff's words):**
- **The identifiers are the site hierarchy (D68, D70):** corporation, subsidiary, country, brand, region, sector, location, and the optional classifications (channel, site type, district…). Each is a column on `core.site`, so every choice resolves to **a set of sites**.
- **One scope = the sites matching every identifier given.** Within one identifier, any checked value (ALB *or* HAM); across identifiers, all of them (brand Trailhead *and* region North). A blank identifier doesn't narrow. So an area manager is *region = North* with locations blank, and gets a new North store automatically; a store login is *location = ALB*.
- **The defaults:** choosing a location checks its related identifiers (its brand, region, subsidiary…), shown as a starting point the administrator can change.
- **Groups:** each user and each group has its own scope. A user sees the sites of their own scope **plus** those of their groups' scopes. A group with no scope adds nothing (most groups only decide which Custom Views are seen, e.g. *Store logins*); otherwise one unscoped group would open everything to its members. A user is unrestricted only when neither they nor any of their groups has a scope.
- **A warning, not a refusal:** Options → Users flags active non-administrators with no scope ("sees every location"), since Jeff says that's usually a mistake but blank must stay possible.
- **Resolved at sign-in** into the user's list of site ids, and again when an administrator changes their scope or groups.
- **Enforced in PostgreSQL (row-level security), recommended:** the server tells each connection it opens for a user which sites they may see (`SET LOCAL intuimetra.sites`, empty = all). Policies on the `core` tables that carry a site hide other rows from the reader and author logins; `report` views are `security_invoker`, so the policy holds through them. That covers dashboards, Explore, `ud_` views, AI agents and pgAdmin alike, without anyone writing the filter into their SQL.
  - **Tables with a site:** sales, receipts, orders, transfers, adjustments, price changes, stock movements, positions and snapshots, workstations. Partitioned tables through their parent.
  - **Two-site rows** (transfers `in_site_id`, stock movements `counterpart_site_id`) are seen if either site is in scope (Jeff: related data).
  - **Line tables** carry no site (lines get it from the header): recommended, copy `site_id` onto the lines (the data agents fill it), rather than a policy that looks up the header on every row.
  - **Master data isn't filtered** (products, styles, vendors, customers: a customer shops anywhere; their sales are filtered). Site-specific prices (`product_price.site_id`) are.
  - **Current hierarchy, not as-at:** a scope is matched on `site_id` against today's `core.site`, so an area manager sees a store's whole history once it moves into their region, even though audit rows keep the region as it was.
- **The administrator's override:** a switch in Central's status bar, *My scope* / *All data*, off at every sign-in, visible while on, and logged (who, when). Browser sessions never get it; on the admin port only.
- **Cached data:** DevExpress's dashboard data cache is kept per scope (the site list is part of the cache key), so one store is never served another's cached result. Automation runs with the scope of the job's user.
- **The public PC session** isn't a user, so it has no scope: it sees every location's data in published views. A site that doesn't want that sets *require sign-in* (§7.3a).
- **Settled (Jeff 2026-12-21, closes O-M20):**
  - **The override is administrators' only.** An administrator has designer rights as well; a designer has no administrator rights, so a designer in Central is always held to their scope.
  - **Identifiers above location narrow the data on their own.** Brand *Metra Clothing* with no locations ticked sees all Metra Clothing stores and nothing else; ticking stores then narrows it to those. (As designed above: a blank level doesn't narrow.) The identifiers are the site hierarchy; product-side filters (category, vendor) aren't part of it.
  - **Storage:** one row per user or group, identifier and value (`metra.data_scope`).
  - **The location is all the database checks (Jeff 2026-12-21).** Every identifier in a scope describes a store (corporation, company, country, brand, region, sector, channel, location type), so each scope is resolved to a list of locations before the token is issued, and a row needs only its location to be filtered: "accepting a unique site id locks the other store level filters". Stores added later join a brand's or region's scope by themselves.
  - **No product-level filtering per user (Jeff 2026-12-21).** Restricting a user by vendor, category or product brand would need rows' own columns and policies; it's for an established need only. Sensitive data is kept from users by Custom View permissions (owners) instead.
  - **Dashboards read wide views (Jeff 2026-12-21; built as M51, §4.6a):** one row per line with every header identifier on it (as `core.v_sales_line` does for sales), for each document type; tenders in their own view at tender grain with the same identifiers, never joined to lines (an invoice of 3 lines and 2 tenders would give 6 rows and double the totals).
    - **Header totals once per document (Jeff 2026-12-21, a FlexQuery principle):** header totals sit on one row per document only (a blank header row, or line 1), so they sum correctly in the same dataset as the lines, and the lines can be compared with them. The header has amounts no line carries (`fee`, `rounding`, `header_discount`, `tender_total`, `subtotal_diff`), so the lines' sum never rebuilds the header's total.
    - **Shape (decided, M51 §4.6a):** a blank header row (`row_kind` HEADER, line 0) rather than line 1. It keeps a document with no lines, and an item filter (a category, say) drops it, rightly, since header totals belong to no item; on line 1 they would vanish or stay depending on what line 1 happened to be. The same rule takes tenders in as rows of their own (`row_kind` TENDER): one dataset per document type, every measure on one row kind only (line amounts on LINE rows, header totals on HEADER, tender amounts on TENDER) and every identifier on all of them, so nothing is ever counted twice. Counting lines then uses a measure (1 on LINE rows) or a distinct line id, not the row count.
  - **One user table for everyone (Jeff 2026-12-21):** IntuiMetra Central users and standard users are both in `metra.app_user`; **the access level is the flag**: Administrator or Designer = a Central user (signs in to Central, takes a Central seat), Viewer = a standard user (browser dashboards only). No separate column. **`metra.v_app_user`** says it in one place (Jeff: a view in the schema): every user with `user_kind` *central* or *standard* (and `uses_central`), location code, groups and whether a password is set, never the credential. Built 2026-12-21: Options → Users reads it, with a *Show all users / IntuiMetra Central users / standard users* filter beside *Show inactive users* (tested in Central).
  - **Editing:** each identifier in Options → Users (and Groups) is an inline drop-down that opens the database's list with check marks, the checked values shown in the closed box.
- **Built 2026-12-21 (spike):**
  - **Database** (`spike_setup.sql`, applied to the dev database):
    - `metra.data_scope` (user or group, identifier, value). Users' old single location (`app_user.site_id`) became their `site` scope (Albany and Albany_Manager on the dev database).
    - `metra.principal_sites` and `metra.user_scope_sites` resolve a scope to sites (NULL = every site), so the rule lives in one place.
    - **The scope token:** the server asks the database (`core.scope_issue`, app login only) for a token for the user's site set and puts it in each reader or author connection (`intuimetra.scope`, a connection option). The token is an HMAC with a key only the owner can read (`core.scope_key`) over a reference to the issued set (`core.scope_set`), so it stays short whatever the number of sites. `core.scope_sites()` checks it; no token or a forged one gives no rows (fails closed). Only the value the connection **started** with counts: SQL in a dashboard or Explore can read its own token with `current_setting` and could set another it learnt (the public session's, say), so `scope_sites` RESETs the setting and compares, and a changed token never gives more than the connection's own scope.
    - **Row-level security** on 32 tables, partitions included: `intuimetra_scope` (restrictive, reader and author logins) and `intuimetra_open` (every other login as before: the loader, the app, `intui_reader`). One-site tables by `site_id`; orders, transfers and stock movements from either end; prices without a site stay visible; lines, tenders, discounts and taxes by their own copy of the header's location (below). The scope is read once per query, not per row. `ensure_month_partition` gives new partitions their parent's policies.
    - Every `core` and `report` view IntuiMetra ships is `security_invoker`, and `report.on_hand_rows` runs as the caller, so nothing reads around the policies. `ud_` views belong to the author login, which the policy covers.
    - `metra.v_app_user` shows each user's resolved scope (`scope_site_codes`, `sees_all_sites`).
  - **Server:** `ScopeService` works out the request's token: the signed-in user's scope; every site for the public PC session (a browser on the main port) and for an administrator with All data on in Central; **no data** with nobody signed in on the admin port. Dashboards (viewer and designer), the designer's data wizard, exports and Explore all connect with it; the dashboard data cache is kept per token. Changes in Options → Users take effect at once.
  - **Automation:** a scheduled run has the scope of whoever last saved the schedule (`task_schedule.run_as_user_id`), and *Run now* that of whoever pressed it. The server runs them itself, so no caller can ask for someone else's scope.
  - **Options → Users and Groups:** a *Data scope* with one inline drop-down per identifier (Corporation, Company, Country, Brand, Region, Sector, Channel, Location type, Location), the list with check marks and a filter, the checked codes shown in the closed box, and what it covers below. Ticking a location ticks the hierarchy above it (corporation to sector) for every ticked location. A new user starts at this PC's location when a workstation has the PC's name. The users list shows *Sees data of* (codes, a count, or *All locations*, flagged for an active non-administrator); the groups list shows what each group adds. Values not in the lists are refused.
  - **The override:** a *My data / All data* switch on Central's status bar for administrators, amber while on, off at every sign-in, each switch logged (`metra.scope_override_log`). Designers and browsers are refused.
  - **Tested:** as the reader in psql (each table, a partition by name, `core` and `report` views, `on_hand`, a `ud_` view, a transfer seen from both ends but not a third store, no token, a forged token, `set_config`, the loader unaffected); replaying the all-sites token in one statement, a CTE, SET/RESET ALL and a transaction (never more than the startup scope); through the server with throwaway users: a store, an area by region, a brand, own scope plus a group's, a group with no scope (sees all), each in Explore, the dashboard export and the browser viewer; the cache (a store user after an administrator); the administrator's own scope, All data on and off again at sign-in, refused for a designer and on the main port; jobs with and without a user, a signed-in user naming a wider job (ignored), a view outside the job (refused); signing out while a 12-second Explore query ran (query terminated, a copy of the cookie refused, the same user's other session unaffected), and in Central (its Explore and Options windows closed); the Users and Groups dialogs in Central.
  - **The header's location on every row (2026-12-21):** sales, order, transfer, receipt, adjustment, price change and stock count lines, sales tenders, discounts and taxes carry `site_id` (orders also `counterpart_site_id`, transfer lines `in_site_id`), indexed and NOT NULL. Triggers fill them from the header whatever a loader sends, put back a direct edit, and move them when a header (or a sales line) changes location; so loaders and data agents need no change. Their policies test the row's own columns: no header lookup per row. Tested: every row matches its header, the ALB reader's counts unchanged, a new line sent with the wrong location, a direct edit, a header moving store (lines, tenders, taxes and discounts follow).
  - **Not built:** checking a kept dashboard still works for a narrower scope; a scope on the Automation page showing whose scope a job uses; logging the override going off at sign-in.

### 7.4 The server as a Windows service (M61, built 2026-12-26)

*Run as a real Windows service on the dev PC on 2027-01-02, as Local System, with its own ports and a copy of the database. Results are at the end of this section.*

**IntuiMetra Server starts with the PC and needs nobody signed in.** It belongs on the always-on server that stores reach over the VPN, beside PostgreSQL. Development still runs it as a program.

- **It waits for PostgreSQL.** The server starts without it and connects when it answers, so it doesn't matter which starts first. Until then pages say *Waiting for the database* and try again every 10 seconds, APIs answer 503, and packages in the drop folder wait.
- **It doesn't depend on a PostgreSQL service by name:** names differ by version, and PostgreSQL may be on another PC (§7.2a).
- **Local System by default, as HermesServer.** A site that writes to another PC's folders gives it a named account, or lets in the server PC's own account (`PC$`), which is who Local System is to other PCs in the same domain. Messages about a folder name the account that way, and one about a missing drive letter asks for `\\server\share`.
- **Open pages don't hold up a stop.** The live-update stream (`/api/events`) ends when the server starts to stop, and browsers try again every 5 seconds. Before 2027-01-02 a single open page made a stop take 30 seconds and log an error.
- **Windows restarts it** after 5, 30 and 60 seconds if it stops unexpectedly.

| Kept on the PC | Where |
|---|---|
| Settings an update doesn't replace (ports, database host) | `C:\ProgramData\IF\IntuiMetra\server.json`, optional |
| The database logins' passwords | `…\IntuiMetra\database.dat` |
| The keys for sign-in cookies, so people stay signed in after a restart | `…\IntuiMetra\Keys` |
| The log, a file a day for 30 days | `C:\ProgramData\IF\Logs\IntuiMetra` |

- **The passwords and keys** are encrypted for the PC and open only to Local System, administrators and the service's account. `IntuiMetra.Server.exe --save-database-passwords` checks the three logins and copies their passwords from the pgpass.conf of whoever runs it. The installer will write M47's fixed passwords instead (§7.1a).
- **Installing:** `Tools\IntuiMetra-Service.ps1`, from an elevated PowerShell. It checks the new copy before it touches the service that's there. A named account needs *Log on as a service* first, which the script doesn't grant. The installer will do all of this.
- **Code:** `Hosting\` in IntuiMetra.Server.
- **For the installer:** firewall rules for the two ports, Central's client certificate (§7.2b), and adding the service to IFAgent's watchdog.

**Tested as a service (2027-01-02):**

| Area | Result |
|---|---|
| Install and update with the script | Answers about 2 seconds after the install; people stay signed in over an update |
| Stop and start | Stops in under 0.2 seconds with ten pages open, and each page's stream ends cleanly |
| Crash | Windows restarts it after 5 seconds |
| A port in use at the start | The log says so; Windows tries again and it recovers once the port is free |
| The database refusing connections at the start | The service runs, and works once connections are allowed |
| Files | CSV and JSON identical to an ordinary run's; Excel differs only in its times, dashboard images in font smoothing |
| Folders | Local folders and a `\\localhost` share |
| Stopped while sending an email | The run is marked failed, *may have been done*, and isn't sent again |
| Schedule | On time; a run missed while stopped runs straight after the start |
| Printing | The job waits over a restart (a stand-in for the tray app) |
| Licence Server | Both licences valid |

**Not tested as a service:** a named account, a folder on another PC, restarting the PC, starting while PostgreSQL itself is still starting, printing through the real tray app, a real mail or FTP server.

## 8. Licensing

### 8.1 The model (M18, decided)

**Two licence types (Jeff, 2026-12-13):**
- **Allocated:** each seat is assigned to a specific client. IntuiPay works this way: one seat per lane, so devices match seats.
- **Floating:** the quantity is the most seats in use **at any one time**. 10 users can share a quantity of 5, but only 5 at once. Web viewers and IntuiMetra Central users both work this way.

**One subscription represents one licence, and the two products have separate licences (M32, decided 2026-12-19):**

| Licence | Quantity (SOLO Quantity) | Seat type | Priced as |
|---|---|---|---|
| **IntuiMetra** (always) | Viewer seats | Floating, `<LicenceType>Floating</LicenceType>` | Per viewer |
| **IntuiMetra Central** (optional) | Central seats | Floating | Its own product price, assessed separately by the portal (likely higher, more like a site licence, but kept flexible) |

- **Why separate licences:** each count is the licence's native SOLO Quantity, so no Custom Data parameter is needed and the portal needs no special cases. Both are ordinary licences, synced by Synchronise with SOLO and valued per subscription like any other.
- **This supersedes** the earlier `<AdminUsers>` parameter (renamed `<CentralUsers>` along the way), the SOLO-less admin line, and the portal special cases M19 and M20.
- **Seat count = SOLO Quantity** for each licence, and each subscription renews on it.
  - **The SOLO API can't change Quantity** (checked 2026-12-13 against the SOLO XML License Service manual): only `Add`/`AddS` set it, and `UpdateActivationFields` doesn't include it.
  - **The SOLO web UI can** (tested 2026-12-13, 1 → 3), and Synchronise with SOLO then updated the portal. So a viewer-count change is a manual SOLO edit followed by a sync. It's rare, so that's acceptable.
- **Devices are not seats.** Viewers are floating, so the portal normally records **more viewer devices than the quantity**. That's expected and never billed or flagged as excess. Viewer compliance comes from peak concurrent use and seats declined, matching the portal's licence dashboard, which leaves floating licences out of device allocation (licence-dashboard.md LD29).
- **Central seats are floating too (M22, decided).** A Central user would in principle be an allocated seat, but Citrix can assign a different server per session, so the Central quantity is the most Central users at any one time.
- **No Central licence gives a view-only (canned) install** (§2). Customisation then comes as packages (§5.6).
- Floating licences are **supported but untested** in the LicenceServer; IntuiMetra is their first real use (§8.7).

### 8.2 Seat identity: the ClientID (decided)

The LicenceServer allocates an unallocated seat automatically from a **ClientID** (tested when it was built), so no new allocation mechanism is needed.
- **Central: ClientID = user name.** Central users are named people, so a user moved between Citrix servers is still one seat. Citrix and RDP sessions also give the connecting device in `CLIENTNAME`, if it's ever needed.
- **Web viewer: ClientID = device + user.** Shared logins are normal: 20 stores may all sign in as `Store` (site logins, D54). So it's **one floating seat per user per device**.
  - **The device is a persistent device token:** a long-lived, HTTPS-only cookie created at first sign-in, nameable (e.g. "Albany counter") at first use or in IntuiMetra (decided). Browsers don't reveal PC names.
  - Several tabs in one browser are one seat; the same person in two browsers takes two.
  - A browser whose cookies were cleared becomes a new device; its old lease times out.
  - The tokens are the viewer devices the portal tracks (§8.6).
  - The client IP address is **recorded for information** only. It can't be the identity: NAT can make a store or a VPN share one address, DHCP changes addresses, and a terminal server gives all its users one address.
- **Seat lifecycle (recommended):** the server checks out a seat at sign-in, renews it while the user is active, and releases it at sign-out or idle timeout.

### 8.2a The port picks the licence and the users (M41, decided 2026-12-20)

**Jeff:** Central uses the admin port, so the port a request arrives on can decide 1) which licence to check and 2) which users to offer from the users table. The automation runner must find the licence valid before it runs anything, but takes no user seat.

| | **Main port** (7055 in the spike) | **Admin port** (e.g. 7056, §7.2) |
|---|---|---|
| Used by | Browsers | IntuiMetra Central and the automation tray app |
| Licence checked | IntuiMetra (viewer seats) | IntuiMetra Central (Central seats) |
| Seat identity (§8.2) | Device + user | User name; the tray app takes none |
| Users offered at sign-in | Every active user (`metra.app_user`) | Only users with Central rights (`access_level` ADMIN or DESIGNER) |

- **The port chooses; the admin key and client certificate prove the caller (recommended).** A firewall mistake could expose the admin port, so it still needs the installer's client certificate and the admin key (§7.2). A browser then can't reach the Central users or use a Central seat even if it finds the port.
- **Central shows the viewer through the admin port too (recommended).** Central opens on the viewer page (M39), so the viewer page is served on both ports. On the admin port, a Central user takes one Central seat for designing and viewing, not a Central seat plus a viewer seat.
- **A Central user in a browser is a viewer.** On the main port they sign in like anyone else and take a viewer seat. The user's rights decide who may use Central; the port decides which product is in use.
- **Automation (Jeff, 2026-12-20; the server runs it since M65):** the tray app connects on the admin port as itself, not as a user.
  - The server checks that the site's IntuiMetra Central licence is **valid**: activated and not expired. (The Licence Server reports expiry and whether the licence is stored; whether a licence suspended in SOLO is reported isn't checked yet, §8.2b.) Nothing runs unless it is; a due time is recorded as *missed* with the licence as the reason, and an alert goes to IntuiPortal (M40).
  - It takes **no seat**: automation is included in the Central licence, so a running job never stops a Central user signing in.
- **No Central licence (a view-only install, §2):** the admin port refuses Central users, and nothing scheduled runs; the main port, and the server's own package import (§5.6), still work.
- **Built 2026-12-20** (§7.2b): the admin port, the users offered at sign-in, the seat by port, and, in Enforce mode with no usable Central licence, Central's pages and management refused on the admin port (sign-in, About and Apply licence stay; scheduled times are recorded as missed).

### 8.2b The Licence Server connection (M44, built 2026-12-20)

**Jeff:** build IntuiMetra's Licence Server connection, with a key icon on the right of the status bar. Built in the spike; tested against the local IFLicenceServer without an IntuiMetra licence (none is activated yet).

**What IntuiMetra Server calls** (the RIQ LicenceServer, the same one IntuiPay uses; app port 58001, admin port 58002, setting `IntuiMetra:LicenceServer`):

| Call | Port | Used for |
|---|---|---|
| `GET /licence/allocation/INTUIMETRA/{Viewer\|Central}` | App | Which licence was applied for each product |
| `POST /licence/validate` | App | Every 5 minutes: is the licence valid? Takes no seat (automation's check, M41) |
| `GET /licence/status` | App | Seats in use, for the key icon and About |
| `POST /licence/acquire`, `heartbeat`, `release` | App | Seats. *acquire* is the only call that reads `LicenceType=Floating` and grants a floating seat; `provider-acquire` always grants allocated seats, so IntuiMetra doesn't use it |
| `GET /admin/localkey`, `POST /admin/activate`, `POST /admin/allocation` | Admin | Apply licence |

- **Own client, not RIQ.Shared.Conferment:** a thin HTTP client in IntuiMetra.Server (`Licensing/`) with copies of the few shapes it reads. The shared client keeps one seat per instance, accepts any certificate and lives in another repository. IntuiMetra checks the Licence Server's certificate normally (the IntuiForge root is trusted on the PC).
- **Which licence is which comes from SOLO, not the user:** Apply licence activates the licence, validates it, and reads the product and option names (*IntuiMetra* / *User* or *Central User*, §8.5). Anything else is refused. The result is recorded in the Licence Server's allocation table as ProviderId `INTUIMETRA`, ProviderType `Viewer` or `Central` (HermesServer's pattern), so IntuiMetra stores no licence ID or password itself. The Licence Server's document doesn't carry the SOLO product or option IDs (493672, 41604, 41606), so matching is on the names; renaming the options in SOLO would break it.
- **Apply licence is in Central only, and works only on the Licence Server's PC:** the button is in Central's About (licence ID and activation password). The admin key comes from `/admin/localkey`, which the Licence Server gives only to its own PC; that fits the fixed server (§8.3). The password goes to the Licence Server and nowhere else: not logged, not stored by IntuiMetra.
  - **Protected (2026-12-20):** `/api/manage/licence/apply` is on the admin port only, behind the client certificate and the admin key (§7.2b).
  - **The password isn't checked for a licence already on the Licence Server:** `/admin/activate` answers "already activated" without it.
  - **Caution:** a licence ID not yet on the Licence Server is activated on SOLO *before* IntuiMetra can see what it is. Applying the wrong licence ID uses an activation of that licence.
- **Seats (until sign-in, §7.3):** the page asks for a seat when it opens and sends a heartbeat every minute. The server heartbeats each seat to the Licence Server at half its interval and releases a seat once its pages have been quiet for 3 minutes. Closing a page sends nothing: every tab in a browser shares the device's seat, so closing one tab mustn't release it. If the Licence Server drops a seat (a restart, a revoke), the server forgets it and the page's next heartbeat asks again.
  - **Viewer ClientID:** `Viewer:{device token}`, the device-token cookie of §8.2 (`im_device`, HTTPS-only, two years). The user part is added with sign-in.
  - **Central ClientID:** `Central:{DOMAIN\user}`, which Central tells the page.
  - **Central's seat** is taken only on the admin port (M41, §7.2b): a browser can't ask for a Central seat. The device token can still be faked by a determined user.
- **The key icon (replaced 2026-12-20 by the sign-in button, M45; licence details are in About):** green valid; amber expiring soon, or the Licence Server can't be reached but the licence was valid within the grace period; red not applied, not valid, no seat, or unreachable with no recent valid check. The tooltip gives the state and the seats in use (e.g. "3 of 5 seats in use"). Clicking it opens About, whose licence cards now show the real state, licence ID, seats, expiry and the Licence Server address.
- **The licence notice on the status bar (Jeff, 2026-12-20: "a Central licence may not be applied… needs communicating?"):** when something is wrong, a notice in red (amber for a warning) follows the user's name; clicking it opens About. Central always opens, because the licence is applied from its About.
  - No Central licence applied: *No IntuiMetra Central licence: apply it in About*. No viewer licence (browser): *No IntuiMetra licence: it is applied in IntuiMetra Central*.
  - Also: the licence isn't valid, the Licence Server can't be reached (amber while within the grace period), expiring soon (amber), or no seat free.
  - In Report mode a red notice adds *(not enforced yet)*; with Enforce, Central's cover also points to About, and the cover leaves the status bar free, so About and Apply licence… stay reachable (tested).
- **Report or Enforce (recommended: Report until both licences are applied):** `IntuiMetra:Licensing:Mode`. **Report** (the spike's default) shows the state everywhere but refuses no one. **Enforce:**
  - a page with no seat is covered with the reason, and the viewer's dashboard endpoint answers 403 to a device holding no seat;
  - nothing scheduled runs, and times that pass are recorded as *missed* with the licence as the reason (M65).
- **Unreachable keeps the seats already held (recommended):** if the Licence Server can't be reached, seats already held, and automation's licence, carry on for a grace period after the last valid check (`IntuiMetra:Licensing:GraceHours`, default 24), with an amber key and an alert in the log. In Enforce mode a page that has no seat yet is refused, as §8.7 #4 says. A refusal (expired, not found, no seat free) refuses straight away. The ESET block at a site (IntuiPay, 2026-12-08) is the case this is for.
- **Alerts:** a licence that becomes not applied, not valid or unreachable is logged as `Alert:`, and valid again as `Event:`, in the server's own log only: these aren't passed on yet (M64 passes on the event log's alerts, §5.2).
- **The tray app** shows "Nothing runs: …" with the reason when the server says the Central licence isn't valid.
- **Tested (2026-12-20):**
  - With no IntuiMetra licence applied, both products show *Not applied*, and the key is red.
  - Apply licence with an IntuiPay licence already on the Licence Server refuses it as "IntuiPay EFT Provider, not an IntuiMetra User or Central User licence". This also proved the admin key and activate path. The test sent no SOLO call, because the licence was already stored.
  - A second instance in Enforce mode, pointed at a closed port, was refused correctly:
    - the key turned red and the page was covered;
    - the dashboard endpoint answered 403;
    - the poll handed out no due jobs, and a claim got 403;
    - Apply licence said the admin key can't be fetched.
  - In Central, the Apply licence form sent the Windows user and cleared the password.
  - **Seats, against a stub Licence Server** (plain HTTP, the real shapes, Enforce mode, pool of 2):
    - a seat was granted, and two tabs on one device shared it (one acquire);
    - a second device took the other seat, a third was refused "No user licences available", and the count read "2 of 2 in use";
    - Central's seat (`Central:DOMAIN\user`) came from the other licence;
    - heartbeats went about every 30 s (the loop's tick) for a 20 s interval, well inside the real 300 s;
    - with the stub stopped, the held seat kept its dashboards (200), and a new device was refused with the reason;
    - when the stub came back without its grants, the server dropped those seats;
    - a page quiet for 3 minutes lost its seat (released at the stub), and an expiry warning showed as "Expires soon" with the date and message in About;
    - the runner's poll said allowed with the Central licence valid.
- **With the real licences (Jeff applied them in Central, 2026-12-20):**
  - IntuiMetra *User* 70072315 has 6 floating seats, and *Central User* 70072316 has 3.
  - Both validated, and Apply licence recognised each from SOLO.
  - A browser seat became a real floating grant with its heartbeat active, and a Central seat was granted and released when Central closed.
  - The Licence Server revoked a silent seat after two missed heartbeats (about 10 minutes).
- **Seats after a forced stop:** a forced stop of IntuiMetra Server can't release its seats, so they stay in use until the Licence Server revokes them, up to about 10 minutes later (§8.7 #3). A normal stop releases them.
- **Not tested yet:** the full §8.7 plan with real seats, and grace running out after 24 hours.
- **Built 2026-12-20:** Enforce guards the designer endpoint and the management API (`/api/designer`, `/api/manage/*`, §8.7 #7) on the admin port: they need a usable Central licence (§7.2b).

### 8.3 Split installs and Citrix (M23)

**Decided:** IntuiMetra Server needs **one fixed server** with its **local RIQ LicenceServer**; IntuiMetra Central can run elsewhere, e.g. on Citrix. **Recommended:** the details.

**Lesson from FlexQuery V5:** an RP9 customer runs FlexQuery V5 on Citrix and at first couldn't get more than one user working, because sessions were flagged **locally on whichever Citrix server ran them**. That customer is interested in dashboards and is the reference case:

| Where | What runs there |
|---|---|
| **Fixed server** | PostgreSQL, IntuiMetra Server (web viewer, backend, exports for automation, data agents), the RIQ LicenceServer holding **both** licences (one activation each), IFAgent |
| **Citrix servers** (assigned by load) | IntuiMetra Central only. Stores use the web viewer from a published browser, with nothing installed (below) |

- **Session tracking is central, never local.** Central users on any Citrix server get their seat from the fixed server's LicenceServer. Citrix servers hold no LicenceServer and no activation.
- **Remote LicenceServer use has precedent:** HermesServer's `LicenseServerUrl` setting, edited on IFMonitor's licence form (`Hermes.Monitor/Forms/frmLicense.cs`). It predates offline-first operation, so it must be **re-tested end to end** (Jeff, 2026-12-13). Connections use HTTPS with the IntuiForge certificate.
- **IntuiPay doesn't change (decided).** Offline operation needs a valid local LicenceServer on every IntuiPay PC. The remote option stays valid for IntuiPay but is very unlikely to be needed.
- **Choosing a LicenceServer (decided):** when IntuiMetra finds no local LicenceServer, it **asks which one to use** and stores the address.
- **The designer client certificate** is installed per Citrix server, or once in a shared location.
- **Citrix pool compatible (decided, 2026-12-19):** a user must be able to run Central the same way on **any** server Citrix allocates from the pool. So Central keeps **no state on the machine**. Recommended:
  - **Per-user settings** (layouts, recent items, preferences) are stored on IntuiMetra Server through the management API, not in local files or the local registry. They follow the user to any server, even with non-persistent profiles.
  - **Machine settings are identical on every server** and set at install: the IntuiMetra Server and LicenceServer addresses, and the client certificate. The installer takes them as parameters (silent install), so every pool server is built the same way. On Citrix the "ask which LicenceServer" prompt is replaced by this setting.
  - **WebView2** (the Evergreen runtime) is installed on every pool server. Its cache lives in the user's profile and is disposable, so a server with no cache for that user just rebuilds it.
  - **The seat is the user name**, held on the fixed server (§8.2), so moving servers between sessions never takes a second seat.
  - **Files:** interactive exports are saved where the user chooses, e.g. a mapped drive or their redirected folders, never assumed local paths.
  - **Test** by signing the same user in on two different pool servers, one after the other and at the same time.

**Stores on Citrix (Jeff, 2027-01-01; not built):** the first V5 client (§5.14) is to have IntuiMetra on their "Citrix Unity setup", accessible the same way as their stores get V5 reporting now. That is the **web viewer** for stores, beside IntuiMetra Central for designers.

**Confirmed for this client (Jeff, 2027-01-01):** one fixed server holds PostgreSQL and IntuiMetra Server, so the pooled Unity servers that users are assigned are **pure clients**: no database, no server, no licence, no schedules and no data kept on them. The Licence Server, the RP9 data agent and the tray app for printing belong on the fixed server too, as in the table above. It needs a constant name, must be reachable from every pool server on the viewer port (and the admin port, for designers), and must reach the RP9 Oracle database.

**What went wrong with V5 there (Jeff, 2027-01-01):** V5 is an app in its own right, designed for a single PC. The client uses Citrix Unity, which involves Citrix Workspace, and the server a user is assigned isn't necessarily the same one each time. So:
1. **User licences weren't tracked properly,** the lesson above.
2. **A new custom view isn't seen by everyone,** because it's saved on the server that user happened to have.

IntuiMetra avoids both by design: seats are held by the fixed server's Licence Server, and Custom Views, Data Sets, captions, users and schedules are all in PostgreSQL. A saved view is there for everyone allowed to see it, whichever server they are given. **To prove at this client:** save a view from one pool server and open it from another.

**How V5 does it** (its user guide; the client's own setup isn't checked yet): the Windows login is the V5 user, with no second sign-in, and is created the first time it's seen. A master filter limits a store to its own data. A user class decides which custom views it sees. Finance, area managers and others can have extra users, opened by their own shortcuts.

**Recommended:**

| V5 on Citrix | IntuiMetra |
|---|---|
| The published V5 icon | A published browser shortcut to the viewer on the fixed server. Nothing of IntuiMetra is installed on the Citrix servers for stores |
| Windows login | **Windows sign-in (§7.3a, O-M17). Needed for this client,** or stores must type a password they don't type today |
| Master filter | Data scope (§7.3c) |
| User class | A group that owns the Custom Views |
| Standard, Professional | Viewer; Designer (Central) |
| Finance, AreaManager… shortcuts | AD groups, or users of their own |
| Flexecute | Schedules on the fixed server. The account its service runs as must reach the export folders by network path |

- **A new Windows login must not see everything.** V5 creates users by itself, and in IntuiMetra a user with no scope sees every location (§7.3c). So a Windows login that isn't set up gets **no access** until it, or an AD group it belongs to, has a scope. This differs from the blank scope of a user an administrator adds, which stays as decided.
- **Browsers must sign in** is on at such a site, because the public PC session sees every location's data.
- **Own store by default, store summaries permitted (Jeff, 2027-01-01; settles O-M29).** V5 did this with queries that skip the master filter. Our scope is enforced in the database, so it needs a deliberate way through. Recommended:
  - **Supplied summary views only:** one row per store and period (sales, units, margin if wanted), with no documents, customers or staff. They are the only views that ignore the scope.
  - **Permitted, not automatic:** a store sees them only through a Custom View its group owns, so an administrator decides who gets them.
  - A dashboard says when it shows stores beyond the user's own.
- **Viewer seats:** a seat is a browser's cookie plus the user (§8.2). Where Citrix doesn't keep profiles, each session looks like a new device: its seat is released a few minutes after it closes, but the list of devices keeps growing. Where several PCs share one store login and profile, they may count as one. The page can't read `CLIENTNAME`. The rule must be settled first (O-M30).
- **The PC name** shown for a session is the Citrix server's, not the store's.
- **Files and printing** go through the Citrix session: downloads need a folder the store can reach, and printing uses the printers Citrix maps.
- **The certificate:** the Citrix servers must trust the fixed server's HTTPS certificate, ours or one the client issues.

**To find out from the client:** how stores open V5 in Citrix Workspace (its own icon, a desktop, or from inside Retail Pro); whether each store has its own Windows login or shares one; whether profiles are kept; which browser is available; how many stores are on at once; and whether a test domain login is possible.

### 8.4 Installer packages (decided)

- **IntuiMetra** (the server and web viewer): a package option.
- **IntuiMetra Central:** optional. It's the only package a Citrix server installs.
- **LicenceServer:** its own package, installed on the fixed server, so it can be left out elsewhere.

### 8.5 The portal and SOLO

- **Set up in SOLO (2026-12-20): one product, *IntuiMetra* (product ID 493672), with two options:** *User* (option 41604) for viewer seats and *Central User* (option 41606) for Central seats, each with its own price ($99.00 each as set up). Each option gives its own licence, so the two are still separate licences (§8.1). Synchronise with SOLO handles them like any other licence (quantity from SOLO Quantity, expiry from `<LicenseExpiry>`), so the earlier special cases (M19, M20) are no longer needed.
- **The portal values each subscription separately** and renews both on the company's anniversary.
- **Changing a seat count** is a manual Quantity edit in the SOLO web UI followed by a sync (§8.1).
- **Custom Data (confirmed 2026-12-20):** the *IntuiMetra* custom parameter set (ID 490) has `AlertsKey`, `LicenceType` (`Floating`), `isSubscription`, `LicenceExpiry` and `isDealer`. *User Defined Fields Writeable* is True on both options.
- **User Defined Fields Writeable must be True (Jeff, 2026-12-20).** This licence setting lets applications write new information to the licence's user-defined fields through SOLO Server's web service methods. Without it those writes fail, which explains earlier write failures. Jeff has set it on all PP5 licences; the IntuiMetra and IntuiMetra Central product options must have it too, so new licences get it.

### 8.6 Daily check-in and device tracking (M21)

**Decided:** the **same daily call-home event as IntuiPay** (`LICENCE_CHECKIN`, alerts.md §13.3) applies to IntuiMetra and IntuiMetra Central, and tracks their devices in the portal. **Recommended:** the details.
- **Sent from the fixed server** by IFAgent, one event per licence (as §13.3 already does), signed with each licence's `AlertsKey`, from the local LicenceServer's summary, once a day at a random time, queued while offline. Each further install with its own LicenceServer checks in as another host; Citrix servers send nothing.
- **IntuiMetra (viewer) fields:** the floating fields `peakConcurrent`, `distinctUsers`, `declined`, plus the device tokens with their names and last IP.
- **IntuiMetra Central fields:** the same floating fields, plus the PC names Central sessions came from, so Central workstations show up as devices.
- **Portal findings** (alerts.md §13.4): seats declined; peak use well below seats sold; a host that stops checking in.
- **Device counts are for information only.** They must never trigger the allocated-licence "more clients than quantity" finding or device-excess invoicing (licence-dashboard.md LD12/LD18).

### 8.7 Floating-licence test plan

1. **Pool full:** a clear "all seats in use" message showing who holds them; an admin can force-release a seat.
2. **Browser closed without sign-out:** the seat frees after the idle timeout.
3. **IntuiMetra Server restart:** leases are restored or cleanly released, with no phantom seats.
4. **LicenceServer restart or outage:** existing sessions get a short grace period; new sign-ins are refused.
5. **Time-zone and clock differences:** lease expiry behaves correctly.
6. **Seat-count change:** the pool follows SOLO Quantity after a licence refresh.
7. **Central licence removed and restored:** the designer endpoint and management API refuse, then accept again; the web viewer is unaffected.
8. **Shared login:** 20 browsers signed in as `Store` take 20 seats; tabs in one browser take one.

## 9. Open items

| # | Item |
|---|---|
| O-M1 | Do `metra.data_source` / `metra.dashboard_data_source` stay, now that data sources live in the dashboard XML (M10)? |
| O-M2 | Custom View table: extend or replace `metra.dashboard`? Add an "administrators only" owner type. Draft and published versions. Tables for steps, maps and outputs |
| O-M4 | Web host: ASP.NET Core with the JS control (recommended, M5) or Blazor |
| O-M5 | Whether a local, offline web designer is ever wanted (M4) |
| O-M6 | Integration registry schema; the VistaDB import |
| O-M7 | Idle-timeout default and grace period for floating seats (the spike uses 3 minutes quiet and 24 hours grace, §8.2b); when to switch the default to Enforce |
| O-M8 | The data agent contract: the process protocol is settled (§6.1b). Still open: manifest, map storage, target schema description |
| O-M9 | RP9 ECM: what it leaves to confirm an import; the target schemas the RP9 agent publishes |
| O-M10 | Cross-reference table and matching rules per target (e.g. Shopify customer → RP9 customer) |
| O-M11 | `sync` additions: per-entity run counts, output runs, sent log |
| O-M12 | Custom View packages: file format, signing, and whether a site may re-export a partner's content (partners can't lock it at the site, M49) |
| O-M14 | Field captions (M37): merge `metra.custom_field_label` (D80) into `metra.translation`? Where a user's language is set, the language for automated runs, and captions in other languages: a column of their own, or general translations of the default caption's words (the standard captions are already among the Spanish, M76). |
| O-M23 | Captions and translations: the picker saves captions in the dashboard (§4.10), but §4.8 translates only fields without one. Likely answer: a saved caption that equals a default is still translated, a typed one isn't. Also whether §4.8's load-time defaults are still wanted for fields added by hand |
| O-M21 | Field picker (M54): whether default captions are for the whole site (as built) or each user's own; whether one default caption for a field suits every view (several captions per field help, M73); whether field descriptions are translated as captions are |
| O-M22 | Dates (built, M59, §5.12). Still open: a site setting for the first day of the week (Monday now), and fiscal periods. FQ360's hidden *Custom1* and *Custom2* were for a site's own ranges; left out for now (Jeff, 2026-12-26) |
| O-M28 | The AI assistant (M69, §5.13): the provider's terms for reselling, privacy terms, price and allowance after a pilot, whether own keys stay, which columns are customer details, calendar month or licence date |
| O-M29 | Settled 2027-01-01: a store sees its own data by default; store summaries may be permitted (§8.3). Still to choose: which figures the summaries hold (margin, for example) |
| O-M30 | Viewer seats on Citrix: device cookie plus user, or the user alone, or something Citrix passes in? Depends on shared logins and kept profiles (§8.2, §8.3) |
| O-M31 | V5 import (M70): a small V5 update that exports everything (layouts, filters, captions, groups), or work from a copy of the V5 folders? |
| O-M32 | V5 viewers open and close group rows. In a dashboard the group fields are in line instead (Jeff, 2027-01-01, §5.14). Do any stores still need groups that open? If so: a pivot, the extended grid (tried, works), or a run-only Data Set in the viewer |
| O-M27 | Office in the tray app: what should a step do that the server's own email, Excel files and folders don't (for example run a workbook's macro, or fill a customer's template)? Needs Office on the server's PC |
| O-M26 | Settled 2026-12-26: an Explore view keeps its task list in its own column, as the same XML node a dashboard has (§5.2) |
| O-M24 | Data feeds (M55): which feeds run today and for whom; where the marketing opt-in is held in RP8 and RP9. Who delivers is settled: the server sends email and FTP (M61) |
| O-M25 | On hold (Jeff, 2026-12-27): the client's own mail first. Sending through IntuiPortal and Postmark, and its price, is a future possibility (§5.11) |
| O-M15 | Automation settings in a Custom View's Settings (M39): which settings, and how *Auto* shows progress and errors while it runs |
| O-M17 | Active Directory sign-in (§7.3a), **needed for the first V5 client (§8.3)**: Windows (Negotiate, recommended) or LDAP, mapping by `DOMAIN\user` or by AD group; needs a domain to test |
| O-M16 | The tray app (M65, M66): for printing only, since M61: can it work on a PC nobody is signed in to? (Task Scheduler's "run whether signed in or not" loses the desktop, printers and Office.) |

Closed: O-M20 (data scope, M50) on 2026-12-21; O-M3 (the viewer product name) by M24 and M32; WinForms design by M25 (web only); O-M18 (packaged view names: kept, `ud_` prefix, §5.6) and O-M19 (fixed obfuscated passwords for every login, §7.1) on 2026-12-20.

## 10. Suggested build order

1. **Shared dashboard backend:** storage in `metra`, the `IntuiMetra` connection provider, the policy.
2. **IntuiMetra Central shell** with the WebView2 web designer and the management API, against the sample database. This is the spike that proves M2–M4, including the web feature checklist (§3.1).
3. **First reporting views** over the sample data, with comments.
4. **Validator** and headless preview export.
5. **Custom View table** and its manager in Central, including pre- and post-process steps.
6. **Web viewer:** the selector, dashboard URLs, viewer-only, HTTPS, sign-in, floating seats, device tokens.
7. **RP9 data agent input** (D82) with run logging (§6.7). *First slice built 2026-12-22: masters, receipts, POs and TOs (§6.1b). Next: vouchers, slips and adjustments, with stock movements.*
8. **Automation (§5.2, M61):** task lists in Central (built 2026-12-26), files then steps, the event log, running to folders and the archive (M62, built 2026-12-27), email and FTP (M63, built 2026-12-27); alerts to IntuiPortal (M64) and the schedule with its tray app (M65), both built 2026-12-27; printing in the tray app (M66) and only new rows (M67), both built 2026-12-27; then steps. Office waits for O-M27.
9. **Output layers:** map designer, formats (XML, fixed format), delivery (folder, FTP), confirmation, custom steps, dry run. First targets: RP9 ECM, then Shopify and SAP-style files.
10. **Custom View packages:** export and import in Central, server-side import for canned installs, versions and conflict handling (§5.6).
10a. **FlexQuery V5 import (§5.14, M70, proposed 2027-01-01), RP9 only:** first the study of one client's V5 data (Jeff: before the AI assistant); what is built after that depends on it. Windows sign-in and store access through Citrix (§8.3) go with that client.
11. **The AI assistant (§5.13, M69, proposed 2027-01-01):** an *Ask* panel in Data Sets with a provided key, then our own service with a monthly allowance, then dashboard items on top of the validator (§4.5).
11a. **Explore (§4.9), now Data Sets (§4.9a, steps 1 to 4 built 2026-12-30, step 5 on 2027-01-01):** *spike built 2026-12-20*: the reader's `core` grant and the author login (§7.1a), the SQL editor and grid, Explore Custom Views, Save as view. Next: Data Sets, its successor (M68, §4.9a), in the order given there; the AI agent in the page.
11b. **The field picker (§4.10):** first slice: `sales_daily` and `on_hand`, the two lists, a grid in the designer.
12. **Licensing outside IntuiMetra:**
    - **SOLO:** create the IntuiMetra Central product option (floating).
    - **RIQ LicenceServer (riqlicensing):** hold both licences on the fixed server; confirm ClientID allocation works across the network for Central on Citrix (§8.3); re-test the `LicenseServerUrl` path after the offline-first changes.
    - **Installer:** IntuiMetra and IntuiMetra Central as packages, the LicenceServer optional (§8.4); IntuiMetra and Central ask for a LicenceServer address when there's no local one.
    - **IFAgent / LicenceServer summary:** add the device-token and Central PC-name fields to the daily check-in.
    - **Portal:** the check-in findings (§8.6). No other portal changes are needed.
